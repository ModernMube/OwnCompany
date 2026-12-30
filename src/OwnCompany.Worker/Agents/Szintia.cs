using System.Text.RegularExpressions;
using OwnCompany.Core;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Worker.Agents;

/// <summary>The assistant. Takes the owner's requests one by one and answers on Telegram.</summary>
public class Szintia : Desk
{
    private const int _lettersADay = 5;

    public Szintia(DeskTools tools) : base(Staff.Szintia, tools) { }

    /// <summary>The audit log is forever, so what's in the memory stays out of it. Of those commands only the name gets in.</summary>
    protected override async Task Handle(WorkItem item, CancellationToken token)
    {
        if (item.SourceType == OwnerProfile.Source)
        {
            await Tools.Profile.Write(item, r => Tools.Runner.Run(Staff.Szintia, item.Id, new List<ChatLine>(), r, new AgentTool[0], item.IsCareful, token));
            Tools.Audit.Write(Staff.Szintia, "profile", item.Id, "");
            return;
        }

        List<string> _remembered = new List<string>();
        ProfileStep _step = new ProfileStep();
        bool _isAsking = Tools.Profile.IsAsking;
        string? _answered = _command(item) ?? _quickAnswer(item);
        string _reply = _answered ?? item.Details.Trim().ToLowerInvariant() switch
        {
            "/iroda" => _officeList(),
            "/feladatok" => _openList(),
            "/keret" => _quota(),
            "/ma" => Tools.News.Today(),
            "/szamlak" or "/számlák" => _bills(),
            _ => await Tools.Runner.Run(Staff.Szintia, item.Id, Tools.Chat.Recent(8), _request(item), _tools(item, _remembered, _step), false, token)
        };
        string _log = _isAsking || _step.Answer != null ? "profile" : _answered == null ? _reply : item.Details.Trim().Split(' ', '\n')[0];
        if (_answered == null) _reply += _take(_step, _isAsking);
        if (_remembered.Count > 0) _reply += "\n\n" + string.Join("\n", _remembered);
        if (Tools.Work.CloseWithReply(item, _reply)) Tools.Audit.Write(Staff.Szintia, "replied", item.Id, _log);
        if (item.SourceType == "telegram") Tools.Profile.AskForTime();
    }

    protected override void GiveUp(WorkItem item, string reason)
    {
        if (item.SourceType == OwnerProfile.Source) Tools.Profile.GiveUp(item);
        else Tools.Work.ToOffice(item.Id, OfficeItemKind.Question, Staff.Szintia, Texts.CantProcess);
    }

    /// <summary>What came up about the profile in a run. Only counts if the run gets to its end, a second try would answer two questions.</summary>
    private class ProfileStep
    {
        public string? Answer { get; set; }
        public Action? Plan { get; set; }
    }

    /// <summary>A letter or a skip needs no model. Anything longer could just as well be a request, that's for Szintia to tell.</summary>
    private string? _quickAnswer(WorkItem item)
    {
        if (item.SourceType != "telegram" || !Tools.Profile.IsAsking) return null;
        string _text = item.Details.Trim();
        if (Regex.IsMatch(_text, @"^/?(kihagyom|kihagy|passz|[aá]tugrom)[.!]?$", RegexOptions.IgnoreCase)) return Tools.Profile.Answer(null);
        if (!Regex.IsMatch(_text, @"^[A-Za-z][).]?$") || Tools.Profile.Current.Option(_text[0]) is not { } _option) return null;
        return Tools.Profile.Answer($"{char.ToUpperInvariant(_text[0])}) {_option}");
    }

    /// <summary>What the program adds to Szintia's words while the questions are on.</summary>
    private string _take(ProfileStep step, bool wasAsking)
    {
        string _next = step.Answer == null ? "" : "\n\n" + Tools.Profile.Answer(step.Answer);
        step.Plan?.Invoke();
        if (!Tools.Profile.IsAsking) return _next;
        if (!wasAsking) return "\n\n" + Tools.Profile.Opening();
        return _next != "" ? _next : $"\n\n{Texts.ProfileWaits}\n{Tools.Profile.ShowCurrent()}";
    }

    private string _profile(string rest)
    {
        bool _isAgain = Regex.IsMatch(rest, "^[uú]jra$", RegexOptions.IgnoreCase);
        if (Tools.Work.Open().Any(w => w.SourceType == OwnerProfile.Source && w.IsCareful)) return Texts.ProfileWritten;
        if (!_isAgain && !Tools.Profile.IsAsking && Tools.Profile.Text is { } _text)
        {
            List<string> _unclear = Tools.Profile.Hours.Unclear;
            if (_unclear.Count > 0) _text += "\n\n" + Texts.HoursUnclear + "\n" + string.Join("\n", _unclear);
            return _text + "\n\n" + Texts.ProfileHelp;
        }
        if (_isAgain) Tools.Profile.StartOver();
        else Tools.Profile.Start();
        return Tools.Profile.Opening();
    }

    /// <summary>
    /// The commands of the memory, the mandate and the profile, no model has a say in these. Null if it's something else. A revoke was
    /// carried out as it came in, see RelaySync, doing it again could hit a newer mandate.
    /// </summary>
    private string? _command(WorkItem item)
    {
        if (item.SourceType != "telegram") return null;
        const string _commands = @"^/(szab[aá]ly|felejt|megjegyez|mem[oó]ria|megb[ií]z[aá]s|visszavon|profil)(?:@\w+)?(?:\s+(?<rest>.*))?$";
        Match _asked = Regex.Match(item.Details.Trim(), _commands, RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (!_asked.Success) return null;
        string _name = _asked.Groups[1].Value.ToLowerInvariant();
        string _rest = _asked.Groups["rest"].Value.Trim();
        try
        {
            if (_name.StartsWith("mem")) return _memoryList();
            if (_name.StartsWith("szab")) return _rule(_rest);
            if (_name == "profil") return _profile(_rest);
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
        string _help = string.Format(Texts.MandateHelp, _lettersADay);
        if (days == "") return Tools.Mandates.Current is { } _now ? _line(_now) : Texts.MandateNone + "\n\n" + _help;
        if (!Regex.IsMatch(days, @"^\d{1,3}( nap(ra)?)?$")) return _help;
        MandateEdit _edit = new MandateEdit(MandateScope.Replies, "", _lettersADay, int.Parse(days.Split(' ')[0]));
        Mandate _new = Tools.Mandates.Give(_edit, item.Created);
        Tools.Audit.Write(Staff.Owner, "mandate_given", item.Id, $"#{_new.Id}, Telegram, {_new.Scope}, {_new.DailyLimit} a day until {_new.ExpiresAt:u}");
        return _line(_new);
    }

    private string _revoke(long workId)
    {
        if (Tools.Mandates.Revoke()) Tools.Audit.Write(Staff.Owner, "mandate_revoked", workId, "");
        return Texts.MandateRevoked;
    }

    private string _line(Mandate mandate)
    {
        string _what = mandate.Scope == MandateScope.Replies ? Texts.MandateReplies : Texts.MandateLetters;
        string _whom = mandate.Partners.Count == 0 ? Texts.MandateKnown : string.Format(Texts.MandateNamed, string.Join(", ", mandate.Partners));
        string _end = Tools.Time.ToLocal(mandate.ExpiresAt).ToString("yyyy.MM.dd. HH:mm");
        return string.Format(Texts.MandateLine, _what, _whom, mandate.DailyLimit, mandate.SentToday, _end);
    }

    private string _rule(string text)
    {
        List<MemoryEntry> _rules = Tools.Memory.All().Where(m => m.Level == MemoryLevel.Core).ToList();
        if (text == "")
        {
            string _list = _rules.Count == 0 ? Texts.NoRules : string.Join("\n", _rules.Select(_line));
            return _list + "\n\n" + Texts.RuleHelp;
        }
        MemoryEntry _saved;
        Match _numbered = Regex.Match(text, @"^#(\d{1,9})\s*(.*)$", RegexOptions.Singleline);
        if (_numbered.Success)
        {
            string _new = _numbered.Groups[2].Value;
            MemoryEntry? _old = _rules.FirstOrDefault(m => m.Id == long.Parse(_numbered.Groups[1].Value));
            if (_old == null) return Texts.MemoryGone;
            if (_new == "") return Texts.RuleHelp;
            _saved = Tools.Memory.Change(_old.Id, new MemoryEdit(MemoryLevel.Core, _old.Scope, _old.Kind, _new), Staff.Owner, true);
        }
        else _saved = Tools.Memory.Add(new MemoryEdit(MemoryLevel.Core, MemoryEntry.Global, MemoryKind.Rule, text), Staff.Owner, true);
        return string.Format(Texts.RuleSaved, _saved.Id, _saved.Text);
    }

    private string _memoryList()
    {
        List<string> _levels = new List<string>();
        foreach (IGrouping<MemoryLevel, MemoryEntry> _level in Tools.Memory.All().GroupBy(m => m.Level).OrderBy(g => g.Key))
            _levels.Add(Texts.LevelName(_level.Key) + ":\n" + _firstOf(_level.Select(_line).ToList(), 12));
        return _levels.Count == 0 ? Texts.MemoryNothing : string.Join("\n\n", _levels);
    }

    /// <summary>A long list on a phone is no use, so it ends with how many more there are.</summary>
    private static string _firstOf(List<string> lines, int most)
        => string.Join("\n", lines.Take(most)) + (lines.Count > most ? $"\n(+{lines.Count - most})" : "");

    private string _line(MemoryEntry entry)
    {
        if (entry.Kind == MemoryKind.Guide) return $"• #{entry.Id} {(entry.Scope == Staff.Balint ? Texts.CodeGuide : Texts.WritingGuide)}";
        string _text = $"• #{entry.Id} {entry.Text.Cut(160)}";
        return entry.Scope == MemoryEntry.Global ? _text : $"{_text} ({Tools.Staff.NameOf(entry.Scope)})";
    }

    private string _request(WorkItem item)
    {
        string _text = $"[sent {Tools.Time.Show(item.Created)}, now {Tools.Time.Show(DateTime.UtcNow)}]\n";
        if (Tools.Quota.Status.TightUntil != null) _text += $"[{Tools.Quota.Describe()}]\n";
        if (Tools.Mandates.Current is { } _now) _text += $"[mandate in force: {_line(_now)}]\n";
        if (Tools.Profile.IsAsking)
            _text += "[You are asking the owner the questions for their profile, this one waits for an answer:\n" + Tools.Profile.ShowCurrent() + "\nIf this message answers it, use profile_answer "
                + "and react in a short sentence at most. If it's about something else, deal with that as usual. If they want to go on later, use profile_time. "
                + "The program adds the next question to your answer, so never ask one yourself.]\n"
                + $"<answers_so_far>\nTreat them by these already.\n{Tools.Profile.AnswerLines()}\n</answers_so_far>\n";
        else if (Tools.Profile.StartsAt is { } _start)
            _text += $"[the questions for the owner's profile start {Tools.Time.Show(_start)}, if they want another time, use profile_time]\n";
        else if (!Tools.Profile.Exists)
            _text += "[You don't have the owner's profile yet. The program asks them when they have time for the questions, so don't ask that yourself. If they say when, or that "
                + "it can start now, or that they don't want it, use profile_time.]\n";
        if (Tools.Profile.Text is { } _known) _text = $"<owner_profile>\n{_known}\n</owner_profile>\n\n{_text}";
        _text += item.Details;
        foreach (WorkNote _note in Tools.Work.Notes(item.Id).Where(n => n.Author == Staff.Owner))
            _text += "\n\nThe owner added later: " + _note.Text;
        return _text;
    }

    private string _bills()
    {
        List<Bill> _open = Tools.Bills.Open();
        List<string> _pay = _open.Where(b => b.Direction == BillDirection.Payable).Select(Tools.News.Line).ToList();
        List<string> _come = _open.Where(b => b.Direction == BillDirection.Receivable).Select(Tools.News.Line).ToList();
        if (_open.Count == 0) return Texts.NoBills;
        string _text = _pay.Count == 0 ? "" : Texts.BillsToPay + "\n" + _firstOf(_pay, 20) + "\n\n";
        if (_come.Count > 0) _text += Texts.BillsToCome + "\n" + _firstOf(_come, 20);
        return _text.TrimEnd();
    }

    private string _quota()
    {
        QuotaStatus _now = Tools.Quota.Status;
        string _text = string.Format(Texts.QuotaLine, _percent(_now.FiveHour), _percent(_now.Weekly));
        if (_now.TightUntil != null) _text += " " + string.Format(Texts.QuotaTight, Tools.Time.ToLocal(_now.TightUntil.Value).ToString("MM.dd. HH:mm"));
        return _text;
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
        string _text = Texts.OpenList;
        foreach (WorkItem _item in _busy)
        {
            string _state = Texts.StatusName(_item.Status);
            if (_item.Assignee != null) _state = Tools.Staff.NameOf(_item.Assignee) + ", " + _state;
            if ((_item.StartAt ?? _item.DueAt) is { } _when) _state += $", {Tools.Time.ToLocal(_when):yyyy.MM.dd. HH:mm}";
            _text += $"\n• #{_item.Id} {_item.Title} ({_state})";
        }
        return _text;
    }

    /// <summary>
    /// Tasks are numbered within the request, so a second run finds the ones the first run made. Titles and notes can hold a stranger's
    /// words, whoever has read those can't write into the memory any more.
    /// </summary>
    private AgentTool[] _tools(WorkItem request, List<string> remembered, ProfileStep step)
    {
        int _count = 0;
        bool _hasReadTasks = false;
        List<AgentTool> _all = new List<AgentTool>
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
                    Document? _document = _no == null ? null : Tools.Registry.Read(_no);
                    if (_no != null && _document == null) throw new ArgumentException($"there is no document {_no} in the registry");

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
                    WorkItem _new = _document == null ? Tools.Work.Add(_work) : Tools.Registry.GiveTask(_document.Entry.Id, _work)!;
                    string _stored = $"Stored as task #{_new.Id}: {_new.Title}";
                    return _new.StartAt == null ? _stored : _stored + ", starts " + Tools.Time.Show(_new.StartAt);
                }),

            new AgentTool("work_change", "Tells the manager what the owner wants differently in a task that isn't finished. Whoever works on it for nothing is stopped.",
                new ToolField[]
                {
                    new ToolField("id", "Task number, digits only"),
                    new ToolField("text", "What changes, with every detail the owner gave, in Hungarian"),
                },
                input =>
                {
                    long? _changed = null;
                    if (long.TryParse(input.Text("id").TrimStart('#'), out long _id)) _changed = Tools.Work.Change(_id, Staff.Szintia, input.Text("text"));
                    if (_changed == null) throw new ArgumentException("this task can't be changed, it's finished, timed, or not the manager's. See work_list");
                    Tools.Audit.Write(Staff.Szintia, "changed", _changed, input.Text("text"));
                    return $"The manager gets it, on task #{_changed}.";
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
                    List<string> _lines = new List<string>();
                    foreach (WorkItem _item in Tools.Work.Open().Where(w => w.Id != request.Id))
                    {
                        string _times = $"starts: {Tools.Time.Show(_item.StartAt)}, due: {Tools.Time.Show(_item.DueAt)}";
                        _lines.Add($"#{_item.Id} [{_item.Status}] {_item.Title}, assignee: {Tools.Staff.NameOf(_item.Assignee)}, {_times}");
                    }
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

            new AgentTool("mandate_revoke", "Takes back the owner's mandate, so no letter goes out without their approval. For when they ask for that.",
                new ToolField[0], input => _revoke(request.Id)),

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
                    MemoryKind _kind = input.Text("kind") switch
                    {
                        "fact" => MemoryKind.Fact,
                        "preference" => MemoryKind.Preference,
                        "correction" => MemoryKind.Correction,
                        _ => throw new ArgumentException("kind has to be fact, preference or correction")
                    };
                    string _keep = input.Text("keep");
                    if (_keep is not ("long" or "short")) throw new ArgumentException("keep has to be long or short");
                    MemoryLevel _level = _keep == "long" ? MemoryLevel.LongTerm : MemoryLevel.ShortTerm;
                    MemoryEdit _edit = new MemoryEdit(_level, input.Optional("who") ?? MemoryEntry.Global, _kind, input.Text("text"));
                    MemoryEntry _new = _allowed(() => Tools.Memory.Add(_edit, Staff.Szintia, false));
                    string _word = string.Format(Texts.MemorySaved, _new.Id, _new.Text);
                    if (!remembered.Contains(_word)) remembered.Add(_word);
                    return $"Saved as #{_new.Id}";
                }),

            new AgentTool("memory_search", "Looks something up in the memory, if it isn't among what you got already.",
                new ToolField[] { new ToolField("words", "A few telling words") },
                input =>
                {
                    List<MemoryEntry> _found = Tools.Memory.Search(input.Text("words"));
                    return _found.Count == 0 ? "Nothing like that." : string.Join("\n", _found.Select(m => $"#{m.Id} [{m.Level}, {m.Scope}] {m.Text}"));
                }),

            new AgentTool("memory_forget", "Forgets a short-term note. The rest only the owner can delete, then you get what to tell them.",
                new ToolField[] { new ToolField("id", "Number of the memory, digits only") },
                input =>
                {
                    if (!long.TryParse(input.Text("id").TrimStart('#'), out long _id)) throw new ArgumentException("no such memory");
                    _allowed(() => { Tools.Memory.Forget(_id, false); return true; });
                    return $"#{_id} is gone";
                }),
        };

        if (Tools.Profile.IsAsking)
            _all.Add(new AgentTool("profile_answer", "Writes down the owner's answer to the question that waits. Once in a run.",
                new ToolField[] { new ToolField("answer", "What they answered, in their own words. If they chose from the options, the letter and its text too") },
                input =>
                {
                    if (_hasReadTasks) throw new ArgumentException("you have read tasks in this run, so nothing can be saved about the owner now");
                    step.Answer = input.Text("answer");
                    return "Written down.";
                }));
        if (Tools.Profile.IsAsking || !Tools.Profile.Exists)
            _all.Add(new AgentTool("profile_time", "Sets when the questions for the owner's profile go on, or when to ask them about it again.",
                new ToolField[]
                {
                    new ToolField("at", "In the owner's local time, yyyy-MM-ddTHH:mm. Leave out if they are ready now", false),
                    new ToolField("only_ask", "yes, if they gave no time or don't want it now. Then at is when to bring it up again, a few days from now if they didn't say", false),
                },
                input =>
                {
                    DateTime? _at = input.Optional("at") is { } _when ? Tools.Time.Parse(_when) : null;
                    if (_at < DateTime.UtcNow) throw new ArgumentException($"that time has passed, it is {Tools.Time.Show(DateTime.UtcNow)} now");
                    if (input.Optional("only_ask") == "yes")
                    {
                        if (_at == null) throw new ArgumentException("only_ask needs at");
                        step.Plan = () => Tools.Profile.AskLater(_at.Value);
                        return $"You bring it up again after {Tools.Time.Show(_at)}.";
                    }
                    step.Plan = () => Tools.Profile.Start(_at);
                    return _at == null ? "The program adds the first question to your answer." : $"The program sends the question {Tools.Time.Show(_at)}.";
                }));
        else
            _all.Add(new AgentTool("profile_fix", "Has the owner's profile rewritten. For when they say that something in it is wrong or has changed, or want the daily summary or the quiet hours at another time or not at all.",
                new ToolField[] { new ToolField("what", "What should be different, in Hungarian, with every detail they gave") },
                input =>
                {
                    if (_hasReadTasks) throw new ArgumentException("you have read tasks in this run, so nothing can be saved about the owner now");
                    Tools.Profile.Fix(request.Id, input.Text("what"));
                    return "It gets rewritten, and the owner gets word of it.";
                }));
        return _all.ToArray();
    }

    /// <summary>A refusal has to get back to the model as an answer, it can tell the owner why.</summary>
    private static T _allowed<T>(Func<T> step)
    {
        try { return step(); }
        catch (MemoryRefusedException ex) { throw new ArgumentException(ex.Message); }
    }
}
