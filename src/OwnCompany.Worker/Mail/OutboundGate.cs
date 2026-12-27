using System.Text.Json.Nodes;
using OwnCompany.Core;
using OwnCompany.Worker.Files;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Worker.Mail;

/// <summary>
/// The only way out of the company. It sends what the owner approved, in the office or in advance by a mandate, to the last character, and
/// no agent has a tool that leads here. If it can't tell whether a letter went out, it looks among the sent ones, and never just tries
/// again.
/// </summary>
public class OutboundGate : BackgroundService
{
    private const int _looks = 3;
    private readonly LetterDesk _letters;
    private readonly MailLink _mail;
    private readonly FileRoom _room;
    private readonly AuditLog _audit;
    private readonly WorkerOptions _options;
    private readonly ILogger<OutboundGate> _log;

    public OutboundGate(LetterDesk letters, MailLink mail, FileRoom room, AuditLog audit, WorkerOptions options, ILogger<OutboundGate> log)
    {
        _letters = letters;
        _mail = mail;
        _room = room;
        _audit = audit;
        _options = options;
        _log = log;
    }

    /// <summary>What's still in Sending when a round starts got stuck there: we crashed, or Google never answered.</summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            TimeSpan _pause = TimeSpan.FromMilliseconds(500);
            try
            {
                foreach (ApprovedLetter _letter in _letters.In(LetterState.Sending)) await _lookFor(_letter, stoppingToken);
                foreach (ApprovedLetter _letter in _letters.In(LetterState.Approved)) await _send(_letter, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _log.LogWarning("The gate has to wait: {Error}", ex.Message);
                _pause = TimeSpan.FromSeconds(_options.SentCheckSeconds);
            }
            await Task.Delay(_pause, stoppingToken);
        }
    }

    /// <summary>If it breaks off in any other way than a clear no, it stays in Sending, and the next round finds out what became of it.</summary>
    private async Task _send(ApprovedLetter letter, CancellationToken token)
    {
        string _hash = LetterDesk.HashOf(letter.Account, new LetterEdit(letter.To, letter.Subject, letter.Body));
        if (_hash != letter.Hash) { _failed(letter, Texts.LetterChanged); return; }
        if (!_letters.IsAllowed(letter)) { _failed(letter, Texts.MandateEnded); return; }
        if (!_mail.CanSend || _mail.Account != letter.Account) { _failed(letter, Texts.CantSend); return; }

        byte[] _raw;
        string? _thread;
        try
        {
            (string? _messageId, string? _references, _thread) = await _answered(letter, token);
            _raw = LetterText.Write(letter.Account, letter.To, letter.Subject, letter.Body, _messageId, _references);
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            _failed(letter, _why(ex));
            return;
        }

        if (!_letters.SetSending(letter.Id, _raw)) return;
        try
        {
            _sent(letter, await _mail.Send(_raw, _thread, token));
        }
        catch (MailRefusedException ex)
        {
            _failed(letter, ex.Message);
        }
    }

    /// <summary>What it takes to get into the conversation of the letter we answer. Without that letter it's a mail like any other.</summary>
    private async Task<(string? messageId, string? references, string? thread)> _answered(ApprovedLetter letter, CancellationToken token)
    {
        if (_letters.MailIdOf(letter.AnswerTo, letter.Account) is not { } _id) return (null, null, null);
        JsonNode? _old = await _mail.Get($"messages/{Uri.EscapeDataString(_id)}?format=metadata&metadataHeaders=Message-ID&metadataHeaders=References", token);
        JsonArray? _headers = _old?["payload"]?["headers"]?.AsArray();
        return (_header(_headers, "Message-ID"), _header(_headers, "References"), _old?["threadId"]?.ToString());
    }

    private static string? _header(JsonArray? headers, string name)
        => headers?.FirstOrDefault(h => h!["name"]!.ToString().Equals(name, StringComparison.OrdinalIgnoreCase))?["value"]?.ToString();

    /// <summary>Gmail may take a moment to list it, hence the few looks. If it isn't there after all, the owner decides.</summary>
    private async Task _lookFor(ApprovedLetter letter, CancellationToken token)
    {
        if (!_mail.IsConnected || _mail.Account != letter.Account) { _failed(letter, Texts.LetterUnsure); return; }
        try
        {
            for (int i = 0; i < _looks; i++)
            {
                await Task.Delay(TimeSpan.FromSeconds(_options.SentCheckSeconds), token);
                if (await _findSent(letter, token) is { } _id) { _sent(letter, _id); return; }
            }
        }
        catch (MailSignedOutException) { }
        _failed(letter, Texts.LetterUnsure);
    }

    private async Task<string?> _findSent(ApprovedLetter letter, CancellationToken token)
    {
        string _query = Uri.EscapeDataString($"in:sent after:{new DateTimeOffset(letter.ApprovedAt.AddMinutes(-5)).ToUnixTimeSeconds()}");
        JsonNode? _list = await _mail.Get("messages?maxResults=50&q=" + _query, token);
        foreach (string _id in _list?["messages"]?.AsArray().Select(m => m!["id"]!.ToString()) ?? new string[0])
        {
            if (_letters.IsKnown(_id) || await _mail.Get($"messages/{Uri.EscapeDataString(_id)}?format=raw", token) is not { } _message) continue;
            if (LetterText.IsSame(MailWatcher.RawOf(_message), letter.Raw!)) return _id;
        }
        return null;
    }

    private void _sent(ApprovedLetter letter, string mailId)
    {
        _letters.SetSent(letter, mailId);
        string _by = letter.MandateId == null ? "" : ", by mandate #" + letter.MandateId;
        _audit.Write("gate", "letter_sent", letter.WorkItemId, $"{letter.To}, {letter.Hash}, {mailId}{_by}");
        try { _room.WriteOutgoing(); }
        catch (IOException ex) { _log.LogWarning("The copy of a sent letter has to wait: {Error}", ex.Message); }
    }

    private void _failed(ApprovedLetter letter, string error)
    {
        _letters.SetFailed(letter, error);
        _audit.Write("gate", "letter_not_sent", letter.WorkItemId, $"{letter.To}, {letter.Hash}: {error}");
    }

    private static string _why(Exception ex)
    {
        if (ex is MailSignedOutException) return Texts.GmailExpired;
        return ex.Message == Texts.GmailApiOff ? ex.Message : string.Format(Texts.GmailDown, ex.Message);
    }
}
