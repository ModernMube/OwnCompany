using System.Text.RegularExpressions;
using OwnCompany.Core;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Worker.Agents;

/// <summary>What the owner has changed on the colleagues. Empty fields mean it's still as in StaffList.</summary>
public class StaffFiles
{
    /// <summary>What the subscription runs without extra credits. The one from the settings is added to these.</summary>
    private static readonly string[] _models = { "claude-opus-5-6", "claude-sonnet-5-6", "claude-haiku-5-5" };
    private static readonly string[] _efforts = { "low", "medium", "high", "xhigh", "max" };
    private const int _longestPrompt = 6000;

    private readonly CompanyDb _db;
    private readonly WorkerOptions _options;
    private Dictionary<string, Changes> _changes;

    /// <summary>What the owner changed on somebody, null is still the original.</summary>
    private record Changes(string? Name, string? Prompt, string? Model, string? Effort, long FaceVersion);

    public StaffFiles(CompanyDb db, WorkerOptions options)
    {
        _db = db;
        _options = options;
        _changes = _load();
    }

    public string NameOf(string? id) => _of(id)?.Name ?? StaffList.All.FirstOrDefault(m => m.Id == id)?.Name ?? id ?? "-";

    public long FaceVersionOf(string id) => _of(id)?.FaceVersion ?? 0;

    public byte[]? FaceOf(string id)
        => _db.Query("SELECT Face FROM StaffFiles WHERE Agent=$id AND Face IS NOT NULL", r => r.GetFieldValue<byte[]>(0), ("$id", id)).FirstOrDefault();

    public string ModelOf(string id) => _of(id)?.Model ?? _usualModel(id);

    private string _usualModel(string id) => StaffList.All.First(m => m.Id == id).Model ?? _options.Model;

    /// <summary>Careful work gets one step more than the usual.</summary>
    public string EffortOf(string id, bool isCareful)
    {
        string _usual = _of(id)?.Effort ?? _efforts[0];
        return isCareful ? _efforts[Math.Min(Array.IndexOf(_efforts, _usual) + 1, _efforts.Length - 1)] : _usual;
    }

    /// <summary>The whole system prompt. The rules come last, so they have the final word.</summary>
    public string PromptOf(string id, string ownersRules)
    {
        StaffMember _who = StaffList.All.First(m => m.Id == id);
        return $"You are {NameOf(id)}, {_who.Job} in a small company run by software agents.\n\n{_of(id)?.Prompt ?? _who.Prompt}\n\n"
            + (ownersRules == "" ? "" : $"The owner's standing rules, they win over anything above:\n{ownersRules}\n\n")
            + $"The rules of the company, they win over anything above:\n{_rules(_who)}";
    }

    public StaffProfile Profile(StaffMember who)
    {
        List<string> _choices = _models.Append(_options.Model).Distinct().ToList();
        return new StaffProfile(who.Id, NameOf(who.Id), who.Role, who.IsActive, _of(who.Id)?.Prompt ?? who.Prompt, who.Prompt, _rules(who),
            ModelOf(who.Id), _choices, EffortOf(who.Id, false), _efforts.ToList());
    }

    /// <summary>Returns what's wrong with it, or null if it's saved. Counts from the next task on.</summary>
    public string? Save(string id, StaffEdit edit)
    {
        string _name = edit.Name.Trim();
        string _prompt = edit.Prompt.Trim();
        StaffMember _who = StaffList.All.First(m => m.Id == id);
        if (!Regex.IsMatch(_name, @"^\p{L}[\p{L}\p{M} .'-]{0,23}$")) return Texts.BadName;
        if (StaffList.All.Any(m => m.Id != id && string.Equals(NameOf(m.Id), _name, StringComparison.CurrentCultureIgnoreCase))) return Texts.NameTaken;
        if (_prompt == "") return Texts.PromptEmpty;
        if (_prompt.Length > _longestPrompt) return string.Format(Texts.PromptTooLong, _longestPrompt);
        if (!Profile(_who).Models.Contains(edit.Model) || !_efforts.Contains(edit.Effort)) return Texts.UnknownModel;

        long _face = edit.IsFaceDropped ? 0 : FaceVersionOf(id);
        if (edit.Face != null) _face = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        _db.Exec("""
            INSERT INTO StaffFiles(Agent, Name, Prompt, Model, Effort, FaceVersion, Face) VALUES($id, $name, $prompt, $model, $effort, $version, $face)
            ON CONFLICT(Agent) DO UPDATE SET Name=excluded.Name, Prompt=excluded.Prompt, Model=excluded.Model, Effort=excluded.Effort,
                FaceVersion=excluded.FaceVersion, Face=CASE WHEN excluded.FaceVersion=0 THEN NULL ELSE COALESCE(excluded.Face, Face) END
            """,
            ("$id", id), ("$name", _name == _who.Name ? null : _name), ("$prompt", _prompt == _who.Prompt ? null : _prompt),
            ("$model", edit.Model == _usualModel(id) ? null : edit.Model), ("$effort", edit.Effort == _efforts[0] ? null : edit.Effort),
            ("$version", _face), ("$face", edit.Face));
        _changes = _load();
        return null;
    }

    private Changes? _of(string? id) => id == null ? null : _changes.GetValueOrDefault(id);

    private string _rules(StaffMember who) => Regex.Replace(who.Rules, @"\{(\w+)\}", m => NameOf(m.Groups[1].Value));

    private Dictionary<string, Changes> _load()
        => _db.Query("SELECT Agent, Name, Prompt, Model, Effort, FaceVersion FROM StaffFiles", r => (id: r.GetString(0), file: new Changes(
            r.IsDBNull(1) ? null : r.GetString(1),
            r.IsDBNull(2) ? null : r.GetString(2),
            r.IsDBNull(3) ? null : r.GetString(3),
            r.IsDBNull(4) ? null : r.GetString(4),
            r.GetInt64(5)))).ToDictionary(f => f.id, f => f.file);
}
