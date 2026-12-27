using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace OwnCompany.Tests;

/// <summary>Bare web server on a free port.</summary>
public abstract class FakeServer : IAsyncDisposable
{
    private readonly WebApplication _app;

    public string Url { get; }

    protected FakeServer()
    {
        WebApplicationBuilder _builder = WebApplication.CreateSlimBuilder();
        _builder.Logging.ClearProviders();
        _builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0));
        _app = _builder.Build();
        Map(_app);
        _app.StartAsync().GetAwaiter().GetResult();
        Url = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
    }

    protected abstract void Map(WebApplication app);

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();
}

/// <summary>Telegram with the part that matters to us: an update is gone once a higher offset asks for more.</summary>
public class FakeTelegram : FakeServer
{
    private readonly List<(int id, JsonObject json)> _updates = new List<(int id, JsonObject json)>();
    private int _nextId = 100;

    public ConcurrentQueue<string> Sent { get; } = new ConcurrentQueue<string>();
    public ConcurrentQueue<long> SentTo { get; } = new ConcurrentQueue<long>();

    public int Unconfirmed { get { lock (_updates) return _updates.Count; } }

    public void Write(long chatId, string? text)
    {
        lock (_updates)
        {
            int _id = _nextId++;
            JsonObject _message = new JsonObject
            {
                ["message_id"] = _id,
                ["date"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                ["chat"] = new JsonObject { ["id"] = chatId, ["type"] = "private" },
                ["from"] = new JsonObject { ["id"] = chatId, ["is_bot"] = false, ["first_name"] = "X" },
            };
            if (text != null) _message["text"] = text;
            _updates.Add((_id, new JsonObject { ["update_id"] = _id, ["message"] = _message }));
        }
    }

    protected override void Map(WebApplication app)
    {
        app.MapPost("/{bot}/getMe", (string bot) => bot.EndsWith("refused")
            ? Results.Json(new { ok = false, error_code = 401, description = "Unauthorized" }, statusCode: 401)
            : _ok(new JsonObject { ["id"] = 1, ["is_bot"] = true, ["first_name"] = "Szintia", ["username"] = "szintia_bot" }));

        app.MapPost("/{bot}/getUpdates", async (HttpRequest request) =>
        {
            JsonNode? _body = await JsonNode.ParseAsync(request.Body);
            int _offset = _body?["offset"]?.GetValue<int>() ?? 0;
            for (int i = 0; i < 10; i++)
            {
                lock (_updates)
                {
                    _updates.RemoveAll(u => u.id < _offset);
                    if (_updates.Count > 0) return _ok(new JsonArray(_updates.Select(u => (JsonNode)u.json.DeepClone()).ToArray()));
                }
                await Task.Delay(50);
            }
            return _ok(new JsonArray());
        });

        app.MapPost("/{bot}/sendMessage", async (HttpRequest request) =>
        {
            JsonNode _body = (await JsonNode.ParseAsync(request.Body))!;
            long _chat = long.Parse(_body["chat_id"]!.ToString());
            Sent.Enqueue(_body["text"]!.GetValue<string>());
            SentTo.Enqueue(_chat);
            return _ok(new JsonObject
            {
                ["message_id"] = 1,
                ["date"] = 1,
                ["chat"] = new JsonObject { ["id"] = _chat, ["type"] = "private" },
            });
        });
    }

    private static IResult _ok(JsonNode result) => Results.Json(new JsonObject { ["ok"] = true, ["result"] = result });
}

/// <summary>The scripted brain behind fake-claude.py, which stands in for the Claude Code program. Keeps the requests.</summary>
public class FakeClaude : FakeServer
{
    /// <summary>What Szintia gets.</summary>
    public ConcurrentQueue<string> Script { get; } = new ConcurrentQueue<string>();
    public ConcurrentQueue<string> AdamScript { get; } = new ConcurrentQueue<string>();
    public ConcurrentQueue<string> BrigiScript { get; } = new ConcurrentQueue<string>();
    public ConcurrentQueue<string> VeronikaScript { get; } = new ConcurrentQueue<string>();
    public ConcurrentQueue<string> BalintScript { get; } = new ConcurrentQueue<string>();
    public ConcurrentQueue<string> ZsuzsaScript { get; } = new ConcurrentQueue<string>();
    public ConcurrentQueue<string> LajosScript { get; } = new ConcurrentQueue<string>();
    public ConcurrentQueue<JsonNode> Requests { get; } = new ConcurrentQueue<JsonNode>();

    /// <summary>Scripted in place of an answer, the model just thinks until the caller leaves.</summary>
    public const string Never = "never";

    public static string Says(string text)
        => _message("end_turn", new { type = "text", text });

    public static string Calls(string tool, object input)
        => _message("tool_use", new { type = "thinking", thinking = "", signature = "sig" }, new { type = "tool_use", id = "toolu_1", name = tool, input });

    /// <summary>The subscription's window is used up. With isExtra Claude would go on for extra money.</summary>
    public static string Limit(long resetsAt, bool isExtra)
        => JsonSerializer.Serialize(new { limit = new { status = isExtra ? "allowed" : "rejected", resetsAt, isUsingOverage = isExtra } });

    public static string Stops(string reason) => _message(reason);

    protected override void Map(WebApplication app)
        => app.MapPost("/v1/messages", async (HttpRequest request) =>
        {
            JsonNode _body = (await JsonNode.ParseAsync(request.Body))!;
            Requests.Enqueue(_body);
            ConcurrentQueue<string> _script = _scriptOf(_body["system"]!.ToString());
            bool _hasAnswer = _script.TryDequeue(out string? _answer);
            if (_answer == Never) await Task.Delay(Timeout.Infinite, request.HttpContext.RequestAborted).ContinueWith(t => { });
            return _hasAnswer
                ? Results.Text(_answer, "application/json")
                : Results.Text("""{"type":"error","error":{"type":"overloaded_error","message":"busy"}}""", "application/json", null, 529);
        });

    private ConcurrentQueue<string> _scriptOf(string prompt)
    {
        if (prompt.StartsWith("You are Ádám")) return AdamScript;
        if (prompt.StartsWith("You are Veronika")) return VeronikaScript;
        if (prompt.StartsWith("You are Brigi")) return BrigiScript;
        if (prompt.StartsWith("You are Bálint")) return BalintScript;
        if (prompt.StartsWith("You are Zsuzsa")) return ZsuzsaScript;
        if (prompt.StartsWith("You are Lajos")) return LajosScript;
        return Script;
    }

    private static string _message(string reason, params object[] content) => JsonSerializer.Serialize(new
    {
        id = "msg_1",
        type = "message",
        role = "assistant",
        model = "claude-opus-5-6",
        content,
        stop_reason = reason,
        stop_sequence = (string?)null,
        usage = new { input_tokens = 100, output_tokens = 20, cache_creation_input_tokens = 0, cache_read_input_tokens = 0 },
    });
}
