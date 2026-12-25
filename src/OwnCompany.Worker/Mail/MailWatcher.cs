using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using OwnCompany.Core;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Worker.Mail;

/// <summary>
/// Brings the new letters in and registers them, no model involved. What Gmail already knows to be promotion doesn't even
/// get to Brigi, the rest goes to her in bags so one run deals with many.
/// </summary>
public class MailWatcher : BackgroundService
{
    private readonly MailLink _mail;
    private readonly Registry _registry;
    private readonly Setup.SetupStore _setup;
    private readonly OwnerChat _chat;
    private readonly WorkerOptions _options;
    private readonly ILogger<MailWatcher> _log;
    private DateTime _next;
    private string _account = "";

    public MailWatcher(MailLink mail, Registry registry, Setup.SetupStore setup, OwnerChat chat, WorkerOptions options, ILogger<MailWatcher> log)
    {
        _mail = mail;
        _registry = registry;
        _setup = setup;
        _chat = chat;
        _options = options;
        _log = log;
    }

    public void CheckNow() => _next = DateTime.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            string _now = _mail.IsConnected ? _mail.Account : "";
            if (_now != "" && (_now != _account || DateTime.UtcNow >= _next))
            {
                _next = DateTime.UtcNow.AddMinutes(_options.MailMinutes);
                await _tryCheck(stoppingToken);
            }
            _account = _now;
            await Task.Delay(1000, stoppingToken);
        }
    }

    private async Task _tryCheck(CancellationToken token)
    {
        try
        {
            await _check(token);
            _mail.Trouble = null;
            _mail.Checked = DateTime.UtcNow;
        }
        catch (MailSignedOutException)
        {
            _chat.Send($"gmail:{DateTime.UtcNow:yyyyMMdd}", Texts.GmailExpired);
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            _log.LogWarning("Can't read the mailbox: {Error}", ex.Message);
            _mail.Trouble = ex.Message == Texts.GmailApiOff ? ex.Message : string.Format(Texts.GmailDown, ex.Message);
        }
        //Letters that made it into the book get sorted even if the rest didn't come through
        _registry.Pack();
    }

    /// <summary>Goes from the oldest to the newest. If it breaks off halfway, the next check goes on from there.</summary>
    private async Task _check(CancellationToken token)
    {
        string _account = _mail.Account;
        DateTime _since = _setup.Data.MailSince ?? DateTime.UtcNow.AddDays(-2);
        if (_registry.LastArrival(_account)?.AddDays(-1) is { } _last && _last > _since) _since = _last;

        List<string> _ids = new List<string>();
        string? _page = null;
        do
        {
            string _query = Uri.EscapeDataString($"in:inbox -from:me after:{new DateTimeOffset(_since).ToUnixTimeSeconds()}");
            JsonNode _list = (await _mail.Get($"messages?maxResults=100&q={_query}{(_page == null ? "" : "&pageToken=" + Uri.EscapeDataString(_page))}", token))!;
            _ids.AddRange(_list["messages"]?.AsArray().Select(m => m!["id"]!.ToString()) ?? new string[0]);
            _page = _list["nextPageToken"]?.ToString();
        } while (_page != null);

        _ids.Reverse();
        foreach (string _id in _ids.Where(i => !_registry.Has(i)))
        {
            JsonNode? _message = await _mail.Get($"messages/{Uri.EscapeDataString(_id)}?format=raw", token);
            if (_message != null) _register(_id, _message, _account);
        }
    }

    private void _register(string id, JsonNode message, string account)
    {
        byte[] _raw = Convert.FromBase64String(_padded(message["raw"]!.ToString().Replace('-', '+').Replace('_', '/')));
        ParsedMail _mail;
        try
        {
            _mail = MailText.Parse(_raw);
        }
        catch (FormatException)
        {
            _mail = new ParsedMail("?", "", Texts.NoSubject, "", message["snippet"]?.ToString() ?? "");
        }

        string[] _labels = message["labelIds"]?.AsArray().Select(l => l!.ToString()).ToArray() ?? new string[0];
        LetterKind? _kind = _labels.Contains("CATEGORY_PROMOTIONS") ? LetterKind.Ad
            : _labels.Contains("CATEGORY_SOCIAL") || _labels.Contains("CATEGORY_FORUMS") ? LetterKind.Info : null;
        _registry.Add(id, message["threadId"]!.ToString(), account, DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(message["internalDate"]!.ToString())).UtcDateTime,
            _mail, _kind, _raw, Convert.ToHexString(SHA256.HashData(_raw)));
    }

    private static string _padded(string text) => text.PadRight((text.Length + 3) / 4 * 4, '=');
}
