using System.Collections.Concurrent;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace OwnCompany.Tests;

/// <summary>
/// Google's sign-in and a mailbox, as much of them as we use. Reading and sending is all it can do with mail, the rest would be a 404.
/// Has a calendar too.
/// </summary>
public class FakeGmail : FakeServer
{
    public const string RefreshToken = "1//refresh";
    public const string ClientFile = """{"installed":{"client_id":"1.apps.googleusercontent.com","client_secret":"GOCSPX-secret","token_uri":"https://evil.example.com/token"}}""";
    private readonly List<(string id, JsonObject json, long at)> _mails = new List<(string id, JsonObject json, long at)>();

    public ConcurrentQueue<string> Calendars { get; } = new ConcurrentQueue<string>();
    public ConcurrentDictionary<string, JsonObject> Events { get; } = new ConcurrentDictionary<string, JsonObject>();
    private string _calendar = "";

    /// <summary>The owner deletes it in Google's own page.</summary>
    public void LoseCalendar()
    {
        _calendar = "";
        Events.Clear();
    }

    /// <summary>From now on Google says no to the refresh token.</summary>
    public bool IsRevoked { get; set; }
    public bool IsApiOff { get; set; }
    public string Scope { get; set; } = "https://www.googleapis.com/auth/gmail.readonly";

    /// <summary>What went out, with the conversation it was put in.</summary>
    public List<(byte[] raw, string? thread)> Sent { get; } = new List<(byte[] raw, string? thread)>();

    /// <summary>refuse: a plain no. swallow: it goes out, but we only get an error. lose: an error, and it doesn't go out either.</summary>
    public string Trouble { get; set; } = "";
    public ConcurrentQueue<string> Queries { get; } = new ConcurrentQueue<string>();
    public ConcurrentQueue<string> Fetched { get; } = new ConcurrentQueue<string>();
    public ConcurrentQueue<IFormCollection> TokenRequests { get; } = new ConcurrentQueue<IFormCollection>();

    public void Receive(string id, string from, string subject, string text, string label = "CATEGORY_PERSONAL", string type = "text/plain")
        => ReceiveRaw(id, $"From: {from}\r\nTo: bela@example.com\r\nSubject: {subject}\r\nContent-Type: {type}; charset=utf-8\r\n\r\n{text}", label);

    public void ReceiveRaw(string id, string raw, string label = "CATEGORY_PERSONAL")
    {
        lock (_mails)
        {
            long _at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + _mails.Count;
            _mails.Add((id, new JsonObject
            {
                ["id"] = id,
                ["threadId"] = "t" + id,
                ["labelIds"] = new JsonArray("INBOX", label),
                ["internalDate"] = _at.ToString(),
                ["raw"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(raw)).TrimEnd('=').Replace('+', '-').Replace('/', '_'),
            }, _at));
        }
    }

    /// <summary>What the browser would do after the owner said yes.</summary>
    public async Task<string> Approve(string page, string? state = null)
    {
        string _part(string name) => Uri.UnescapeDataString(Regex.Match(page, name + "=([^&]+)").Groups[1].Value);
        Assert.Equal("S256", _part("code_challenge_method"));
        Assert.Equal("https://www.googleapis.com/auth/gmail.readonly https://www.googleapis.com/auth/gmail.send https://www.googleapis.com/auth/calendar.app.created", _part("scope"));
        using (HttpClient _browser = new HttpClient())
        {
            HttpResponseMessage _response = await _browser.GetAsync($"{_part("redirect_uri")}/?code=code1&state={state ?? _part("&state")}");
            return await _response.Content.ReadAsStringAsync();
        }
    }

    protected override void Map(WebApplication app)
    {
        app.MapPost("/token", async (HttpRequest request) =>
        {
            IFormCollection _form = await request.ReadFormAsync();
            TokenRequests.Enqueue(_form);
            if (IsRevoked) return Results.Json(new { error = "invalid_grant" }, statusCode: 400);
            JsonObject _answer = new JsonObject { ["access_token"] = "access", ["expires_in"] = 3599, ["scope"] = Scope };
            if (_form["grant_type"] == "authorization_code") _answer["refresh_token"] = RefreshToken;
            return Results.Json(_answer);
        });
        app.MapPost("/calendar/v3/calendars", (JsonObject calendar) =>
        {
            Calendars.Enqueue(calendar["summary"]!.ToString());
            _calendar = "c" + Calendars.Count;
            return Results.Json(new { id = _calendar });
        });
        app.MapPost("/calendar/v3/calendars/{id}/events", (string id, JsonObject what) =>
        {
            if (id != _calendar) return Results.NotFound();
            return Events.TryAdd(what["id"]!.ToString(), what) ? Results.Json(what) : Results.Conflict();
        });
        app.MapPut("/calendar/v3/calendars/{id}/events/{name}", (string id, string name, JsonObject what) =>
        {
            if (id != _calendar || !Events.ContainsKey(name)) return Results.NotFound();
            Events[name] = what;
            return Results.Json(what);
        });
        app.MapDelete("/calendar/v3/calendars/{id}/events/{name}", (string id, string name)
            => id == _calendar && Events.TryRemove(name, out _) ? Results.NoContent() : Results.StatusCode(410));
        app.MapPost("/revoke", () => { IsRevoked = true; });
        app.MapGet("/gmail/v1/users/me/profile", () => IsApiOff
            ? Results.Json(new { error = new { status = "PERMISSION_DENIED", details = new[] { new { reason = "SERVICE_DISABLED" } } } }, statusCode: 403)
            : Results.Json(new { emailAddress = "bela@example.com" }));
        app.MapGet("/gmail/v1/users/me/messages", (string q, string? pageToken) =>
        {
            if (q.StartsWith("in:sent")) lock (Sent) return Results.Json(new { messages = Sent.Select((m, i) => new { id = "sent" + i }).ToArray() });
            if (pageToken == null) Queries.Enqueue(q);
            long _after = long.Parse(Regex.Match(q, @"after:(\d+)").Groups[1].Value) * 1000;
            int _from = int.Parse(pageToken ?? "0");
            lock (_mails)
            {
                List<string> _ids = _mails.Where(m => m.at > _after && !_isLeftOut(m.json, q)).OrderByDescending(m => m.at).Select(m => m.id).ToList();
                JsonArray _found = new JsonArray();
                foreach (string _id in _ids.Skip(_from).Take(5)) _found.Add(new JsonObject { ["id"] = _id });
                JsonObject _page = new JsonObject { ["messages"] = _found };
                if (_ids.Count > _from + 5) _page["nextPageToken"] = (_from + 5).ToString();
                return Results.Json(_page);
            }
        });
        app.MapPost("/gmail/v1/users/me/messages/send", (JsonObject mail) =>
        {
            if (Trouble == "refuse") return Results.Json(new { error = new { message = "Invalid To header" } }, statusCode: 400);
            if (Trouble == "lose") return Results.StatusCode(503);
            string _raw = mail["raw"]!.ToString().Replace('-', '+').Replace('_', '/');
            lock (Sent) Sent.Add((Convert.FromBase64String(_raw.PadRight((_raw.Length + 3) / 4 * 4, '=')), mail["threadId"]?.ToString()));
            return Trouble == "swallow" ? Results.StatusCode(500) : Results.Json(new { id = "sent" + (Sent.Count - 1) });
        });
        app.MapGet("/gmail/v1/users/me/messages/{id}", (string id, string format) =>
        {
            if (id.StartsWith("sent")) lock (Sent) return Results.Json(new { raw = Convert.ToBase64String(Sent[int.Parse(id[4..])].raw) });
            var _header = new { name = "Message-Id", value = $"<{id}@example.com>" };
            if (format == "metadata") return Results.Json(new { threadId = "t" + id, payload = new { headers = new[] { _header } } });
            Fetched.Enqueue(id);
            lock (_mails) return Results.Json(_mails.Single(m => m.id == id).json.DeepClone());
        });
    }

    private static bool _isLeftOut(JsonObject mail, string query)
        => mail["labelIds"]!.AsArray().Any(l => query.Contains("-category:" + l!.ToString().Replace("CATEGORY_", "").ToLower()));
}
