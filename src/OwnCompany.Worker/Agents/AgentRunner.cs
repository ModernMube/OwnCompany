using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using OwnCompany.Core;
using OwnCompany.Worker.Claude;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Worker.Agents;

/// <summary>The agent couldn't do this one, and trying again right away won't change much.</summary>
public class AgentFailedException : Exception
{
    public AgentFailedException(string message) : base(message) { }
}

/// <summary>Nobody can work right now: limit reached or signed out. The message goes to the owner, once per key.</summary>
public class WorkPausedException : Exception
{
    public string Key { get; }

    public WorkPausedException(string key, string message) : base(message) { Key = key; }
}

/// <summary>
/// What a run may need beyond the usual. BuiltIn is a tool of Claude Code itself, the only one we ever let through is the web search. A
/// guarded run gets only the owner's rules and the colleague's own notes from the memory, because what it writes can end up outside.
/// </summary>
public record RunExtras(string BuiltIn = "", int? MaxSteps = null, bool IsGuarded = false, Action<string>? OnToolResult = null);

/// <summary>Runs an agent in Claude Code: hands over the prompt and the tools, and waits for the final answer.</summary>
public class AgentRunner
{
    private readonly ClaudeCode _claude;
    private readonly ToolServer _tools;
    private readonly WorkerOptions _options;
    private readonly TokenMeter _meter;
    private readonly PlanQuota _quota;
    private readonly OwnerTime _time;
    private readonly StaffFiles _staff;
    private readonly MemoryStore _memory;
    private DateTime _limitedUntil;

    private const int _longestLine = 500;
    private const string _sparing = """


        Every token comes out of the owner's own Claude plan, so be sparing: take as few steps as the task allows, don't repeat
        what is already written down, and give one version, not several.
        """;

    public AgentRunner(ClaudeCode claude, ToolServer tools, WorkerOptions options, TokenMeter meter, PlanQuota quota, OwnerTime time,
        StaffFiles staff, MemoryStore memory)
    {
        _claude = claude;
        _tools = tools;
        _options = options;
        _meter = meter;
        _quota = quota;
        _time = time;
        _staff = staff;
        _memory = memory;
    }

    /// <summary>Runs one task to the end. Nothing is kept between runs, the history goes in as text.</summary>
    public async Task<string> Run(string agent, long workItemId, List<ChatLine> history, string request, AgentTool[] tools,
        bool isCareful, CancellationToken token, RunExtras? extras = null)
    {
        if (_meter.IsUsedUp) throw new WorkPausedException($"budget:{_meter.Today}", Texts.BudgetUsedUp);
        if (DateTime.UtcNow < _limitedUntil) throw _limited();
        if ((await _claude.Status(false)).State != ClaudeState.Ready) throw _signedOut();

        extras ??= new RunExtras();
        string _run = _tools.Open(agent, workItemId, tools);
        try
        {
            using (Process _process = _claude.Start(_arguments(agent, _run, tools, isCareful, extras)))
            using (token.Register(() => { if (!_process.HasExited) _process.Kill(true); }))
            {
                Task<string> _errors = _process.StandardError.ReadToEndAsync(CancellationToken.None);
                await _process.StandardInput.WriteAsync(_remembered(agent, workItemId, extras.IsGuarded) + _withHistory(history, request));
                _process.StandardInput.Close();
                string _answer = await _read(agent, _process, _errors, extras);
                token.ThrowIfCancellationRequested();
                return _answer;
            }
        }
        catch (Exception) when (token.IsCancellationRequested)
        {
            throw new OperationCanceledException(token);
        }
        finally
        {
            _tools.Close(_run);
        }
    }

    private async Task<string> _read(string agent, Process process, Task<string> errors, RunExtras extras)
    {
        JsonNode? _result = null;
        string? _error = null;
        while (await process.StandardOutput.ReadLineAsync() is { } _line)
        {
            if (!_line.StartsWith('{')) continue;
            JsonNode _event = JsonNode.Parse(_line)!;
            switch (_event["type"]?.ToString())
            {
                case "assistant":
                    _error = _event["error"]?.ToString() ?? _error;
                    break;
                case "user":
                    if (extras.OnToolResult != null) _toolResults(_event["message"]?["content"]).ForEach(extras.OnToolResult);
                    break;
                case "rate_limit_event":
                    _checkLimit(_event["rate_limit_info"]!, process);
                    break;
                case "result":
                    _result = _event;
                    break;
            }
        }
        if (_result == null)
        {
            if (DateTime.UtcNow < _limitedUntil) throw _limited();
            throw new InvalidOperationException("Claude Code stopped without an answer: " + (await errors).Trim());
        }

        JsonNode? _usage = _result["usage"];
        _meter.Add(agent, _number(_usage, "input_tokens") + _number(_usage, "cache_creation_input_tokens") + _number(_usage, "output_tokens"));

        string _text = _result["result"]?.ToString().Trim() ?? "";
        if (_result["is_error"]?.GetValue<bool>() == true)
        {
            if (DateTime.UtcNow < _limitedUntil) throw _limited();
            if (_error is "authentication_failed" or "billing_error" or "oauth_org_not_allowed") throw _signedOut();
            if (_error == "rate_limit")
            {
                _limitedUntil = DateTime.UtcNow.AddMinutes(15);
                throw _limited();
            }
            if (_error is "overloaded" or "server_error" or "unknown") throw new InvalidOperationException(_text);
            throw new AgentFailedException(_text != "" ? _text : _result["subtype"]?.ToString() ?? "unknown error");
        }
        string? _reason = _result["stop_reason"]?.ToString();
        if (_reason != "end_turn") throw new AgentFailedException($"stopped with '{_reason}'");
        return _text != "" ? _text : throw new AgentFailedException("empty answer");
    }

    private static List<string> _toolResults(JsonNode? content)
    {
        List<string> _all = new List<string>();
        if (content is not JsonArray _blocks) return _all;
        foreach (JsonNode? _block in _blocks)
        {
            if (_block?["type"]?.ToString() != "tool_result") continue;
            if (_block["content"] is JsonArray _parts) _all.Add(string.Concat(_parts.Select(p => p?["text"]?.ToString())));
            else _all.Add(_block["content"]?.ToString() ?? "");
        }
        return _all;
    }

    /// <summary>Past the plan's limit Claude can go on for extra money if the account allows it. We don't, the run is stopped there.</summary>
    private void _checkLimit(JsonNode info, Process process)
    {
        _quota.Note(info);
        bool _isExtra = info["isUsingOverage"]?.GetValue<bool>() == true;
        if (!_isExtra && info["status"]?.ToString() != "rejected") return;
        _limitedUntil = info["resetsAt"] is { } _at ? DateTimeOffset.FromUnixTimeSeconds(_at.GetValue<long>()).UtcDateTime : DateTime.UtcNow.AddMinutes(15);
        if (_isExtra) process.Kill(true);
    }

    private WorkPausedException _limited()
        => new WorkPausedException($"limit:{_limitedUntil:yyyyMMddHH}", string.Format(Texts.LimitReached, _time.ToLocal(_limitedUntil).ToString("MM.dd. HH:mm")));

    private WorkPausedException _signedOut() => new WorkPausedException($"signin:{_meter.Today}", Texts.SignInNeeded);

    private string[] _arguments(string agent, string run, AgentTool[] tools, bool isCareful, RunExtras extras)
    {
        List<string> _args = new List<string>
        {
            "-p", "--verbose",
            "--output-format", "stream-json",
            "--model", _staff.ModelOf(agent),
            "--effort", _staff.EffortOf(agent, isCareful),
            "--max-turns", (extras.MaxSteps ?? _options.MaxSteps).ToString(),
            "--system-prompt", _staff.PromptOf(agent, _memory.RulesFor(agent)) + _sparing,
            "--tools", extras.BuiltIn,
            "--setting-sources", "",
            "--permission-mode", "dontAsk",
            "--strict-mcp-config", "--disable-slash-commands", "--no-session-persistence",
        };
        if (tools.Length == 0) return _args.ToArray();

        string _runtime = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "..", "..", ".."));
        string _bridge = Path.Combine(AppContext.BaseDirectory, "OwnCompany.Worker" + (OperatingSystem.IsWindows() ? ".exe" : ""));
        _args.Add("--mcp-config");
        _args.Add(JsonSerializer.Serialize(new
        {
            mcpServers = new Dictionary<string, object>
            {
                [ToolServer.Name] = new
                {
                    command = _bridge,
                    args = new[] { "tools", Path.Combine(_options.DataFolder, CompanyPaths.SocketName), run },
                    env = new { DOTNET_ROOT = _runtime },
                }
            }
        }));
        List<string> _allowed = tools.Select(t => $"mcp__{ToolServer.Name}__{t.Name}").ToList();
        if (extras.BuiltIn != "") _allowed.Add(extras.BuiltIn);
        _args.Add("--allowedTools");
        _args.Add(string.Join(",", _allowed));
        return _args.ToArray();
    }

    /// <summary>What the memory has for this task. Goes in with the task, only the owner's rules are part of the prompt.</summary>
    private string _remembered(string agent, long workItemId, bool isGuarded)
    {
        List<MemoryEntry> _notes = _memory.For(agent, workItemId).Where(m => !isGuarded || m.Scope == agent).ToList();
        StringBuilder _text = new StringBuilder();
        if (_memory.GuideOf(agent) is { } _guide) _text.AppendLine($"The owner's style, go by it:\n{_guide.Text}\n");
        if (_notes.Count > 0) _text.AppendLine("Remembered from the owner. Use what matters for the task, and don't put it into a letter unless it belongs there:");
        foreach (MemoryEntry _note in _notes) _text.AppendLine($"- {(agent == Staff.Szintia ? $"[#{_note.Id}] " : "")}{_note.Text}");
        return _text.Length == 0 ? "" : _text.AppendLine().ToString();
    }

    private static string _withHistory(List<ChatLine> history, string request)
    {
        if (history.Count == 0) return request;
        StringBuilder _text = new StringBuilder("Your conversation with the owner so far, oldest first:\n");
        foreach (ChatLine _line in history) _text.AppendLine((_line.FromOwner ? "Owner: " : "You: ") + _line.Text.Cut(_longestLine));
        return _text.AppendLine("\nThe request to deal with now:").Append(request).ToString();
    }

    private static long _number(JsonNode? usage, string name) => usage?[name]?.GetValue<long>() ?? 0;
}
