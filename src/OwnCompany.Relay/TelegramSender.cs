using Telegram.Bot;
using Telegram.Bot.Exceptions;

namespace OwnCompany.Relay;

/// <summary>Empties the outbox, always to the owner's chat and nowhere else.</summary>
public class TelegramSender : BackgroundService
{
    private readonly ITelegramBotClient _bot;
    private readonly RelayStore _store;
    private readonly RelayOptions _options;
    private readonly ILogger<TelegramSender> _log;

    public TelegramSender(ITelegramBotClient bot, RelayStore store, RelayOptions options, ILogger<TelegramSender> log)
    {
        _bot = bot;
        _store = store;
        _options = options;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        DateTime _lastPurge = DateTime.MinValue;
        while (!stoppingToken.IsCancellationRequested)
        {
            int _pause = 500;
            try
            {
                if (_options.OwnerChatId != 0)
                {
                    _store.ReleaseDueReminders(DateTime.UtcNow);
                    while (_store.NextToSend() is { } _part) await _send(_part, stoppingToken);
                }

                if (DateTime.UtcNow - _lastPurge > TimeSpan.FromHours(1))
                {
                    _store.Purge(DateTime.UtcNow.AddDays(-_options.KeepDays));
                    _lastPurge = DateTime.UtcNow;
                }
            }
            catch (Exception) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _log.LogWarning("Sending failed, the text stays queued: {Error}", ex.Message);
                _pause = 5000;
            }
            await Task.Delay(_pause, stoppingToken);
        }
    }

    /// <summary>A 400 will never get better, so that one is given up. Anything else is retried.</summary>
    private async Task _send(OutboxPart part, CancellationToken token)
    {
        try
        {
            await _bot.SendMessage(_options.OwnerChatId, part.Text, cancellationToken: token);
            _store.MarkSent(part.Id);
        }
        catch (ApiRequestException ex) when (ex.ErrorCode == 400)
        {
            _log.LogError("Telegram refused outbox row {Id}: {Error}", part.Id, ex.Message);
            _store.MarkFailed(part.Id);
        }
    }
}
