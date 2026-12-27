using Microsoft.Data.Sqlite;
using OwnCompany.Core;

namespace OwnCompany.Worker.Storage;

/// <summary>A task that doesn't exist yet.</summary>
public record NewWork(string Title, string Details, string SourceType, string SourceRef)
{
    public long? ParentId { get; init; }
    public string? Assignee { get; init; }
    public WorkStatus Status { get; init; } = WorkStatus.New;
    public DateTime? DueAt { get; init; }
    public DateTime? StartAt { get; init; }
    public string? Schedule { get; init; }
    public bool IsUrgent { get; init; }
    public bool IsCareful { get; init; }
    public string? RegistryNo { get; init; }
    public string? Project { get; init; }

    /// <summary>Registry numbers of what's attached to it.</summary>
    public List<string> Enclosures { get; init; } = new List<string>();
    public DateTime Created { get; init; } = DateTime.UtcNow;
}

/// <summary>
/// The task list and every step a task can take. The rules (one task per source, three levels deep, no
/// result for a cancelled task) are checked here, so no agent can talk its way around them.
/// </summary>
public class WorkStore
{
    private const int _maxDepth = 3;
    private const int _approvalHours = 72;
    private const string _columns = "Id, ParentId, Title, Details, SourceType, SourceRef, Assignee, Status, OfficeKind, Created, DueAt, Schedule, "
        + "RegistryNo, Attempts, StartAt, Urgent, Postponed, Careful, Project";
    private const string _open = "Status NOT IN ('Closed', 'Rejected')";
    private const string _queued = "CASE WHEN Assignee IN ('adam', 'szintia') THEN 'New' ELSE 'Assigned' END";

    /// <summary>Changed means there's news for Ádám while colleagues are still at it, so every minute of waiting is wasted work.</summary>
    private const string _canWait = "Urgent=0 AND Changed=0 AND Assignee<>'szintia' AND (DueAt IS NULL OR DueAt >= $dueBy)";
    private readonly CompanyDb _db;

    public WorkStore(CompanyDb db) { _db = db; }

    /// <summary>Adds the task, or gives back the one already made from the same source.</summary>
    public WorkItem Add(NewWork work) => _db.InTransaction(s => _add(s, work));

    public WorkItem? Get(long id) => _db.InTransaction(s => _get(s, id));

    /// <summary>Whatever isn't closed or thrown away yet.</summary>
    public List<WorkItem> Open() => _db.Query($"SELECT {_columns} FROM WorkItems WHERE {_open} ORDER BY Id", _read);

    public List<WorkItem> Finished(int count)
        => _db.Query($"SELECT {_columns} FROM WorkItems WHERE NOT ({_open}) ORDER BY Id DESC LIMIT $count", _read, ("$count", count));

    public long FinishedBy(string agent) => _db.Count("SELECT COUNT(*) FROM WorkItems WHERE Status='Closed' AND Assignee=$agent", ("$agent", agent));

    public List<WorkItem> Subtasks(long id) => _db.InTransaction(s => SubtasksIn(s, id));

    public List<WorkNote> Notes(long id) => _db.InTransaction(s => NotesIn(s, id));

    /// <summary>Takes this agent's next task, changed and urgent ones first. With tightUntil set, only what can't wait until then.</summary>
    public WorkItem? TakeNext(string agent, DateTime? tightUntil = null)
        => _db.Query($"""
            UPDATE WorkItems SET Status='InProgress', Attempts=Attempts+1
            WHERE Id=(SELECT Id FROM WorkItems WHERE Status IN ('New', 'Assigned') AND Assignee=$agent
                AND ($dueBy IS NULL OR NOT ({_canWait})) ORDER BY Changed DESC, Urgent DESC, Id LIMIT 1)
            RETURNING {_columns}
            """, _read, ("$agent", agent), ("$dueBy", _dueBy(tightUntil))).FirstOrDefault();

    /// <summary>Moves the waiting tasks that aren't urgent to the given time, when the Claude plan refills.</summary>
    public List<WorkItem> Postpone(DateTime until)
        => _db.Query($"""
            UPDATE WorkItems SET Status='Scheduled', StartAt=$until, Postponed=1
            WHERE Status IN ('New', 'Assigned') AND {_canWait} RETURNING {_columns}
            """, _read, ("$until", until), ("$dueBy", _dueBy(until)));

    /// <summary>Postponed tasks that may go on: all of them once there's room again, before that only the ones that became urgent.</summary>
    public List<WorkItem> BringBack(DateTime? tightUntil)
        => _db.Query($"""
            UPDATE WorkItems SET Status={_queued}, StartAt=NULL, Postponed=0
            WHERE Status='Scheduled' AND Postponed=1 AND ($dueBy IS NULL OR NOT ({_canWait})) RETURNING {_columns}
            """, _read, ("$dueBy", _dueBy(tightUntil)));

    /// <summary>Something due right after the refill can't wait for it, the work takes time too.</summary>
    private static DateTime? _dueBy(DateTime? tightUntil) => tightUntil?.AddHours(2);

    /// <summary>Puts a task back in the queue. With countAttempt=false it's as if we never touched it.</summary>
    public void PutBack(long id, bool countAttempt)
        => _db.Exec($"UPDATE WorkItems SET Status={_queued}, Attempts=Attempts-$back WHERE Id=$id AND Status='InProgress'",
            ("$back", countAttempt ? 0 : 1), ("$id", id));

    /// <summary>
    /// After a crash nobody is working on these any more. Ádám's tasks that wait for a colleague stay as they are, unless there was a
    /// change he didn't get to the end of.
    /// </summary>
    public int RecoverInterrupted(string agent)
        => _db.Exec($"""
            UPDATE WorkItems SET Status={_queued} WHERE Status='InProgress' AND Assignee=$agent
            AND (Assignee<>'adam' OR Changed=1 OR NOT EXISTS (SELECT 1 FROM WorkItems c WHERE c.ParentId=WorkItems.Id AND c.{_open}))
            """, ("$agent", agent));

    /// <summary>Closes the request, logs the talk and queues the reply.</summary>
    public bool CloseWithReply(WorkItem item, string reply)
        => _db.InTransaction(s =>
        {
            if (!_leave(s, item.Id, WorkStatus.InProgress, WorkStatus.Closed)) return false;
            s.Exec("INSERT INTO ChatLog(FromOwner, Text, At) VALUES(1, $request, $now), (0, $reply, $now)",
                ("$request", item.Details), ("$reply", reply), ("$now", DateTime.UtcNow));
            _tell(s, $"reply:{item.Id}", reply);
            return true;
        });

    /// <summary>Hands parts of the task to colleagues. The task itself waits until all of them are finished.</summary>
    public bool Assign(WorkItem item, List<NewWork> subtasks)
        => _db.InTransaction(s =>
        {
            if (_get(s, item.Id)?.Status != WorkStatus.InProgress) return false;
            long _count = s.Count("SELECT COUNT(*) FROM WorkItems WHERE ParentId=$id", ("$id", item.Id));
            foreach (NewWork _part in subtasks)
            {
                _add(s, _part with
                {
                    SourceType = "agent",
                    SourceRef = $"{item.Id}:{_count}",
                    ParentId = item.Id,
                    Status = WorkStatus.Assigned,
                    IsUrgent = item.IsUrgent,
                    RegistryNo = _part.RegistryNo ?? item.RegistryNo,
                });
                _count++;
            }
            _settle(s, item.Id);
            return true;
        });

    /// <summary>Ádám has nothing to add, whoever is working on it goes on.</summary>
    public void LetGoOn(long id) => _db.InTransaction(s => _settle(s, id));

    /// <summary>
    /// The change is dealt with, so the task waits for the colleagues again. If the last of them finished in the meantime, nobody else
    /// would wake it.
    /// </summary>
    private static bool _settle(DbSession s, long id)
    {
        s.Exec("UPDATE WorkItems SET Changed=0 WHERE Id=$id AND Status='InProgress'", ("$id", id));
        _wakeParent(s, id);
        return true;
    }

    /// <summary>Ádám takes a part back from a colleague. If they're at it, their desk notices and ends the run.</summary>
    public bool StopSubtask(WorkItem item, long subtaskId, string reason)
        => _db.InTransaction(s =>
        {
            int _count = s.Exec($"UPDATE WorkItems SET Status='Rejected', OfficeKind=NULL WHERE Id=$id AND ParentId=$parent AND {_open}",
                ("$id", subtaskId), ("$parent", item.Id));
            if (_count > 0) _note(s, subtaskId, Staff.Adam, reason);
            return _count > 0;
        });

    /// <summary>
    /// The task is somebody else's to do by now, or nobody's: thrown away, or it got back in the queue because of a change. Whoever is
    /// still working on it can stop.
    /// </summary>
    public bool IsTakenAway(long id) => Get(id)?.Status is null or WorkStatus.New or WorkStatus.Assigned or WorkStatus.Rejected;

    /// <summary>
    /// The owner wants it differently. Goes to Ádám's task even if it was said about a colleague's part, and he looks at it before anything
    /// else. Null if there's nothing left to change.
    /// </summary>
    public long? Change(long id, string author, string text)
        => _db.InTransaction<long?>(s =>
        {
            WorkItem? _item = _get(s, id);
            if (_item != null && _item.Assignee != Staff.Adam && _item.ParentId != null) _item = _get(s, _item.ParentId.Value);
            if (_item is not { Assignee: Staff.Adam }) return null;
            if (_item.Status == WorkStatus.InOffice) return AnswerIn(s, _item.Id, text, author) ? _item.Id : null;
            bool _isWaiting = _item.Status == WorkStatus.New || _item.Status == WorkStatus.Scheduled && _item.IsPostponed;
            if (!_isWaiting && _item.Status != WorkStatus.InProgress) return null;
            s.Exec("UPDATE WorkItems SET Status='New', Attempts=0 WHERE Id=$id AND Status='InProgress'", ("$id", _item.Id));
            _markChanged(s, _item.Id);
            _note(s, _item.Id, author, text);
            return _item.Id;
        });

    private static void _markChanged(DbSession s, long id)
        => s.Exec($"UPDATE WorkItems SET Changed=EXISTS(SELECT 1 FROM WorkItems c WHERE c.ParentId=$id AND c.{_open}) WHERE Id=$id", ("$id", id));

    /// <summary>A colleague is done. If that was the last open part, the task goes back to Ádám.</summary>
    public bool FinishSubtask(WorkItem item, string result)
        => _db.InTransaction(s =>
        {
            if (!_leave(s, item.Id, WorkStatus.InProgress, WorkStatus.Closed)) return false;
            _note(s, item.Id, item.Assignee!, result);
            _wakeParent(s, item.ParentId);
            return true;
        });

    /// <summary>
    /// A colleague gave up. The question goes to the owner right away, on the main task. If Ádám has a change on his desk, he sees it there.
    /// </summary>
    public bool FailSubtask(WorkItem item, string reason, string question)
        => _db.InTransaction(s =>
        {
            if (!_leave(s, item.Id, WorkStatus.InProgress, WorkStatus.Rejected)) return false;
            _note(s, item.Id, item.Assignee!, reason);
            bool _isChanged = s.Count("SELECT COUNT(*) FROM WorkItems WHERE Id=$id AND Changed=1", ("$id", item.ParentId)) > 0;
            if (item.ParentId != null && !_isChanged) _toOffice(s, item.ParentId.Value, OfficeItemKind.Question, Staff.Adam, question);
            return true;
        });

    /// <summary>Puts the task on the owner's desk, and Szintia sends word about it.</summary>
    public bool ToOffice(long id, OfficeItemKind kind, string author, string text)
        => _db.InTransaction(s => _toOffice(s, id, kind, author, text));

    internal static bool ToOfficeIn(DbSession s, long id, OfficeItemKind kind, string author, string text, bool isQuiet = false)
        => _toOffice(s, id, kind, author, text, isQuiet);

    /// <summary>The letter went out. If the one it answers is still waiting on the desk as another task, that's done too.</summary>
    internal static void CloseSent(DbSession s, long id, string? answered)
    {
        if (_leave(s, id, WorkStatus.InOffice, WorkStatus.Closed)) _dropReminder(s, id);
        List<long> _others = s.Query("SELECT w.Id FROM WorkItems w JOIN Registry r ON r.WorkItemId=w.Id WHERE r.No=$no AND w.Status='InOffice'",
            r => r.GetInt64(0), ("$no", answered));
        foreach (long _other in _others)
        {
            if (_leave(s, _other, WorkStatus.InOffice, WorkStatus.Closed)) _dropReminder(s, _other);
        }
    }

    /// <summary>An approval that's been waiting for three days gets a word on Telegram.</summary>
    internal static void RemindOfApproval(DbSession s, long id)
    {
        _dropAsking(s, id);
        DateTime _when = DateTime.UtcNow.AddHours(_approvalHours);
        string _text = string.Format(Texts.ApprovalWaits, _get(s, id)!.Title, id);
        _add(s, new NewWork(_text, "", "reminder", $"ask:{id}:{_when:yyyyMMddHHmmssfff}") { Status = WorkStatus.Scheduled, DueAt = _when });
    }

    /// <summary>Goes through Registry.Accept, an accepted result is a document too. Parts still being worked on are of no use any more.</summary>
    internal static bool Accept(DbSession s, long id)
    {
        if (!_leave(s, id, WorkStatus.InOffice, WorkStatus.Closed)) return false;
        s.Exec($"""
            UPDATE WorkItems SET Status='Rejected' WHERE ParentId=(SELECT Id FROM WorkItems WHERE Id=$id AND Assignee='adam') AND {_open}
            """, ("$id", id));
        _dropReminder(s, id);
        return true;
    }

    /// <summary>Same, for what isn't a document.</summary>
    public bool Close(long id) => _db.InTransaction(s => Accept(s, id));

    /// <summary>The owner's answer. Whoever put the task in the office gets it back with a clean slate.</summary>
    public bool Answer(long id, string text) => _db.InTransaction(s => AnswerIn(s, id, text));

    /// <summary>What to do with a changed copy is for the program to carry out, there's nobody to answer.</summary>
    internal static bool AnswerIn(DbSession s, long id, string text, string author = Staff.Owner)
    {
        int _count = s.Exec("UPDATE WorkItems SET Status='New', OfficeKind=NULL, Attempts=0 WHERE Id=$id AND Status='InOffice' AND SourceType<>'copy'", ("$id", id));
        if (_count == 0) return false;
        _dropAsking(s, id);
        _markChanged(s, id);
        _note(s, id, author, text);
        return true;
    }

    /// <summary>Throws the task away with everything under it. A result that arrives later is ignored.</summary>
    public bool Cancel(long id)
        => _db.InTransaction(s =>
        {
            WorkItem? _item = _get(s, id);
            int _count = s.Exec($"""
                WITH RECURSIVE Tree(Id) AS (SELECT $id UNION SELECT w.Id FROM WorkItems w JOIN Tree t ON w.ParentId=t.Id)
                UPDATE WorkItems SET Status='Rejected', OfficeKind=NULL WHERE Id IN (SELECT Id FROM Tree) AND {_open}
                """, ("$id", id));
            _dropReminder(s, id);
            _wakeParent(s, _item?.ParentId);
            return _count > 0;
        });

    /// <summary>Not while somebody is working on it, they wouldn't see the change. Urgency counts for the whole job, parts included.</summary>
    public bool Edit(long id, WorkEdit edit) => _db.InTransaction(s => EditIn(s, id, edit));

    internal static bool EditIn(DbSession s, long id, WorkEdit edit)
    {
        int _count = s.Exec("""
            UPDATE WorkItems SET Title=$title, Details=$details, DueAt=$due,
                StartAt=CASE WHEN Status='Scheduled' THEN COALESCE($start, StartAt) ELSE StartAt END
            WHERE Id=$id AND Status IN ('New', 'Assigned', 'Scheduled', 'InOffice')
            """, ("$title", edit.Title), ("$details", edit.Details), ("$due", edit.DueAt), ("$start", edit.StartAt), ("$id", id));
        if (_count == 0) return false;
        s.Exec($"""
            WITH RECURSIVE Up(Id, ParentId) AS (
                SELECT Id, ParentId FROM WorkItems WHERE Id=$id
                UNION ALL SELECT w.Id, w.ParentId FROM WorkItems w JOIN Up u ON w.Id=u.ParentId),
            Down(Id) AS (SELECT $id UNION SELECT w.Id FROM WorkItems w JOIN Down d ON w.ParentId=d.Id)
            UPDATE WorkItems SET Urgent=$urgent WHERE {_open} AND (Id IN (SELECT Id FROM Up) OR Id IN (SELECT Id FROM Down))
            """, ("$id", id), ("$urgent", edit.IsUrgent));
        if (_get(s, id) is { SourceType: "gmail" or "file", RegistryNo: not null } _document)
        {
            s.Exec("UPDATE Registry SET DueAt=$due WHERE WorkItemId=$id", ("$due", edit.DueAt), ("$id", id));
            _remind(s, _document);
        }
        return true;
    }

    /// <summary>Reminders due before the given time. Overdue ones are in there too.</summary>
    public List<WorkItem> Reminders(DateTime before)
        => _db.Query($"SELECT {_columns} FROM WorkItems WHERE SourceType='reminder' AND Status='Scheduled' AND DueAt < $before ORDER BY DueAt",
            _read, ("$before", before));

    public void CloseReminder(long id)
        => _db.InTransaction(s => _leave(s, id, WorkStatus.Scheduled, WorkStatus.Closed));

    public List<WorkItem> DueToStart(DateTime now)
        => _db.Query($"SELECT {_columns} FROM WorkItems WHERE Status='Scheduled' AND StartAt <= $now ORDER BY StartAt", _read, ("$now", now));

    /// <summary>Starts a timed task. A repeating one stays in the list for next time and sends a copy to work.</summary>
    public void Start(WorkItem item, DateTime? next)
        => _db.InTransaction(s =>
        {
            if (next == null)
                return s.Exec($"UPDATE WorkItems SET Status={_queued}, Postponed=0 WHERE Id=$id AND Status='Scheduled'", ("$id", item.Id)) > 0;
            int _count = s.Exec("UPDATE WorkItems SET StartAt=$next WHERE Id=$id AND Status='Scheduled' AND StartAt=$old",
                ("$next", next), ("$id", item.Id), ("$old", item.StartAt));
            if (_count == 0) return false;
            _add(s, new NewWork(item.Title, item.Details, "schedule", $"{item.Id}:{item.StartAt:O}")
            {
                Assignee = item.Assignee,
                IsUrgent = item.IsUrgent,
                IsCareful = item.IsCareful,
            });
            return true;
        });

    /// <summary>
    /// Puts a document on the owner's desk in Ádám's name. It takes no thinking, so it costs no tokens. One that was
    /// already dealt with comes back.
    /// </summary>
    internal static WorkItem OpenDocument(DbSession s, RegistryEntry document, string sourceRef)
    {
        bool _isMail = document.Type == DocumentType.Mail;
        string _title = (_isMail ? "Levél: " : "Dokumentum: ") + document.Subject;
        string _from = document.Partner + (_isMail ? $" <{document.Address}>" : "");
        WorkItem _item = _add(s, new NewWork(_title, $"{_from}\nIktatószám: {document.No}", _isMail ? "gmail" : "file", sourceRef)
        {
            Assignee = Staff.Adam,
            Status = WorkStatus.InOffice,
            RegistryNo = document.No,
        });
        s.Exec("UPDATE WorkItems SET Status='InOffice', OfficeKind='Question', DueAt=$due WHERE Id=$id", ("$due", document.DueAt), ("$id", _item.Id));
        bool _isBlank = s.Count("SELECT COUNT(*) FROM Notes WHERE WorkItemId=$id", ("$id", _item.Id)) == 0;
        if (_isBlank && document.Summary != "") _note(s, _item.Id, Staff.Brigi, document.Summary);
        _item = _get(s, _item.Id)!;
        _remind(s, _item);
        return _item;
    }

    /// <summary>Straight to the owner's desk, with word about it.</summary>
    internal static WorkItem AskOwner(DbSession s, NewWork work, string text)
    {
        WorkItem _item = _add(s, work with { Status = WorkStatus.InProgress });
        _toOffice(s, _item.Id, OfficeItemKind.Question, work.Assignee!, text);
        return _item;
    }

    /// <summary>Something that's done already, for the owner to look at. The caller sends word about it.</summary>
    internal static WorkItem Show(DbSession s, NewWork work, string author, string text)
    {
        WorkItem _item = _add(s, work with { Status = WorkStatus.InProgress });
        _toOffice(s, _item.Id, OfficeItemKind.Notice, author, text, true);
        return _item;
    }

    /// <summary>The owner is done with this document, so whatever is still open about it ends here.</summary>
    internal static void EndAll(DbSession s, string registryNo)
    {
        List<WorkItem> _all = s.Query($"SELECT {_columns} FROM WorkItems WHERE RegistryNo=$no AND {_open}", _read, ("$no", registryNo));
        foreach (WorkItem _item in _all)
        {
            _leave(s, _item.Id, _item.Status, _item.Status == WorkStatus.InOffice ? WorkStatus.Closed : WorkStatus.Rejected);
            _dropReminder(s, _item.Id);
        }
        foreach (WorkItem _item in _all) _wakeParent(s, _item.ParentId);
    }

    /// <summary>The owner says it needs nothing after all.</summary>
    internal static void DropLetter(DbSession s, long id)
    {
        if (_leave(s, id, WorkStatus.InOffice, WorkStatus.Rejected)) _dropReminder(s, id);
    }

    internal static WorkItem AddIn(DbSession s, NewWork work) => _add(s, work);

    internal static WorkItem? GetIn(DbSession s, long id) => _get(s, id);

    internal static List<WorkNote> NotesIn(DbSession s, long id)
        => s.Query("SELECT Id, WorkItemId, Author, Text, At FROM Notes WHERE WorkItemId=$id ORDER BY Id",
            r => new WorkNote(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), Core.Db.ReadUtc(r, 4)), ("$id", id));

    internal static List<WorkItem> SubtasksIn(DbSession s, long id)
        => s.Query($"SELECT {_columns} FROM WorkItems WHERE ParentId=$id ORDER BY Id", _read, ("$id", id));

    internal static bool IsBeingDone(DbSession s, long id) => _get(s, id)?.Status == WorkStatus.InProgress;

    internal static void Finish(DbSession s, long id) => _leave(s, id, WorkStatus.InProgress, WorkStatus.Closed);

    internal static void Tell(DbSession s, string key, string text) => _tell(s, key, text);

    /// <summary>A day before it's due, or two hours if there's less left. The VPS sends it even with this machine off.</summary>
    private static void _remind(DbSession s, WorkItem item)
    {
        _dropDue(s, item.Id);
        if (item.DueAt == null) return;
        DateTime _when = item.DueAt.Value.AddHours(item.DueAt > DateTime.UtcNow.AddHours(24) ? -24 : -2);
        if (_when < DateTime.UtcNow) return;
        SetReminder(s, $"due:{item.Id}:{_when:yyyyMMddHHmm}", string.Format(Texts.DueSoon, item.Title, item.Id), _when);
    }

    /// <summary>One that was dropped before comes back, with what it should say now.</summary>
    internal static void SetReminder(DbSession s, string sourceRef, string text, DateTime when)
    {
        WorkItem _reminder = _add(s, new NewWork(text, "", "reminder", sourceRef) { Status = WorkStatus.Scheduled, DueAt = when });
        s.Exec("UPDATE WorkItems SET Status='Scheduled', Title=$text WHERE Id=$id AND Status='Rejected'", ("$id", _reminder.Id), ("$text", text));
    }

    internal static void DropReminders(DbSession s, string sourceRef) => _dropByRef(s, sourceRef);

    /// <summary>
    /// An invoice goes to Zsuzsa. If she had it before, she looks at it again, what's in her books already won't get in twice.
    /// </summary>
    internal static void HandInvoice(DbSession s, RegistryEntry document)
    {
        WorkItem _item = _add(s, new NewWork(string.Format(Texts.RecordInvoice, document.Subject), "", "invoice", document.No)
        {
            Assignee = Staff.Zsuzsa,
            Status = WorkStatus.Assigned,
            RegistryNo = document.No,
        });
        s.Exec("UPDATE WorkItems SET Status='Assigned', Attempts=0 WHERE Id=$id AND Status IN ('Closed', 'Rejected')", ("$id", _item.Id));
    }

    /// <summary>It isn't an invoice after all.</summary>
    internal static void TakeBackInvoice(DbSession s, string registryNo)
        => s.Exec($"UPDATE WorkItems SET Status='Rejected', OfficeKind=NULL WHERE SourceType='invoice' AND SourceRef=$no AND {_open}",
            ("$no", registryNo));

    private static void _dropReminder(DbSession s, long id)
    {
        _dropDue(s, id);
        _dropAsking(s, id);
    }

    private static void _dropDue(DbSession s, long id) => _dropByRef(s, $"due:{id}:%");
    private static void _dropAsking(DbSession s, long id) => _dropByRef(s, $"ask:{id}:%");

    private static void _dropByRef(DbSession s, string sourceRef)
        => s.Exec("UPDATE WorkItems SET Status='Rejected' WHERE SourceType='reminder' AND SourceRef LIKE $ref AND Status='Scheduled'", ("$ref", sourceRef));

    private static WorkItem _add(DbSession s, NewWork work)
    {
        if (work.ParentId != null && _depth(s, work.ParentId.Value) >= _maxDepth)
            throw new ArgumentException($"tasks can't be split more than {_maxDepth} levels deep");

        s.Exec("""
            INSERT OR IGNORE INTO WorkItems(ParentId, Title, Details, SourceType, SourceRef, Assignee, Status, Created, DueAt, StartAt, Schedule, Urgent, Careful, RegistryNo, Project)
            VALUES($parent, $title, $details, $type, $ref, $assignee, $status, $created, $due, $start, $schedule, $urgent, $careful, $registry, $project)
            """,
            ("$parent", work.ParentId), ("$title", work.Title), ("$details", work.Details), ("$type", work.SourceType),
            ("$ref", work.SourceRef), ("$assignee", work.Assignee), ("$status", work.Status), ("$created", work.Created),
            ("$due", work.DueAt), ("$start", work.StartAt), ("$schedule", work.Schedule), ("$urgent", work.IsUrgent),
            ("$careful", work.IsCareful), ("$registry", work.RegistryNo), ("$project", work.Project));

        WorkItem _item = s.Query($"SELECT {_columns} FROM WorkItems WHERE SourceType=$type AND SourceRef=$ref", _read,
            ("$type", work.SourceType), ("$ref", work.SourceRef)).Single();
        foreach (string _no in work.Enclosures)
            s.Exec("INSERT OR IGNORE INTO Enclosures(WorkItemId, RegistryId) SELECT $id, Id FROM Registry WHERE No=$no", ("$id", _item.Id), ("$no", _no));
        return _item;
    }

    private static WorkItem? _get(DbSession s, long id)
        => s.Query($"SELECT {_columns} FROM WorkItems WHERE Id=$id", _read, ("$id", id)).FirstOrDefault();

    private static long _depth(DbSession s, long id)
        => s.Count("""
            WITH RECURSIVE Up(Id, ParentId) AS (
                SELECT Id, ParentId FROM WorkItems WHERE Id=$id
                UNION ALL SELECT w.Id, w.ParentId FROM WorkItems w JOIN Up u ON w.Id=u.ParentId)
            SELECT COUNT(*) FROM Up
            """, ("$id", id));

    private static bool _leave(DbSession s, long id, WorkStatus from, WorkStatus to)
        => s.Exec("UPDATE WorkItems SET Status=$to, OfficeKind=NULL, Changed=0 WHERE Id=$id AND Status=$from",
            ("$to", to), ("$id", id), ("$from", from)) > 0;

    private static void _wakeParent(DbSession s, long? parentId)
        => s.Exec($"""
            UPDATE WorkItems SET Status='New', Attempts=0 WHERE Id=$id AND Assignee='adam' AND Status='InProgress' AND Changed=0
            AND NOT EXISTS (SELECT 1 FROM WorkItems c WHERE c.ParentId=$id AND c.{_open})
            """, ("$id", parentId));

    private static bool _toOffice(DbSession s, long id, OfficeItemKind kind, string author, string text, bool isQuiet = false)
    {
        if (!_leave(s, id, WorkStatus.InProgress, WorkStatus.InOffice)) return false;
        s.Exec("UPDATE WorkItems SET OfficeKind=$kind WHERE Id=$id", ("$kind", kind), ("$id", id));
        long _noteId = _note(s, id, author, text);
        if (!isQuiet) _tell(s, $"office:{_noteId}", string.Format(Texts.InOffice, Texts.KindName(kind), id, _get(s, id)!.Title));
        return true;
    }

    private static long _note(DbSession s, long id, string author, string text)
        => s.Query("INSERT INTO Notes(WorkItemId, Author, Text, At) VALUES($id, $author, $text, $now) RETURNING Id", r => r.GetInt64(0),
            ("$id", id), ("$author", author), ("$text", text), ("$now", DateTime.UtcNow)).Single();

    private static void _tell(DbSession s, string key, string text)
        => s.Exec("INSERT OR IGNORE INTO Outbox(Key, Text, CreatedAt) VALUES($key, $text, $now)",
            ("$key", key), ("$text", text), ("$now", DateTime.UtcNow));

    private static WorkItem _read(SqliteDataReader r) => new WorkItem(
        r.GetInt64(0),
        r.IsDBNull(1) ? null : r.GetInt64(1),
        r.GetString(2),
        r.GetString(3),
        r.GetString(4),
        r.GetString(5),
        r.IsDBNull(6) ? null : r.GetString(6),
        Enum.Parse<WorkStatus>(r.GetString(7)),
        r.IsDBNull(8) ? null : Enum.Parse<OfficeItemKind>(r.GetString(8)),
        Core.Db.ReadUtc(r, 9),
        r.IsDBNull(10) ? null : Core.Db.ReadUtc(r, 10),
        r.IsDBNull(11) ? null : r.GetString(11),
        r.IsDBNull(12) ? null : r.GetString(12),
        r.GetInt32(13),
        r.IsDBNull(14) ? null : Core.Db.ReadUtc(r, 14),
        r.GetBoolean(15),
        r.GetBoolean(16),
        r.GetBoolean(17),
        r.IsDBNull(18) ? null : r.GetString(18));
}
