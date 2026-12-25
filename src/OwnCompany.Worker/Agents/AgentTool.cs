using System.Text.Json;

namespace OwnCompany.Worker.Agents;

/// <summary>Something an agent may do. Which agent gets which tool is decided in code, not in the prompt.</summary>
public record AgentTool(string Name, string Description, ToolField[] Fields, Func<ToolInput, string> Run);

/// <summary>One text parameter of a tool.</summary>
public record ToolField(string Name, string Description, bool Required = true);

/// <summary>What the model sent. A missing field throws, and the message goes back to the model.</summary>
public class ToolInput
{
    private readonly IReadOnlyDictionary<string, JsonElement> _values;

    public ToolInput(IReadOnlyDictionary<string, JsonElement> values) { _values = values; }

    public string? Optional(string name)
        => _values.TryGetValue(name, out JsonElement v) && v.ValueKind == JsonValueKind.String && v.GetString() != "" ? v.GetString() : null;

    public string Text(string name) => Optional(name) ?? throw new ArgumentException($"'{name}' is required and has to be text");
}
