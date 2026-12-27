using System.Text;
using OwnCompany.Core;
using OwnCompany.Worker.Mail;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Worker.Agents;

/// <summary>
/// The manager. Every run ends in one decision: hand out subtasks, or put something on the owner's desk.
/// The decision is collected first and saved in one go, so a crash halfway leaves no loose ends.
/// </summary>
public class Adam : Desk
{
    private const int _maxSubtasks = 8;
    private const int _excerpt = 400;

    public Adam(DeskTools tools) : base(Staff.Adam, tools) { }

    protected override async Task Handle(WorkItem item, CancellationToken token)
    {
        List<WorkItem> _before = Tools.Work.Subtasks(item.Id);
        List<NewWork> _subtasks = new List<NewWork>();
        (OfficeItemKind kind, string text)? _post = null;
        (string? to, string? subject, string? answerTo, bool isForOwner) _letter = (null, null, null, false);

        List<AgentTool> _tools = new List<AgentTool>
        {
            new AgentTool("work_assign", "Gives a subtask to an available colleague.",
                new ToolField[]
                {
                    new ToolField("assignee", "Id of the colleague: " + string.Join(", ", StaffList.Colleagues.Select(c => c.Id))),
                    new ToolField("title", "Short title, in Hungarian"),
                    new ToolField("details", "Everything the colleague needs to know"),
                    new ToolField("document", "Registry number of the document it is about, like B-2026/0012. Only if this task isn't about that document itself", false),
                    new ToolField("project", "Only for code, for {balint}: name of the project it is about".Replace("{balint}", Tools.Staff.NameOf(Staff.Balint)), false),
                    new ToolField("careful", "yes, if it needs more thinking than usual. Costs more tokens", false),
                },
                input =>
                {
                    if (_post != null) throw new ArgumentException("you already posted to the office in this run");
                    int _count = _before.Count(s => s.Status != WorkStatus.Rejected) + _subtasks.Count;
                    if (_count >= _maxSubtasks) throw new ArgumentException("this task has too many subtasks already, use office_post");
                    StaffMember _who = StaffList.Colleagues.FirstOrDefault(c => c.Id == input.Text("assignee"))
                        ?? throw new ArgumentException($"'{input.Text("assignee")}' is not available");
                    string? _document = input.Optional("document");
                    if (_document != null && Tools.Registry.Read(_document) == null) throw new ArgumentException($"there is no document {_document} in the registry");
                    string? _project = _who.Id == Staff.Balint ? _projectFor(item, _subtasks, input.Optional("project")) : null;
                    _subtasks.Add(new NewWork(input.Text("title"), input.Text("details"), "", "")
                    {
                        RegistryNo = _document,
                        Project = _project,
                        Assignee = _who.Id,
                        DueAt = item.DueAt,
                        IsCareful = input.Optional("careful") == "yes",
                    });
                    return $"{Tools.Staff.NameOf(_who.Id)} gets it when you finish this run. The task comes back to you with the result.";
                }),

            new AgentTool("office_post", "Puts the task on the owner's desk, who gets word about it.",
                new ToolField[]
                {
                    new ToolField("kind", "letter, result, question or notice"),
                    new ToolField("text", "What the owner reads, in Hungarian", false),
                    new ToolField("result_of", "Number of a finished subtask whose result is the text, instead of text", false),
                    new ToolField("reply_to", "Only for a letter: registry number of the mail it answers, if that isn't the one the task is about", false),
                    new ToolField("to", "Only for a letter that isn't a reply: the email address, if the owner, the registry or what is remembered gave one", false),
                    new ToolField("subject", "Only for a letter that isn't a reply: its subject", false),
                    new ToolField("show_first", "Only for a letter: yes, if the owner wants to see it before it goes, or if it promises, agrees to or refuses something they didn't decide", false),
                },
                input =>
                {
                    if (_subtasks.Count > 0) throw new ArgumentException("you assigned subtasks in this run, wait for their results first");
                    OfficeItemKind _kind = input.Text("kind") switch
                    {
                        "letter" => OfficeItemKind.ApprovalRequest,
                        "result" => OfficeItemKind.Result,
                        "question" => OfficeItemKind.Question,
                        "notice" => OfficeItemKind.Notice,
                        _ => throw new ArgumentException("kind has to be letter, result, question or notice")
                    };
                    if (_kind != OfficeItemKind.Question && Tools.Work.Subtasks(item.Id).Any(_isOpen))
                        throw new ArgumentException("somebody is still working on this task. Stop them with work_stop if it isn't needed, or wait for them");
                    if (_kind == OfficeItemKind.ApprovalRequest)
                    {
                        _letter = (input.Optional("to"), input.Optional("subject"), input.Optional("reply_to"), input.Optional("show_first") == "yes");
                        Tools.Letters.Check(item, _letter.to, _letter.answerTo);
                    }
                    string? _number = input.Optional("result_of");
                    if (_kind == OfficeItemKind.Result && _number == null && _isOnlyResearch(_before))
                        throw new ArgumentException("what the researcher found goes over word for word with its sources, use result_of");
                    string _said = _number != null ? _resultOf(_before, _number) : input.Text("text");
                    if (_said.Contains(Tools.Options.DataFolder) || _said.Contains(Tools.Options.OfficeFolder))
                        throw new ArgumentException("there's a path of our own folders in it. The owner downloads the files with a button, write it without the path");
                    _post = (_kind, _said);
                    return "It goes to the office when you finish this run.";
                }),
        };

        if (_before.Any(_isOpen)) _tools.Insert(0, _stopTool(item));

        await Tools.Runner.Run(Staff.Adam, item.Id, new List<ChatLine>(), _describe(item, _before), _tools.ToArray(), false, token);

        if (_post?.kind == OfficeItemKind.ApprovalRequest)
        {
            string? _account = Tools.Mail.CanSend ? Tools.Mail.Account : null;
            Tools.Letters.Post(item, _post.Value.text, _letter.to, _letter.subject, _letter.answerTo, _account, _letter.isForOwner);
        }
        else if (_post != null) Tools.Work.ToOffice(item.Id, _post.Value.kind, Staff.Adam, _post.Value.text);
        else if (_subtasks.Count > 0) Tools.Work.Assign(item, _subtasks);
        else if (_canGoOn(item, _before)) Tools.Work.LetGoOn(item.Id);
        else throw new AgentFailedException("no decision was made");
    }

    private AgentTool _stopTool(WorkItem item) => new AgentTool("work_stop",
        "Stops the colleague who has this subtask, at once. What they did so far is lost, except code.",
        new ToolField[] { new ToolField("id", "Number of the subtask, digits only") },
        input =>
        {
            if (!long.TryParse(input.Text("id").TrimStart('#'), out long _id) || !Tools.Work.StopSubtask(item, _id, Texts.StoppedByAdam))
                throw new ArgumentException("no open subtask with this number, it may have finished already");
            Tools.Audit.Write(Staff.Adam, "stopped_subtask", item.Id, "#" + _id);
            return $"#{_id} is stopped.";
        });

    /// <summary>It's fine if he decides nothing while somebody is still at it, or if they got ready while he was thinking.</summary>
    private bool _canGoOn(WorkItem item, List<WorkItem> before)
    {
        if (Tools.Work.Subtasks(item.Id).Any(_isOpen)) return true;
        return before.Any(s => _isOpen(s) && Tools.Work.Get(s.Id)!.Status == WorkStatus.Closed);
    }

    protected override void GiveUp(WorkItem item, string reason)
        => Tools.Work.ToOffice(item.Id, OfficeItemKind.Question, Staff.Adam, Texts.CantDecide);

    /// <summary>One task is about one project, so that there's one thing to take over at the end.</summary>
    private string? _projectFor(WorkItem item, List<NewWork> subtasks, string? wanted)
    {
        string? _already = Tools.Code.ProjectOf(item.Id) ?? subtasks.FirstOrDefault(s => s.Project != null)?.Project;
        if (wanted == null) return _already;
        if (_already != null && _already != wanted) throw new ArgumentException($"this task is about {_already}, another project needs a task of its own");
        if (Tools.Code.Projects.All(p => p.Name != wanted)) throw new ArgumentException($"there is no project '{wanted}'. The owner can add one in the settings");
        return wanted;
    }

    private static bool _isOpen(WorkItem item) => item.Status is not (WorkStatus.Closed or WorkStatus.Rejected);

    private static bool _isOnlyResearch(List<WorkItem> subtasks)
    {
        List<WorkItem> _done = subtasks.Where(s => s.Status == WorkStatus.Closed).ToList();
        return _done.Count > 0 && _done.All(s => s.Assignee == Staff.Lajos);
    }

    private string _resultOf(List<WorkItem> subtasks, string number)
    {
        WorkItem _sub = subtasks.FirstOrDefault(s => s.Id.ToString() == number.TrimStart('#') && s.Status == WorkStatus.Closed)
            ?? throw new ArgumentException($"'{number}' is not a finished subtask of this task");
        return Tools.Work.Notes(_sub.Id).Last(n => n.Author == _sub.Assignee).Text;
    }

    /// <summary>Only the beginning of each, that's enough to see who needs it.</summary>
    private string _enclosed(WorkItem item)
    {
        List<RegistryEntry> _files = Tools.Registry.Enclosed(item.Id);
        if (_files.Count == 0) return "";
        return $"""

            --- The owner attached {_files.Count} files to this task. Whoever you assign gets the text of all of them, so don't copy it. If a subtask is about
            only one of them, give its number in document. They are registered, but nobody has looked into them yet: if one is an invoice to be recorded,
            {Tools.Staff.NameOf(Staff.Zsuzsa)} only gets it from you. One that can't be read is no use to anybody but {Tools.Staff.NameOf(Staff.Balint)}, who can copy it into
            a project. If the task depends on what's in it, tell the owner.
            """ + string.Concat(_files.Select(f => Tools.Registry.Quote(f.No, _excerpt))) + "\n";
    }

    private string _describe(WorkItem item, List<WorkItem> subtasks)
    {
        List<WorkItem> _open = Tools.Work.Open();
        StringBuilder _text = new StringBuilder();
        _text.AppendLine($"[now {Tools.Time.Show(DateTime.UtcNow)}. {Tools.Quota.Describe()}]");
        _text.AppendLine($"Task #{item.Id}: {item.Title}\nDue: {Tools.Time.Show(item.DueAt)}\n\n{item.Details}");
        if (item.RegistryNo != null) _text.AppendLine($"It is about the document {item.RegistryNo}. Every subtask gets the text of it, so don't copy it.");
        _text.Append(_enclosed(item));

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
        foreach (WorkNote _note in _notes)
        {
            string _who = _note.Author == Staff.Owner ? "Owner" : _note.Author == Staff.Adam ? "You" : Tools.Staff.NameOf(_note.Author);
            string _said = _seen.TryGetValue(_note.Text, out long _from) ? $"(the result of #{_from})" : _note.Text;
            _text.AppendLine($"{_who}: {_said}");
        }

        if (subtasks.Any(_isOpen))
        {
            string _busy = string.Join(", ", subtasks.Where(_isOpen).Select(s => "#" + s.Id));
            _text.AppendLine($"\n--- This came while colleagues are at work: {_busy}. What the last line says counts now.");
            _text.AppendLine("Before anything else stop everyone whose work it makes useless, with work_stop, they burn tokens until then. Then give out the work again with");
            _text.AppendLine("work_assign, with all the details and the change in them. Leave alone whoever it doesn't concern. If it concerns nobody, just finish without a tool.");
        }

        if (Tools.Letters.Get(item.Id) is { } _draft && _notes.All(n => LetterText.Split(n.Text).body != _draft.Body))
            _text.AppendLine($"\n--- The letter as the owner changed it, go on from this one\nTo: {_draft.To}\nSubject: {_draft.Subject}\n\n{_draft.Body}");

        string _projects = string.Join(", ", Tools.Code.Projects.Select(p => p.Name));
        if (_projects == "") _projects = "none, the owner can add them in the settings";
        _text.AppendLine($"\n--- Projects {Tools.Staff.NameOf(Staff.Balint)} can work on: {_projects}");
        _text.AppendLine("\n--- Colleagues");
        foreach (StaffMember _member in StaffList.All.Where(m => m.Id != Staff.Szintia && m.Id != Staff.Adam))
        {
            string _state = _member.IsActive ? $"Available, {_open.Count(w => w.Assignee == _member.Id)} tasks in hand" : "Not available yet";
            _text.AppendLine($"{_member.Id} ({Tools.Staff.NameOf(_member.Id)}): {_member.Skills}. {_state}");
        }
        return _text.ToString();
    }
}
