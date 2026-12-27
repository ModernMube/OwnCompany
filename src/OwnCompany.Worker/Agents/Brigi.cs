using System.Text;
using OwnCompany.Core;
using OwnCompany.Worker.Files;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Worker.Agents;

/// <summary>
/// The secretary. Reads what's new, and finds what's old when Ádám asks. Strangers wrote most of it, so while sorting
/// she has no tools at all: her answer is a table, and the program decides what happens with it.
/// </summary>
public class Brigi : Desk
{
    private const int _longestExcerpt = 1200;
    private const int _longestSummary = 300;
    private readonly FileRoom _room;
    private readonly WorkFiles _files;

    public Brigi(DeskTools tools, FileRoom room, WorkFiles files) : base(Staff.Brigi, tools)
    {
        _room = room;
        _files = files;
    }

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
        List<Document> _letters = Tools.Registry.InBag(item.Id);
        List<Sorting> _sorted = new List<Sorting>();
        if (_letters.Count > 0)
        {
            string _answer = await Tools.Runner.Run(Staff.Brigi, item.Id, new List<ChatLine>(), _describe(_letters), new AgentTool[0], false, token);
            _sorted = _answer.Split('\n').Select(l => _parse(l, _letters)).OfType<Sorting>().DistinctBy(s => s.Id).ToList();
        }
        int _left = Tools.Registry.Sort(item, _sorted);
        Tools.Audit.Write(Staff.Brigi, "sorted", item.Id, string.Join(", ", _sorted.Select(s => $"{s.Id}: {s.Kind}")));
        if (_left > 0) throw new AgentFailedException($"{_left} documents are still unsorted");
    }

    private string _describe(List<Document> letters)
    {
        StringBuilder _text = new StringBuilder($"[now {Tools.Time.Show(DateTime.UtcNow)}]\nNew documents to sort:\n");
        foreach (Document _letter in letters)
        {
            RegistryEntry _entry = _letter.Entry;
            string _body = _letter.Text.Cut(_longestExcerpt);
            if (Tools.Registry.CorrectionFor(_entry.Address) is { } _kind) _text.AppendLine($"\nNote: the owner sorted this sender's earlier letter as {_kind.ToString().ToLower()}.");
            if (_entry.Type == DocumentType.File)
            {
                if (_body == "") _body = "[the program can't read what's in this file, go by its name]";
                _text.AppendLine($"\n<letter no=\"{_entry.Id}\" type=\"file\">\nFile name: {Registry.Harmless(_entry.Subject)}\n\n{Registry.Harmless(_body)}\n</letter>");
                continue;
            }
            _text.AppendLine($"\n<letter no=\"{_entry.Id}\">\nFrom: {Registry.Harmless(_entry.Partner)} <{_entry.Address}>");
            _text.AppendLine($"Subject: {Registry.Harmless(_entry.Subject)}\nReceived: {Tools.Time.Show(_entry.At)}");
            if (_entry.Attachments != "") _text.AppendLine("Attachments: " + Registry.Harmless(_entry.Attachments));
            _text.AppendLine($"\n{Registry.Harmless(_body)}\n</letter>");
        }
        return _text.ToString();
    }

    /// <summary>Null for a line that isn't in the agreed form, that letter goes around again. A deadline that was over before the letter came is no use.</summary>
    private Sorting? _parse(string line, List<Document> letters)
    {
        string[] _cells = line.Split('|', 4, StringSplitOptions.TrimEntries);
        if (_cells.Length < 4 || !Enum.TryParse(_cells[1], true, out LetterKind _kind) || !Enum.IsDefined(_kind) || _cells[3] == "") return null;
        if (letters.FirstOrDefault(l => l.Entry.Id.ToString() == _cells[0]) is not { } _letter) return null;
        try
        {
            DateTime? _due = _cells[2] is "-" or "" ? null : Tools.Time.Parse(_cells[2]);
            if (_due < _letter.Entry.At) _due = null;
            return new Sorting(_letter.Entry.Id, _kind, _due, _cells[3].Cut(_longestSummary));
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
            new AgentTool("registry_search",
                "Lists registered documents, incoming and outgoing, newest first, twenty at most. Every word has to appear in the document, its sender or its subject.",
                new ToolField[]
                {
                    new ToolField("words", "One or two telling words, beginnings are enough. Leave out to see the latest ones", false),
                    new ToolField("type", "mail, file or outgoing", false),
                    new ToolField("status", "waiting, processing or closed", false),
                },
                input =>
                {
                    RegistryFilter _filter = new RegistryFilter(Type: _choice<DocumentType>(input, "type"), Status: _choice<DocumentStatus>(input, "status"));
                    List<RegistryEntry> _found = Tools.Registry.Find(input.Optional("words") ?? "", _filter, 20);
                    return _found.Count == 0 ? "Nothing like that in the registry." : string.Join("\n", _found.Select(_line));
                }),

            new AgentTool("registry_read", "Shows what's in one document.",
                new ToolField[] { new ToolField("no", "Registry number, like B-2026/0012") },
                input => Tools.Registry.Quote(input.Text("no")) is { Length: > 0 } _letter ? _letter.Trim() : throw new ArgumentException("no such number")),

            new AgentTool("archive_fetch",
                "Brings out the document itself, from the archive if it's there already, and puts it next to the answer, where the owner can download it. Only if they want to have it.",
                new ToolField[] { new ToolField("no", "Registry number, like B-2026/0012") },
                input =>
                {
                    Document _wanted = Tools.Registry.Read(input.Text("no")) ?? throw new ArgumentException("no such number");
                    FetchedCopy _copy = _room.Fetch(_wanted.Entry).GetAwaiter().GetResult();
                    if (_copy.Path == null) return "It didn't work, tell this to the owner: " + _copy.Problem;
                    _files.Attach(item.ParentId ?? item.Id, _wanted.Entry.Id);
                    return "The owner can download it in the Iroda, next to your answer.";
                }),
        };
        string _request = $"[now {Tools.Time.Show(DateTime.UtcNow)}]\nTask #{item.Id} from {Tools.Staff.NameOf(Staff.Adam)}: {item.Title}\n\n{item.Details}";
        string _result = await Tools.Runner.Run(Staff.Brigi, item.Id, new List<ChatLine>(), _request, _tools, item.IsCareful, token);
        if (Tools.Work.FinishSubtask(item, _result)) Tools.Audit.Write(Staff.Brigi, "finished", item.Id, "");
    }

    private string _line(RegistryEntry entry)
    {
        string _who = entry.Address == "" ? entry.Partner : $"{entry.Partner} <{entry.Address}>";
        string _text = $"{entry.No}, {Tools.Time.Show(entry.At)}, {entry.Type.ToString().ToLower()}, {entry.Status.ToString().ToLower()}, {_who}: {entry.Subject}";
        if (entry.Summary != "") _text += " - " + entry.Summary;
        if (entry.DueAt != null) _text += $" (due {Tools.Time.Show(entry.DueAt)})";
        return _text;
    }

    private static T? _choice<T>(ToolInput input, string field) where T : struct, Enum
    {
        if (input.Optional(field) is not { } _name) return null;
        return Enum.TryParse(_name, true, out T _value) ? _value : throw new ArgumentException($"'{_name}' is not a {field}");
    }
}
