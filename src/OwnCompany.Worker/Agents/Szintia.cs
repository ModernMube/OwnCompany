using System.Text.RegularExpressions;
using OwnCompany.Core;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Worker.Agents;

/// <summary>The assistant. Takes the owner's requests one by one and answers on Telegram.</summary>
public class Szintia : Desk
{
    private const int _lettersADay = 5;

    public Szintia(DeskTools tools) : base(Staff.Szintia, tools) { }

    protected override async Task Handle(WorkItem item, CancellationToken token)
    {
        List<string> _remembered = new List<string>();
        string? _answered = _command(item);
        string _reply = _answered ?? item.Details.Trim().ToLowerInvariant() switch
        {
            "/iroda" => _officeList(),
            "/feladatok" => _openList(),
            "/keret" => _quota(),
            "/ma" => _today(),
            "/szamlak" or "/számlák" => _bills(),
            _ => await Tools.Runner.Run(Staff.Szintia, item.Id, Tools.Chat.Recent(8), _request(item), _tools(item, _remembered), false, token)
        };
        //The audit log is forever, so what's in the memory stays out of it
        string _log = _answered == null ? _reply : item.Details.Trim().Split(' ', '\n')[0];
        if (_remembered.Count > 0) _reply += "\n\n" + string.Join("\n", _remembered);
        if (Tools.Work.CloseWithReply(item, _reply)) Tools.Audit.Write(Staff.Szintia, "replied", item.Id, _log);
    }

    protected override void GiveUp(WorkItem item, string reason)
        => Tools.Work.ToOffice(item.Id, OfficeItemKind.Question, Staff.Szintia, Texts.CantProcess);

    /// <summary>The commands of the memory and of the mandate. They come from the owner's fingers and no model has a say in them. Null if it's something else.</summary>
    private string? _command(WorkItem item)
    {
        Match _asked = Regex.Match(item.Details.Trim(), @"^/(szab[aá]ly|felejt|megjegyez|mem[oó]ria|megb[ií]z[aá]s|visszavon)(?:@\w+)?(?:\s+(?<rest>.*))?$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (!_asked.Success || item.SourceType != "telegram") return null;
        string _name = _asked.Groups[1].Value.ToLowerInvariant();
        string _rest = _asked.Groups["rest"].Value.Trim();
        try
        {
            if (_name.StartsWith("mem")) return _memoryList();
            if (_name.StartsWith("szab")) return _rule(_rest);
            //It was carried out as it came in, see RelaySync. Doing it again could hit a newer mandate
            if (_name == "visszavon") return Texts.MandateRevoked;
            if (_name.StartsWith("megb")) return _mandate(item, _rest);
            if (!long.TryParse(_rest.TrimStart('#'), out long _id)) return Texts.MemoryCommandHelp;
            if (_name == "megjegyez") return string.Format(Texts.MemorySaved, _id, Tools.Memory.Keep(_id).Text);
            Tools.Memory.Forget(_id, true);
            return string.Format(Texts.MemoryForgotten, _id);
        }
        catch (Exception ex) when (ex is MemoryRefusedException or MandateRefusedException)
        {
            return ex.Message;
        }
    }

    /// <summary>On Telegram only the narrowest kind can be given, the rest needs the settings.</summary>
    private string _mandate(WorkItem item, string days)
    {
        if (days == "") return Tools.Mandates.Current is { } _now ? _line(_now) : Texts.MandateNone + "\n\n" + string.Format(Texts.MandateHelp, _lettersADay);
        if (!Regex.IsMatch(days, @"^\d{1,3}( nap(ra)?)?$")) return string.Format(Texts.MandateHelp, _lettersADay);
        Mandate _new = Tools.Mandates.Give(new MandateEdit(MandateScope.Replies, "", _lettersADay, int.Parse(days.Split(' ')[0])), item.Created);
        Tools.Audit.Write(Staff.Owner, "mandate_given", item.Id, $"#{_new.Id}, Telegram, {_new.Scope}, {_new.DailyLimit} a day until {_new.ExpiresAt:u}");
        return _line(_new);
    }

    private string _revoke(long workId)
    {
        if (Tools.Mandates.Revoke()) Tools.Audit.Write(Staff.Owner, "mandate_revoked", workId, "");
        return Texts.MandateRevoked;
    }

    private string _line(Mandate mandate) => string.Format(Texts.MandateLine, mandate.Scope == MandateScope.Replies ? Texts.MandateReplies : Texts.MandateLetters,
        mandate.Partners.Count == 0 ? Texts.MandateKnown : string.Format(Texts.MandateNamed, string.Join(", ", mandate.Partners)), mandate.DailyLimit, mandate.SentToday, Tools.Time.ToLocal(mandate.ExpiresAt).ToString("yyyy.MM.dd. HH:mm"));

    private string _rule(string text)
    {
        List<MemoryEntry> _rules = Tools.Memory.All().Where(m => m.Level == MemoryLevel.Core).ToList();
        if (text == "") return (_rules.Count == 0 ? Texts.NoRules : string.Join("\n", _rules.Select(_line))) + "\n\n" + Texts.RuleHelp;
        Match _numbered = Regex.Match(text, @"^#(\d{1,9})\s*(.*)$", RegexOptions.Singleline);
        if (!_numbered.Success) return _saved(Tools.Memory.Add(new MemoryEdit(MemoryLevel.Core, MemoryEntry.Global, MemoryKind.Rule, text), Staff.Owner, true));
        MemoryEntry? _old = _rules.FirstOrDefault(m => m.Id == long.Parse(_numbered.Groups[1].Value));
        if (_old == null) return Texts.MemoryGone;
        return _numbered.Groups[2].Value == "" ? Texts.RuleHelp : _saved(Tools.Memory.Change(_old.Id, new MemoryEdit(MemoryLevel.Core, _old.Scope, _old.Kind, _numbered.Groups[2].Value), Staff.Owner, true));

        string _saved(MemoryEntry rule) => string.Format(Texts.RuleSaved, rule.Id, rule.Text);
    }

    private string _memoryList()
    {
        List<IGrouping<MemoryLevel, MemoryEntry>> _levels = Tools.Memory.All().GroupBy(m => m.Level).OrderBy(g => g.Key).ToList();
        if (_levels.Count == 0) return Texts.MemoryNothing;
        return string.Join("\n\n", _levels.Select(g => $"{Texts.LevelName(g.Key)}:\n" + string.Join("\n", g.Take(12).Select(_line)) + (g.Count() > 12 ? $"\n(+{g.Count() - 12})" : "")));
    }

    private string _line(MemoryEntry entry)
        => $"• #{entry.Id} {(entry.Kind == MemoryKind.Guide ? (entry.Scope == Staff.Balint ? Texts.CodeGuide : Texts.WritingGuide) : entry.Text.Length > 160 ? entry.Text[..160] + "..." : entry.Text)}{(entry.Scope == MemoryEntry.Global || entry.Kind == MemoryKind.Guide ? "" : $" ({Tools.Staff.NameOf(entry.Scope)})")}";

    private string _request(WorkItem item)
    {
        string _text = $"[sent {Tools.Time.Show(item.Created)}, now {Tools.Time.Show(DateTime.UtcNow)}]\n{(Tools.Quota.Status.TightUntil == null ? "" : $"[{Tools.Quota.Describe()}]\n")}{(Tools.Mandates.Current is { } _now ? $"[mandate in force: {_line(_now)}]\n" : "")}{item.Details}";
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
        List<Bill> _bills = Tools.Bills.Open().Where(b => b.Direction == BillDirection.Payable && b.Due <= Tools.Bills.Today.AddDays(1)).ToList();
        if (_due.Count + _bills.Count == 0) return _text + "\n" + Texts.TodayNothingDue;
        return _text + "\n" + Texts.TodayDue + "\n" + string.Join("\n", _due.Select(w => $"• {Tools.Time.ToLocal(w.DueAt!.Value):MM.dd. HH:mm} {w.Title} (#{w.Id})").Concat(_bills.Select(_line)));
    }

    private string _bills()
    {
        List<Bill> _open = Tools.Bills.Open();
        if (_open.Count == 0) return Texts.NoBills;
        return string.Join("\n\n", _open.GroupBy(b => b.Direction).OrderBy(g => g.Key).Select(g => (g.Key == BillDirection.Payable ? Texts.BillsToPay : Texts.BillsToCome) + "\n"
            + string.Join("\n", g.Take(20).Select(_line)) + (g.Count() > 20 ? $"\n(+{g.Count() - 20})" : "")));
    }

    private string _line(Bill bill) => $"• {Tools.Bills.Show(bill)}, {(bill.Due == null ? Texts.NoDue : $"{bill.Due:yyyy.MM.dd.}")}{(bill.Due < Tools.Bills.Today ? " " + Texts.IsLate : "")}";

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
    private AgentTool[] _tools(WorkItem request, List<string> remembered)
    {
        int _count = 0;
        //Titles and notes of tasks can hold a stranger's words. Whoever has read those can't write into the memory any more
        bool _hasReadTasks = false;
        return new AgentTool[]
        {
            new AgentTool("work_create", "Creates a task for the manager, who assigns it to the right colleague.",
                new ToolField[]
                {
                    new ToolField("title", "Short title, in Hungarian"),
                    new ToolField("details", "The full request with every detail the owner gave"),
                    new ToolField("document", "Registry number of the document it is about, like B-2026/0012, if the owner gave one", false),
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

                    string? _no = input.Optional("document");
                    long? _document = _no == null ? null : Tools.Registry.Read(_no)?.Entry.Id ?? throw new ArgumentException($"there is no document {_no} in the registry");

                    NewWork _work = new NewWork(input.Text("title"), input.Text("details"), "agent", $"{request.Id}:{_count++}")
                    {
                        ParentId = request.Id,
                        Assignee = Staff.Adam,
                        Status = _start == null ? WorkStatus.New : WorkStatus.Scheduled,
                        DueAt = _due == null ? null : Tools.Time.Parse(_due),
                        StartAt = _start == null ? null : Tools.Time.Parse(_start),
                        Schedule = _repeat,
                        IsUrgent = input.Optional("urgent") == "yes",
                    };
                    WorkItem _new = _document == null ? Tools.Work.Add(_work) : Tools.Registry.GiveTask(_document.Value, _work)!;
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
                    _hasReadTasks = true;
                    List<string> _lines = Tools.Work.Open().Where(w => w.Id != request.Id)
                        .Select(w => $"#{w.Id} [{w.Status}] {w.Title}, assignee: {Tools.Staff.NameOf(w.Assignee)}, starts: {Tools.Time.Show(w.StartAt)}, due: {Tools.Time.Show(w.DueAt)}")
                        .ToList();
                    return _lines.Count == 0 ? "Nothing is open." : string.Join("\n", _lines);
                }),

            new AgentTool("work_read", "Shows one task with everything said about it, open or finished.",
                new ToolField[] { new ToolField("id", "Task number, digits only") },
                input =>
                {
                    _hasReadTasks = true;
                    if (!long.TryParse(input.Text("id"), out long _id) || Tools.Work.Get(_id) is not { } _item) throw new ArgumentException("no such task");
                    return $"#{_item.Id} [{_item.Status}] {_item.Title}\n{_item.Details}\n"
                        + string.Join("\n", Tools.Work.Notes(_id).Select(n => $"{Tools.Staff.NameOf(n.Author)}: {n.Text}"));
                }),

            new AgentTool("mandate_revoke", "Takes back the owner's mandate, so no letter goes out without their approval. For when they ask for that.", new ToolField[0], input => _revoke(request.Id)),

            new AgentTool("memory_save", "Remembers one thing the owner said in this request. Has to come before work_list and work_read, after those nothing can be saved.",
                new ToolField[]
                {
                    new ToolField("text", "What to remember, in Hungarian, a sentence or two"),
                    new ToolField("keep", "long or short"),
                    new ToolField("kind", "fact, preference or correction"),
                    new ToolField("who", "Id of the only colleague it matters to: " + string.Join(", ", StaffList.All.Select(m => m.Id)) + ". Leave out if it's for everybody", false),
                },
                input =>
                {
                    if (_hasReadTasks) throw new ArgumentException("you have read tasks in this run, those can hold words of strangers, so nothing can be saved now. Tell the owner to ask for it in a message of its own");
                    MemoryKind _kind = input.Text("kind") switch { "fact" => MemoryKind.Fact, "preference" => MemoryKind.Preference, "correction" => MemoryKind.Correction, _ => throw new ArgumentException("kind has to be fact, preference or correction") };
                    MemoryLevel _level = input.Text("keep") switch { "long" => MemoryLevel.LongTerm, "short" => MemoryLevel.ShortTerm, _ => throw new ArgumentException("keep has to be long or short") };
                    MemoryEntry _new = _allowed(() => Tools.Memory.Add(new MemoryEdit(_level, input.Optional("who") ?? MemoryEntry.Global, _kind, input.Text("text")), Staff.Szintia, false));
                    string _word = string.Format(Texts.MemorySaved, _new.Id, _new.Text);
                    if (!remembered.Contains(_word)) remembered.Add(_word);
                    return $"Saved as #{_new.Id}";
                }),

            new AgentTool("memory_search", "Looks something up in the memory, if it isn't among what you got already.",
                new ToolField[] { new ToolField("words", "A few telling words") },
                input => Tools.Memory.Search(input.Text("words")) is { Count: > 0 } _found ? string.Join("\n", _found.Select(m => $"#{m.Id} [{m.Level}, {m.Scope}] {m.Text}")) : "Nothing like that."),

            new AgentTool("memory_forget", "Forgets a short-term note. The rest only the owner can delete, then you get what to tell them.",
                new ToolField[] { new ToolField("id", "Number of the memory, digits only") },
                input =>
                {
                    if (!long.TryParse(input.Text("id").TrimStart('#'), out long _id)) throw new ArgumentException("no such memory");
                    _allowed(() => { Tools.Memory.Forget(_id, false); return true; });
                    return $"#{_id} is gone";
                }),
        };
    }

    /// <summary>A refusal has to get back to the model as an answer, it can tell the owner why.</summary>
    private static T _allowed<T>(Func<T> step)
    {
        try { return step(); }
        catch (MemoryRefusedException ex) { throw new ArgumentException(ex.Message); }
    }
}
