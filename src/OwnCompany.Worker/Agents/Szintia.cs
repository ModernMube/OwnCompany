using OwnCompany.Core;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Worker.Agents;

/// <summary>The assistant. Takes the owner's requests one by one and answers on Telegram.</summary>
public class Szintia : Desk
{
    public Szintia(DeskTools tools) : base(Staff.Szintia, tools) { }

    protected override async Task Handle(WorkItem item, CancellationToken token)
    {
        string _reply = item.Details.Trim().ToLowerInvariant() switch
        {
            "/iroda" => _officeList(),
            "/feladatok" => _openList(),
            "/keret" => _quota(),
            "/ma" => _today(),
            _ => await Tools.Runner.Run(Staff.Szintia, item.Id, Tools.Chat.Recent(8), _request(item), _tools(item), false, token)
        };
        if (Tools.Work.CloseWithReply(item, _reply)) Tools.Audit.Write(Staff.Szintia, "replied", item.Id, _reply);
    }

    protected override void GiveUp(WorkItem item, string reason)
        => Tools.Work.ToOffice(item.Id, OfficeItemKind.Question, Staff.Szintia, Texts.CantProcess);

    private string _request(WorkItem item)
    {
        string _text = $"[sent {Tools.Time.Show(item.Created)}, now {Tools.Time.Show(DateTime.UtcNow)}]\n{(Tools.Quota.Status.TightUntil == null ? "" : $"[{Tools.Quota.Describe()}]\n")}{item.Details}";
        foreach (WorkNote _note in Tools.Work.Notes(item.Id).Where(n => n.Author == Staff.Owner))
            _text += "\n\nThe owner added later: " + _note.Text;
        return _text;
    }

    /// <summary>The day in a few lines, straight from the books.</summary>
    private string _today()
    {
        DateTime _midnight = Tools.Time.FromLocal(Tools.Time.ToLocal(DateTime.UtcNow).Date);
        List<WorkItem> _open = Tools.Work.Open();
        List<WorkItem> _due = _open.Where(w => w.SourceType != "reminder" && w.ParentId == null && w.DueAt < _midnight.AddDays(2)).OrderBy(w => w.DueAt).ToList();
        (List<RegistryEntry> _letters, int _leftOut) = Tools.Registry.Since(_midnight);

        string _text = string.Format(Texts.TodayOffice, _open.Count(w => w.Status == WorkStatus.InOffice));
        _text += "\n" + string.Format(Texts.TodayLetters, _letters.Count + _leftOut, _letters.Count(l => l.Kind is LetterKind.Reply or LetterKind.Task));
        if (_due.Count == 0) return _text + "\n" + Texts.TodayNothingDue;
        return _text + "\n" + Texts.TodayDue + "\n" + string.Join("\n", _due.Select(w => $"• {Tools.Time.ToLocal(w.DueAt!.Value):MM.dd. HH:mm} {w.Title} (#{w.Id})"));
    }

    private string _quota()
    {
        QuotaStatus _now = Tools.Quota.Status;
        string _text = string.Format(Texts.QuotaLine, _percent(_now.FiveHour), _percent(_now.Weekly));
        return _now.TightUntil == null ? _text : _text + " " + string.Format(Texts.QuotaTight, Tools.Time.ToLocal(_now.TightUntil.Value).ToString("MM.dd. HH:mm"));
    }

    private static string _percent(PlanWindow? window) => window == null ? "?" : $"{window.Used * 100:0}%";

    private string _officeList()
    {
        List<WorkItem> _waiting = Tools.Work.Open().Where(w => w.Status == WorkStatus.InOffice).ToList();
        if (_waiting.Count == 0) return Texts.OfficeEmpty;
        return Texts.OfficeList + "\n" + string.Join("\n", _waiting.Select(w => $"• {Texts.KindName(w.OfficeKind)} (#{w.Id}): {w.Title}"));
    }

    private string _openList()
    {
        List<WorkItem> _busy = Tools.Work.Open().Where(w => w.Status != WorkStatus.InOffice && w.Assignee != Staff.Szintia).ToList();
        if (_busy.Count == 0) return Texts.NothingOpen;
        return Texts.OpenList + "\n" + string.Join("\n", _busy.Select(w =>
        {
            DateTime? _when = w.StartAt ?? w.DueAt;
            string _who = w.Assignee == null ? "" : Tools.Staff.NameOf(w.Assignee) + ", ";
            return $"• #{w.Id} {w.Title} ({_who}{Texts.StatusName(w.Status)}{(_when == null ? "" : $", {Tools.Time.ToLocal(_when.Value):yyyy.MM.dd. HH:mm}")})";
        }));
    }

    /// <summary>Tasks are numbered within the request, so a second run finds the ones the first run made.</summary>
    private AgentTool[] _tools(WorkItem request)
    {
        int _count = 0;
        return new AgentTool[]
        {
            new AgentTool("work_create", "Creates a task for the manager, who assigns it to the right colleague.",
                new ToolField[]
                {
                    new ToolField("title", "Short title, in Hungarian"),
                    new ToolField("details", "The full request with every detail the owner gave"),
                    new ToolField("urgent", "yes, if it can't wait for the Claude plan to refill", false),
                    new ToolField("due_at", "Deadline in the owner's local time, yyyy-MM-ddTHH:mm. Leave out if there is none", false),
                    new ToolField("start_at", "When work should start, same format. Only if the owner wants it later or regularly", false),
                    new ToolField("repeat", "daily, weekdays, weekly or monthly. Needs start_at, which is the first occasion", false),
                },
                input =>
                {
                    string? _due = input.Optional("due_at");
                    string? _start = input.Optional("start_at");
                    string? _repeat = input.Optional("repeat");
                    if (_repeat != null && !Scheduler.Repeats.Contains(_repeat)) throw new ArgumentException("repeat has to be daily, weekdays, weekly or monthly");
                    if (_repeat != null && _start == null) throw new ArgumentException("repeat needs start_at");

                    WorkItem _new = Tools.Work.Add(new NewWork(input.Text("title"), input.Text("details"), "agent", $"{request.Id}:{_count++}")
                    {
                        ParentId = request.Id,
                        Assignee = Staff.Adam,
                        Status = _start == null ? WorkStatus.New : WorkStatus.Scheduled,
                        DueAt = _due == null ? null : Tools.Time.Parse(_due),
                        StartAt = _start == null ? null : Tools.Time.Parse(_start),
                        Schedule = _repeat,
                        IsUrgent = input.Optional("urgent") == "yes",
                    });
                    return $"Stored as task #{_new.Id}: {_new.Title}{(_new.StartAt == null ? "" : ", starts " + Tools.Time.Show(_new.StartAt))}";
                }),

            new AgentTool("reminder_create", "Sets a one-time reminder. It arrives on Telegram at the given time, even if the main machine is off.",
                new ToolField[]
                {
                    new ToolField("text", "What to remind the owner of, in Hungarian"),
                    new ToolField("due_at", "When, in the owner's local time, yyyy-MM-ddTHH:mm"),
                },
                input =>
                {
                    DateTime _due = Tools.Time.Parse(input.Text("due_at"));
                    if (_due < DateTime.UtcNow) throw new ArgumentException($"that time has passed, it is {Tools.Time.Show(DateTime.UtcNow)} now");
                    WorkItem _new = Tools.Work.Add(new NewWork(input.Text("text"), "", "reminder", $"{request.Id}:{_count++}")
                    {
                        ParentId = request.Id,
                        Status = WorkStatus.Scheduled,
                        DueAt = _due,
                    });
                    return $"Reminder #{_new.Id} set for {Tools.Time.Show(_new.DueAt)}";
                }),

            new AgentTool("work_list", "Lists the open tasks and reminders.", new ToolField[0],
                input =>
                {
                    List<string> _lines = Tools.Work.Open().Where(w => w.Id != request.Id)
                        .Select(w => $"#{w.Id} [{w.Status}] {w.Title}, assignee: {Tools.Staff.NameOf(w.Assignee)}, starts: {Tools.Time.Show(w.StartAt)}, due: {Tools.Time.Show(w.DueAt)}")
                        .ToList();
                    return _lines.Count == 0 ? "Nothing is open." : string.Join("\n", _lines);
                }),

            new AgentTool("work_read", "Shows one task with everything said about it, open or finished.",
                new ToolField[] { new ToolField("id", "Task number, digits only") },
                input =>
                {
                    if (!long.TryParse(input.Text("id"), out long _id) || Tools.Work.Get(_id) is not { } _item) throw new ArgumentException("no such task");
                    return $"#{_item.Id} [{_item.Status}] {_item.Title}\n{_item.Details}\n"
                        + string.Join("\n", Tools.Work.Notes(_id).Select(n => $"{Tools.Staff.NameOf(n.Author)}: {n.Text}"));
                }),
        };
    }
}
