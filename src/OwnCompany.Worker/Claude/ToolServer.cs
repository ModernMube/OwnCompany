using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using OwnCompany.Worker.Agents;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Worker.Claude;

/// <summary>
/// Offers an agent's tools to Claude Code over MCP. Every run gets its own id and only its own agent's tools,
/// and the id is worthless once the run is over.
/// </summary>
public class ToolServer
{
    public const string Name = "company";
    private readonly AuditLog _audit;
    private readonly ConcurrentDictionary<string, OpenRun> _runs = new ConcurrentDictionary<string, OpenRun>();

    /// <summary>A run that's going on right now, its id is what Claude Code knows of it.</summary>
    private record OpenRun(string Agent, long WorkItemId, AgentTool[] Tools);

    public ToolServer(AuditLog audit) { _audit = audit; }

    public static void Map(WebApplication app)
        => app.MapPost("/tools/{run}", async (string run, HttpRequest request, ToolServer server) =>
        {
            JsonNode _message = (await JsonNode.ParseAsync(request.Body))!;
            return server._runs.TryGetValue(run, out OpenRun? _run) ? Results.Text(server._answer(_run, _message)) : Results.NotFound();
        });

    public string Open(string agent, long workItemId, AgentTool[] tools)
    {
        string _id = Guid.NewGuid().ToString("N");
        _runs[_id] = new OpenRun(agent, workItemId, tools);
        return _id;
    }

    public void Close(string id) => _runs.TryRemove(id, out _);

    /// <summary>Empty for notifications, they want no answer.</summary>
    private string _answer(OpenRun run, JsonNode message)
    {
        if (message["id"] == null) return "";

        JsonObject _reply = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = message["id"]!.DeepClone() };
        object? _result = message["method"]?.ToString() switch
        {
            "initialize" => new
            {
                protocolVersion = message["params"]!["protocolVersion"]!.ToString(),
                capabilities = new { tools = new { } },
                serverInfo = new { name = Name, version = "1" },
            },
            "ping" => new { },
            "tools/list" => new { tools = run.Tools.Select(_describe).ToArray() },
            "tools/call" => _call(run, message["params"]!),
            _ => null
        };
        if (_result == null) _reply["error"] = new JsonObject { ["code"] = -32601, ["message"] = "Method not found" };
        else _reply["result"] = JsonSerializer.SerializeToNode(_result);
        return _reply.ToJsonString();
    }

    /// <summary>One call at a time within a run, the tools share state.</summary>
    private object _call(OpenRun run, JsonNode call)
    {
        string _name = call["name"]!.ToString();
        string _input = call["arguments"]?.ToJsonString() ?? "{}";
        lock (run)
        {
            _audit.Write(run.Agent, "tool:" + _name, run.WorkItemId, _forLog(_name, call["arguments"]));
            try
            {
                AgentTool _tool = run.Tools.FirstOrDefault(t => t.Name == _name) ?? throw new ArgumentException($"no such tool: {_name}");
                return _text(_tool.Run(new ToolInput(JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(_input)!)), false);
            }
            catch (Exception ex)
            {
                _audit.Write(run.Agent, "tool_failed:" + _name, run.WorkItemId, ex.Message);
                return _text(ex.Message, true);
            }
        }
    }

    /// <summary>The log is forever, so what's remembered stays out of it, and so do whole files of code.</summary>
    private static string _forLog(string tool, JsonNode? input)
        => tool.StartsWith("memory_") ? "" : tool.StartsWith("file_") ? input?["path"]?.ToString() ?? "" : input?.ToJsonString() ?? "{}";

    private static object _text(string text, bool failed) => new { content = new[] { new { type = "text", text } }, isError = failed };

    private static object _describe(AgentTool tool) => new
    {
        name = tool.Name,
        description = tool.Description,
        inputSchema = new
        {
            type = "object",
            properties = tool.Fields.ToDictionary(f => f.Name, f => new { type = "string", description = f.Description }),
            required = tool.Fields.Where(f => f.Required).Select(f => f.Name).ToArray(),
        },
    };
}
