using System.Text;
using OwnCompany.Core;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Worker.Agents;

/// <summary>
/// The manager. Every run ends in one decision: hand out subtasks, or put something on the owner's desk.
/// The decision is collected first and saved in one go, so a crash halfway leaves no loose ends.
/// </summary>
public class Adam : Desk
{
    private const int _maxSubtasks = 8;

    public Adam(DeskTools tools) : base(Staff.Adam, tools) { }

    protected override async Task Handle(WorkItem item, CancellationToken token)
    {
        List<WorkItem> _before = Tools.Work.Subtasks(item.Id);
        List<NewWork> _subtasks = new List<NewWork>();
        (OfficeItemKind kind, string text)? _post = null;

        AgentTool[] _tools =
        {
            new AgentTool("work_assign", "Gives a subtask to an available colleague.",
                new ToolField[]
                {
                    new ToolField("assignee", "Id of the colleague: " + string.Join(", ", StaffList.Colleagues.Select(c => c.Id))),
                    new ToolField("title", "Short title, in Hungarian"),
                    new ToolField("details", "Everything the colleague needs to know"),
                    new ToolField("document", "Registry number of the letter it is about, like B-2026/0012. Only if this task isn't about that letter itself", false),
                    new ToolField("careful", "yes, if it needs more thinking than usual. Costs more tokens", false),
                },
                input =>
                {
                    if (_post != null) throw new ArgumentException("you already posted to the office in this run");
                    if (_before.Count + _subtasks.Count >= _maxSubtasks) throw new ArgumentException("this task has too many subtasks already, use office_post");
                    StaffMember _who = StaffList.Colleagues.FirstOrDefault(c => c.Id == input.Text("assignee"))
                        ?? throw new ArgumentException($"'{input.Text("assignee")}' is not available");
                    string? _document = input.Optional("document");
                    if (_document != null && Tools.Registry.Letter(_document) == null) throw new ArgumentException($"there is no letter {_document} in the registry");
                    _subtasks.Add(new NewWork(input.Text("title"), input.Text("details"), "", "") { RegistryNo = _document, Assignee = _who.Id, DueAt = item.DueAt, IsCareful = input.Optional("careful") == "yes" });
                    return $"{Tools.Staff.NameOf(_who.Id)} gets it when you finish this run. The task comes back to you with the result.";
                }),

            new AgentTool("office_post", "Puts the task on the owner's desk, who gets word about it.",
                new ToolField[]
                {
                    new ToolField("kind", "result, question or notice"),
                    new ToolField("text", "What the owner reads, in Hungarian", false),
                    new ToolField("result_of", "Number of a finished subtask whose result is the text, instead of text", false),
                },
                input =>
                {
                    if (_subtasks.Count > 0) throw new ArgumentException("you assigned subtasks in this run, wait for their results first");
                    OfficeItemKind _kind = input.Text("kind") switch
                    {
                        "result" => OfficeItemKind.Result,
                        "question" => OfficeItemKind.Question,
                        "notice" => OfficeItemKind.Notice,
                        _ => throw new ArgumentException("kind has to be result, question or notice")
                    };
                    _post = (_kind, input.Optional("result_of") is { } _number ? _resultOf(_before, _number) : input.Text("text"));
                    return "It goes to the office when you finish this run.";
                }),
        };

        await Tools.Runner.Run(Staff.Adam, item.Id, new List<ChatLine>(), _describe(item, _before), _tools, false, token);

        if (_post != null) Tools.Work.ToOffice(item.Id, _post.Value.kind, Staff.Adam, _post.Value.text);
        else if (_subtasks.Count > 0) Tools.Work.Assign(item, _subtasks);
        else throw new AgentFailedException("no decision was made");
    }

    protected override void GiveUp(WorkItem item, string reason)
        => Tools.Work.ToOffice(item.Id, OfficeItemKind.Question, Staff.Adam, Texts.CantDecide);

    private string _resultOf(List<WorkItem> subtasks, string number)
    {
        WorkItem _sub = subtasks.FirstOrDefault(s => s.Id.ToString() == number.TrimStart('#') && s.Status == WorkStatus.Closed)
            ?? throw new ArgumentException($"'{number}' is not a finished subtask of this task");
        return Tools.Work.Notes(_sub.Id).Last(n => n.Author == _sub.Assignee).Text;
    }

    private string _describe(WorkItem item, List<WorkItem> subtasks)
    {
        List<WorkItem> _open = Tools.Work.Open();
        StringBuilder _text = new StringBuilder();
        _text.AppendLine($"[now {Tools.Time.Show(DateTime.UtcNow)}. {Tools.Quota.Describe()}]");
        _text.AppendLine($"Task #{item.Id}: {item.Title}\nDue: {Tools.Time.Show(item.DueAt)}\n\n{item.Details}");
        if (item.RegistryNo != null) _text.AppendLine($"It is about the letter {item.RegistryNo}. Every subtask gets the letter itself, so don't copy it.");

        Dictionary<string, long> _seen = new Dictionary<string, long>();
        foreach (WorkItem _sub in subtasks)
        {
            _text.AppendLine($"\n--- Subtask #{_sub.Id} for {Tools.Staff.NameOf(_sub.Assignee)}, {_sub.Status}: {_sub.Title}");
            foreach (WorkNote _note in Tools.Work.Notes(_sub.Id))
            {
                _text.AppendLine(_note.Text);
                _seen[_note.Text] = _sub.Id;
            }
        }

        List<WorkNote> _notes = Tools.Work.Notes(item.Id);
        if (_notes.Count > 0) _text.AppendLine("\n--- What was said in the office so far, the last line is the newest");
        foreach (WorkNote _note in _notes) _text.AppendLine($"{(_note.Author == Staff.Owner ? "Owner" : _note.Author == Staff.Adam ? "You" : Tools.Staff.NameOf(_note.Author))}: {(_seen.TryGetValue(_note.Text, out long _from) ? $"(the result of #{_from})" : _note.Text)}");

        _text.AppendLine("\n--- Colleagues");
        foreach (StaffMember _who in StaffList.All.Where(m => m.Id != Staff.Szintia && m.Id != Staff.Adam))
            _text.AppendLine($"{_who.Id} ({Tools.Staff.NameOf(_who.Id)}): {_who.Skills}. {(_who.IsActive ? $"Available, {_open.Count(w => w.Assignee == _who.Id)} tasks in hand" : "Not available yet")}");
        return _text.ToString();
    }
}
