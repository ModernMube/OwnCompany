using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OwnCompany.Core;
using OwnCompany.Worker.Setup;

namespace OwnCompany.Worker.Mail;

/// <summary>Gmail doesn't let us in any more, the owner has to sign in again.</summary>
public class MailSignedOutException : Exception
{
    public MailSignedOutException() : base("Gmail access is gone") { }
}

/// <summary>Google said no to the letter, so it surely didn't go out.</summary>
public class MailRefusedException : Exception
{
    public MailRefusedException(string message) : base(message) { }
}

/// <summary>
/// The way into the owner's Google account. We may read the mailbox and send from it, but no bug and no agent could delete or change
/// anything in there. Send is for the OutboundGate alone. Of calendars we only get at the one we made. The sign-in happens in the
/// owner's browser, we never see the password.
/// </summary>
public class MailLink : IDisposable
{
    private const string _scope = "https://www.googleapis.com/auth/gmail.readonly";
    private const string _sendScope = "https://www.googleapis.com/auth/gmail.send";
    private const string _calendarScope = "https://www.googleapis.com/auth/calendar.app.created";
    private readonly Secrets _secrets;
    private readonly SetupStore _setup;
    private readonly WorkerOptions _options;
    private readonly ILogger<MailLink> _log;
    private readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
    private (string id, string secret)? _client;
    private string? _refreshToken;
    private string? _accessToken;
    private DateTime _accessEnds;
    private CancellationTokenSource? _signIn;
    private string? _signInUrl;
    private string? _error;

    public MailLink(Secrets secrets, SetupStore setup, WorkerOptions options, ILogger<MailLink> log)
    {
        _secrets = secrets;
        _setup = setup;
        _options = options;
        _log = log;
        string[]? _saved = secrets.Read("gmail-client")?.Split(' ');
        if (_saved?.Length == 2) _client = (_saved[0], _saved[1]);
        _refreshToken = secrets.Read("gmail-token");
    }

    public bool IsConnected => _client != null && _refreshToken != null;
    public bool CanSend => IsConnected && _setup.Data.CanSend;
    public string Account => _setup.Data.MailAddress ?? "";
    public DateTime? Checked { get; set; }

    /// <summary>What went wrong with the last look into the mailbox.</summary>
    public string? Trouble { set => _error = value; }

    public MailStatus Status => new MailStatus(_state, _setup.Data.MailAddress, _signInUrl, _error, Checked, CanSend);

    private MailState _state
    {
        get
        {
            if (_client == null) return MailState.Missing;
            if (_signInUrl != null) return MailState.SigningIn;
            return _refreshToken == null ? MailState.SignedOut : MailState.Connected;
        }
    }

    /// <summary>Takes the json downloaded from Google. Only the two fields we need are kept, the addresses in it aren't trusted.</summary>
    public void SetClient(string json)
    {
        try
        {
            JsonNode? _app = JsonNode.Parse(json)?["installed"];
            string _id = _app?["client_id"]?.ToString() ?? "";
            string _secret = _app?["client_secret"]?.ToString() ?? "";
            if (!Regex.IsMatch(_id, @"^[\w.-]+\.apps\.googleusercontent\.com\z") || !Regex.IsMatch(_secret, @"^[\w-]+\z"))
            {
                _error = Texts.BadClientFile;
                return;
            }
            _secrets.Save("gmail-client", _id + " " + _secret);
            _client = (_id, _secret);
            _dropAccess();
            _error = null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            _error = Texts.BadClientFile;
        }
    }

    /// <summary>Opens a port for this one answer, reachable only from this machine, and closes it after ten minutes at most.</summary>
    public async Task<string> StartSignIn()
    {
        if (_client == null) return "";
        _signIn?.Cancel();
        CancellationTokenSource _clock = _signIn = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        string _ticket = _random();
        string _verifier = _random();
        TaskCompletionSource<string?> _answer = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> _outcome = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        WebApplicationBuilder _builder = WebApplication.CreateSlimBuilder();
        _builder.Logging.ClearProviders();
        _builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0));
        WebApplication _page = _builder.Build();
        _page.MapGet("/", async (string? code, string? state) =>
        {
            if (state != _ticket) return Results.BadRequest();
            _answer.TrySetResult(code);
            string _news = await _outcome.Task ? Texts.GmailDone : Texts.GmailFailed;
            return Results.Content($"<!doctype html><meta charset=utf-8><title>OwnCompany</title><p style='font:20px sans-serif;margin:4em'>{_news}</p>", "text/html");
        });
        await _page.StartAsync();
        string _back = _page.Urls.First();

        _error = null;
        _signInUrl = (_options.GoogleUrl ?? "https://accounts.google.com") + "/o/oauth2/v2/auth?response_type=code&access_type=offline&prompt=consent"
            + "&client_id=" + Uri.EscapeDataString(_client.Value.id)
            + "&redirect_uri=" + Uri.EscapeDataString(_back)
            + "&scope=" + Uri.EscapeDataString($"{_scope} {_sendScope} {_calendarScope}")
            + "&state=" + _ticket
            + "&code_challenge_method=S256&code_challenge=" + _base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(_verifier)));
        _ = _finishSignIn(_page, _back, _verifier, _answer.Task, _outcome, _clock);
        return _signInUrl;
    }

    /// <summary>Gives the access back to Google as well, not just forgets it.</summary>
    public async Task Forget()
    {
        string? _old = _refreshToken;
        _signIn?.Cancel();
        _dropAccess();
        _setup.Change(s => s with { MailAddress = null, CanSend = false, HasCalendar = false });
        _error = null;
        if (_old == null) return;
        try
        {
            FormUrlEncodedContent _form = new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = _old });
            await _http.PostAsync((_options.GoogleUrl ?? "https://oauth2.googleapis.com") + "/revoke", _form);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            _log.LogWarning("Couldn't tell Google to revoke the access: {Error}", ex.Message);
        }
    }

    /// <summary>Asks the Gmail API, path is relative to the mailbox. Null if there's no such thing.</summary>
    public async Task<JsonNode?> Get(string path, CancellationToken token)
    {
        if (_accessToken == null || DateTime.UtcNow > _accessEnds) await _renew(token);
        HttpRequestMessage _request = new HttpRequestMessage(HttpMethod.Get, (_options.GoogleUrl ?? "https://gmail.googleapis.com") + "/gmail/v1/users/me/" + path);
        _request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
        using (HttpResponseMessage _response = await _http.SendAsync(_request, token))
        {
            if (_response.StatusCode == HttpStatusCode.NotFound) return null;
            string _text = await _response.Content.ReadAsStringAsync(token);
            if (_response.StatusCode == HttpStatusCode.Unauthorized) _accessToken = null;
            if (_isApiOff(_response, _text)) throw new HttpRequestException(Texts.GmailApiOff);
            _response.EnsureSuccessStatusCode();
            return JsonNode.Parse(_text);
        }
    }

    /// <summary>
    /// Hands over a finished mail and gives back its id. MailRefusedException means it didn't go out, any other exception means that
    /// we can't know. Once it's on its way it can't be cancelled, not even if we're just being stopped.
    /// </summary>
    public async Task<string> Send(byte[] raw, string? threadId, CancellationToken token)
    {
        try
        {
            if (_accessToken == null || DateTime.UtcNow > _accessEnds) await _renew(token);
        }
        catch (MailSignedOutException)
        {
            throw new MailRefusedException(Texts.GmailExpired);
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            throw new MailRefusedException(string.Format(Texts.GmailDown, ex.Message));
        }
        JsonObject _body = new JsonObject { ["raw"] = _base64Url(raw) };
        if (threadId != null) _body["threadId"] = threadId;
        HttpRequestMessage _request = new HttpRequestMessage(HttpMethod.Post, (_options.GoogleUrl ?? "https://gmail.googleapis.com") + "/gmail/v1/users/me/messages/send");
        _request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
        _request.Content = new StringContent(_body.ToJsonString(), Encoding.UTF8, "application/json");
        try
        {
            using (HttpResponseMessage _response = await _http.SendAsync(_request, CancellationToken.None))
            {
                string _text = await _response.Content.ReadAsStringAsync(CancellationToken.None);
                if (_response.StatusCode == HttpStatusCode.Unauthorized) _accessToken = null;
                if ((int)_response.StatusCode is >= 400 and < 500 and not 408)
                    throw new MailRefusedException(_isApiOff(_response, _text) ? Texts.GmailApiOff : string.Format(Texts.LetterRefused, (int)_response.StatusCode));
                _response.EnsureSuccessStatusCode();
                return JsonNode.Parse(_text)!["id"]!.ToString();
            }
        }
        catch (HttpRequestException ex) when (_isNotEvenThere(ex))
        {
            throw new MailRefusedException(string.Format(Texts.GmailDown, ex.Message));
        }
    }

    private static bool _isNotEvenThere(HttpRequestException ex)
        => ex.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError;

    /// <summary>Path is relative to the Calendar API. Missing and gone are both NotFound, an event deleted twice isn't an error either.</summary>
    public async Task<HttpStatusCode> Calendar(HttpMethod method, string path, JsonNode? body, CancellationToken token)
        => (await _calendar(method, path, body, token)).status;

    public async Task<string> CreateCalendar(string name, string timeZone, CancellationToken token)
    {
        JsonObject _new = new JsonObject { ["summary"] = name, ["timeZone"] = timeZone };
        (HttpStatusCode _, JsonNode? _made) = await _calendar(HttpMethod.Post, "calendars", _new, token);
        return _made!["id"]!.ToString();
    }

    private async Task<(HttpStatusCode status, JsonNode? json)> _calendar(HttpMethod method, string path, JsonNode? body, CancellationToken token)
    {
        if (_accessToken == null || DateTime.UtcNow > _accessEnds) await _renew(token);
        HttpRequestMessage _request = new HttpRequestMessage(method, (_options.GoogleUrl ?? "https://www.googleapis.com") + "/calendar/v3/" + path);
        _request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
        if (body != null) _request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using (HttpResponseMessage _response = await _http.SendAsync(_request, token))
        {
            if (_response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone) return (HttpStatusCode.NotFound, null);
            string _text = await _response.Content.ReadAsStringAsync(token);
            if (_response.StatusCode == HttpStatusCode.Unauthorized) _accessToken = null;
            if (_isApiOff(_response, _text)) throw new HttpRequestException(Texts.CalendarApiOff);
            _response.EnsureSuccessStatusCode();
            return (_response.StatusCode, _text == "" ? null : JsonNode.Parse(_text));
        }
    }

    private static bool _isApiOff(HttpResponseMessage response, string text)
        => response.StatusCode == HttpStatusCode.Forbidden && (text.Contains("accessNotConfigured") || text.Contains("SERVICE_DISABLED"));

    public void Dispose()
    {
        _signIn?.Cancel();
        _http.Dispose();
    }

    private async Task _finishSignIn(WebApplication page, string back, string verifier, Task<string?> answer,
        TaskCompletionSource<bool> outcome, CancellationTokenSource clock)
    {
        try
        {
            string _code = await answer.WaitAsync(clock.Token) ?? throw new HttpRequestException("access_denied");
            JsonNode _tokens = await _askTokens(clock.Token, ("grant_type", "authorization_code"), ("code", _code), ("code_verifier", verifier), ("redirect_uri", back));
            string _refresh = _tokens["refresh_token"]?.ToString() ?? "";
            string[] _allowed = _tokens["scope"]?.ToString().Split(' ') ?? new string[0];
            if (!_allowed.Contains(_scope) || !Regex.IsMatch(_refresh, @"^[\w./~+=-]+\z")) { _error = Texts.GmailNoAccess; return; }

            _takeAccess(_tokens);
            string _address = (await Get("profile", clock.Token))!["emailAddress"]!.ToString();
            _secrets.Save("gmail-token", _refresh);
            _setup.Change(s => s with
            {
                MailAddress = _address,
                MailSince = s.MailAddress == _address && s.MailSince != null ? s.MailSince : DateTime.UtcNow.AddDays(-2),
                CanSend = _allowed.Contains(_sendScope),
                HasCalendar = _allowed.Contains(_calendarScope),
                CalendarAccount = _address,
                CalendarId = s.CalendarAccount == _address ? s.CalendarId : null,
            });
            _refreshToken = _refresh;
            _error = null;
            _log.LogInformation("The Google account is connected");
            outcome.TrySetResult(true);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _log.LogWarning("Gmail sign-in failed: {Error}", ex.Message);
            _error = ex.Message == Texts.GmailApiOff ? ex.Message : string.Format(Texts.GmailRefused, ex.Message);
        }
        finally
        {
            outcome.TrySetResult(false);
            if (_signIn == clock) _signInUrl = null;
            await page.StopAsync();
            await page.DisposeAsync();
        }
    }

    private async Task _renew(CancellationToken token)
    {
        if (_refreshToken == null) throw new MailSignedOutException();
        try
        {
            _takeAccess(await _askTokens(token, ("grant_type", "refresh_token"), ("refresh_token", _refreshToken)));
        }
        catch (HttpRequestException ex) when (ex.Message == "invalid_grant")
        {
            _dropAccess();
            _error = Texts.GmailExpired;
            throw new MailSignedOutException();
        }
    }

    /// <summary>The message of the exception is Google's own error code.</summary>
    private async Task<JsonNode> _askTokens(CancellationToken token, params (string name, string value)[] fields)
    {
        Dictionary<string, string> _form = fields.ToDictionary(f => f.name, f => f.value);
        _form["client_id"] = _client!.Value.id;
        _form["client_secret"] = _client.Value.secret;
        string _url = (_options.GoogleUrl ?? "https://oauth2.googleapis.com") + "/token";
        using (HttpResponseMessage _response = await _http.PostAsync(_url, new FormUrlEncodedContent(_form), token))
        {
            string _text = await _response.Content.ReadAsStringAsync(token);
            if ((int)_response.StatusCode >= 500) throw new HttpRequestException("Google answered " + (int)_response.StatusCode);
            JsonNode _json = JsonNode.Parse(_text)!;
            return _response.IsSuccessStatusCode ? _json : throw new HttpRequestException(_json["error"]?.ToString() ?? "unknown");
        }
    }

    private void _takeAccess(JsonNode tokens)
    {
        _accessToken = tokens["access_token"]!.ToString();
        _accessEnds = DateTime.UtcNow.AddSeconds((tokens["expires_in"]?.GetValue<int>() ?? 3600) - 60);
    }

    private void _dropAccess()
    {
        if (_refreshToken != null) _secrets.Save("gmail-token", "");
        _refreshToken = null;
        _accessToken = null;
    }

    private static string _random() => _base64Url(RandomNumberGenerator.GetBytes(32));

    private static string _base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
