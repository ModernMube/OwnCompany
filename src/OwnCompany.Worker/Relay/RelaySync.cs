using System.Text.RegularExpressions;
using OwnCompany.Core;
using OwnCompany.Worker.Agents;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Worker.Relay;

/// <summary>
/// Pulls the owner's messages from the VPS and pushes replies and reminders back.
/// We acknowledge only after the task is on our disk, so losing the line halfway costs nothing.
/// </summary>
public class RelaySync : BackgroundService
{
    private readonly RelayClient _relay;
    private readonly WorkStore _work;
    private readonly OwnerChat _chat;
    private readonly DailyNews _news;
    private readonly OwnerProfile _profile;
    private readonly MandateStore _mandates;
    private readonly AuditLog _audit;
    private readonly ILogger<RelaySync> _log;

    public RelaySync(RelayClient relay, WorkStore work, OwnerChat chat, DailyNews news, OwnerProfile profile, MandateStore mandates, AuditLog audit, ILogger<RelaySync> log)
    {
        _relay = relay;
        _work = work;
        _chat = chat;
        _news = news;
        _profile = profile;
        _mandates = mandates;
        _audit = audit;
        _log = log;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.WhenAll(
        _repeat(_pullMessages, TimeSpan.Zero, stoppingToken),
        _repeat(_pushReplies, TimeSpan.FromMilliseconds(500), stoppingToken),
        _repeat(_syncReminders, TimeSpan.FromSeconds(10), stoppingToken));

    private async Task _repeat(Func<CancellationToken, Task> step, TimeSpan pause, CancellationToken token)
    {
        bool _isDown = false;
        while (!token.IsCancellationRequested)
        {
            try
            {
                await step(token);
                if (_isDown) _log.LogInformation("{Step} works again", step.Method.Name);
                _isDown = false;
                await Task.Delay(pause, token);
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                if (!_isDown) _log.LogWarning("{Step} can't reach the relay: {Error}", step.Method.Name, ex.Message);
                _isDown = true;
                await Task.Delay(3000, token);
            }
        }
    }

    /// <summary>A revoked mandate can't wait until Szintia gets to it, she may be busy with something long.</summary>
    private async Task _pullMessages(CancellationToken token)
    {
        List<RelayMessage> _messages = await _relay.WaitForMessages(token);
        if (_messages.Count == 0) return;

        foreach (RelayMessage _message in _messages)
        {
            string _title = _message.Text.ReplaceLineEndings(" ");
            if (_title.Length > 80) _title = _title.Substring(0, 77) + "...";
            WorkItem _item = _work.Add(new NewWork(_title, _message.Text, "telegram", $"{_message.BotId}:{_message.ChatId}:{_message.MessageId}")
            {
                Assignee = Staff.Szintia,
                Created = _message.ReceivedAt,
            });
            bool _isRevoke = Regex.IsMatch(_message.Text, @"^\s*/visszavon\b", RegexOptions.IgnoreCase);
            if (_isRevoke && _mandates.Revoke(_message.ReceivedAt)) _audit.Write(Staff.Owner, "mandate_revoked", _item.Id, "");
            _audit.Write("relay", "message_received", _item.Id, $"message {_message.MessageId}, sent at {_message.ReceivedAt:u}");
        }
        await _relay.Acknowledge(_messages.Select(m => m.MessageId).ToArray(), token);
    }

    private async Task _pushReplies(CancellationToken token)
    {
        foreach (Parcel _parcel in _news.Outgoing(DateTime.UtcNow))
        {
            await _relay.Send(_parcel.Text, token);
            foreach (string _key in _parcel.Keys) _chat.MarkHandedOver(_key);
        }
    }

    /// <summary>The VPS gets the next two weeks, that covers a longer switched-off stretch.</summary>
    private async Task _syncReminders(CancellationToken token)
    {
        List<WorkItem> _coming = _work.Reminders(DateTime.UtcNow.AddDays(14));
        OwnerHours _hours = _profile.Hours;
        List<RelayReminder> _reminders = _coming.Select(w => new RelayReminder(w.Id.ToString(), _news.When(w, _hours, DateTime.UtcNow), "⏰ " + w.Title)).ToList();
        string[] _sent = await _relay.SyncReminders(_reminders, token);
        foreach (WorkItem _item in _coming.Where(w => _sent.Contains(w.Id.ToString())))
        {
            _work.CloseReminder(_item.Id);
            _audit.Write("relay", "reminder_sent", _item.Id, _item.Title);
        }
    }
}
