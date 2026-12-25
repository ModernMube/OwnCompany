using System.Text;
using OwnCompany.Core;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Worker.Agents;

/// <summary>
/// The secretary. Sorts the new letters, and finds old ones when Ádám asks. She reads what strangers write, so while sorting
/// she has no tools at all: her answer is a table, and the program decides what happens with it.
/// </summary>
public class Brigi : Desk
{
    private const int _longestExcerpt = 1200;
    private const int _longestSummary = 300;

    public Brigi(DeskTools tools) : base(Staff.Brigi, tools) { }

    protected override Task Handle(WorkItem item, CancellationToken token) => _isBag(item) ? _sort(item, token) : _find(item, token);

    protected override void GiveUp(WorkItem item, string reason)
    {
        if (_isBag(item))
        {
            Tools.Registry.KeepRest(item.Id);
            Tools.Work.ToOffice(item.Id, OfficeItemKind.Question, Staff.Brigi, Texts.CantSort);
        }
        else Tools.Work.FailSubtask(item, reason, string.Format(Texts.ColleagueFailed, Tools.Staff.NameOf(Staff.Brigi), reason));
    }

    private static bool _isBag(WorkItem item) => item.SourceType == "gmail";

    private async Task _sort(WorkItem item, CancellationToken token)
    {
        List<Letter> _letters = Tools.Registry.InBag(item.Id);
        List<Sorting> _sorted = new List<Sorting>();
        if (_letters.Count > 0)
        {
            string _answer = await Tools.Runner.Run(Staff.Brigi, item.Id, new List<ChatLine>(), _describe(_letters), new AgentTool[0], false, token);
            _sorted = _answer.Split('\n').Select(l => _parse(l, _letters)).OfType<Sorting>().DistinctBy(s => s.Id).ToList();
        }
        int _left = Tools.Registry.Sort(item, _sorted);
        Tools.Audit.Write(Staff.Brigi, "sorted", item.Id, string.Join(", ", _sorted.Select(s => $"{s.Id}: {s.Kind}")));
        if (_left > 0) throw new AgentFailedException($"{_left} letters are still unsorted");
    }

    private string _describe(List<Letter> letters)
    {
        StringBuilder _text = new StringBuilder($"[now {Tools.Time.Show(DateTime.UtcNow)}]\nNew letters to sort:\n");
        foreach (Letter _letter in letters)
        {
            RegistryEntry _entry = _letter.Entry;
            string _body = _letter.Text.Length > _longestExcerpt ? _letter.Text[.._longestExcerpt] + "..." : _letter.Text;
            if (Tools.Registry.CorrectionFor(_entry.Address) is { } _kind) _text.AppendLine($"\nNote: the owner sorted this sender's earlier letter as {_kind.ToString().ToLower()}.");
            _text.AppendLine($"\n<letter no=\"{_entry.Id}\">\nFrom: {Registry.Harmless(_entry.Partner)} <{_entry.Address}>\nSubject: {Registry.Harmless(_entry.Subject)}\nReceived: {Tools.Time.Show(_entry.At)}");
            if (_entry.Attachments != "") _text.AppendLine("Attachments: " + Registry.Harmless(_entry.Attachments));
            _text.AppendLine($"\n{Registry.Harmless(_body)}\n</letter>");
        }
        return _text.ToString();
    }

    /// <summary>Null for a line that isn't in the agreed form, that letter goes around again. A deadline that was over before the letter came is no use.</summary>
    private Sorting? _parse(string line, List<Letter> letters)
    {
        string[] _cells = line.Split('|', 4, StringSplitOptions.TrimEntries);
        if (_cells.Length < 4 || !Enum.TryParse(_cells[1], true, out LetterKind _kind) || !Enum.IsDefined(_kind) || _cells[3] == "") return null;
        if (letters.FirstOrDefault(l => l.Entry.Id.ToString() == _cells[0]) is not { } _letter) return null;
        try
        {
            DateTime? _due = _cells[2] is "-" or "" ? null : Tools.Time.Parse(_cells[2]);
            if (_due < _letter.Entry.At) _due = null;
            return new Sorting(_letter.Entry.Id, _kind, _due, _cells[3].Length > _longestSummary ? _cells[3][.._longestSummary] + "..." : _cells[3]);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private async Task _find(WorkItem item, CancellationToken token)
    {
        AgentTool[] _tools =
        {
            new AgentTool("registry_search", "Lists registered letters, newest first, twenty at most. Every word has to appear in the letter, its sender or its subject.",
                new ToolField[]
                {
                    new ToolField("words", "One or two telling words, beginnings are enough. Leave out to see the latest letters", false),
                    new ToolField("kind", "reply, task or invoice", false),
                },
                input =>
                {
                    LetterKind? _kind = null;
                    if (input.Optional("kind") is { } _name) _kind = Enum.TryParse(_name, true, out LetterKind _parsed) ? _parsed : throw new ArgumentException("kind has to be reply, task or invoice");
                    List<RegistryEntry> _found = Tools.Registry.Find(input.Optional("words") ?? "", _kind, 20);
                    return _found.Count == 0 ? "Nothing like that in the registry." : string.Join("\n", _found.Select(e =>
                        $"{e.No}, {Tools.Time.Show(e.At)}, {e.Partner} <{e.Address}>: {e.Subject}{(e.Summary == "" ? "" : " - " + e.Summary)}{(e.DueAt == null ? "" : $" (due {Tools.Time.Show(e.DueAt)})")}"));
                }),

            new AgentTool("registry_read", "Shows one letter in full.",
                new ToolField[] { new ToolField("no", "Registry number, like B-2026/0012") },
                input => Tools.Registry.Quote(input.Text("no")) is { Length: > 0 } _letter ? _letter.Trim() : throw new ArgumentException("no such number")),
        };
        string _request = $"[now {Tools.Time.Show(DateTime.UtcNow)}]\nTask #{item.Id} from {Tools.Staff.NameOf(Staff.Adam)}: {item.Title}\n\n{item.Details}";
        string _result = await Tools.Runner.Run(Staff.Brigi, item.Id, new List<ChatLine>(), _request, _tools, item.IsCareful, token);
        if (Tools.Work.FinishSubtask(item, _result)) Tools.Audit.Write(Staff.Brigi, "finished", item.Id, "");
    }
}
