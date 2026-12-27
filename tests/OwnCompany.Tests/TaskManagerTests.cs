using OwnCompany.Core;
using OwnCompany.Worker;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Tests;

/// <summary>Ádám, the colleagues and the owner's office.</summary>
public class TaskManagerTests
{
    private static readonly object _assignDraft = new { assignee = "veronika", title = "Meghívó", details = "Írj meghívót a pénteki koncertre" };

    [Fact]
    public async Task Request_travels_from_Telegram_to_the_office_and_back()
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = _office.Client)
        {
            _office.Claude.Script.Enqueue(FakeClaude.Calls("work_create", new { title = "Koncertmeghívó", details = "Pénteki koncert" }));
            _office.Claude.Script.Enqueue(FakeClaude.Says("Továbbadtam Ádámnak."));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Calls("work_assign", _assignDraft));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
            _office.Claude.VeronikaScript.Enqueue(FakeClaude.Says("Gyertek pénteken!"));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", new { kind = "result", text = "Gyertek pénteken!" }));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));

            await _office.StartRelay();
            await _office.StartWorker();
            _office.Telegram.Write(Office.Owner, "Kellene egy meghívó a pénteki koncertre");
            await Office.Until(() => _office.Telegram.Sent.Any(t => t == "Az Irodában vár rád egy eredmény (#2): Koncertmeghívó"), "office notice");

            WorkDetails _details = (await _client.Details(2))!;
            Assert.Equal((WorkStatus.InOffice, OfficeItemKind.Result), (_details.Item.Status, _details.Item.OfficeKind!.Value));
            Assert.Equal("Gyertek pénteken!", _details.Notes.Single().Text);
            Assert.Equal((Staff.Veronika, WorkStatus.Closed), (_details.Subtasks.Single().Assignee, _details.Subtasks.Single().Status));

            _office.Claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", new { kind = "result", text = "Gyertek szombaton!" }));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
            Assert.True(await _client.Answer(2, "Mégis szombat lesz"));
            await Office.Until(() => _office.Work.Notes(2).Count == 3, "second result");
            Assert.Contains("Owner: Mégis szombat lesz", _office.Claude.Requests.Last()["messages"]![0]!["content"]!.ToString());

            Assert.True(await _client.Accept(2));
            Assert.False(await _client.Accept(2));
            Assert.Empty(await _client.Work(false));
            Assert.Equal(3, (await _client.Work(true)).Count);
        }
    }

    [Fact]
    public async Task Colleague_failing_twice_becomes_a_question()
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = _office.Client)
        {
            _office.Claude.AdamScript.Enqueue(FakeClaude.Calls("work_assign", _assignDraft));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
            _office.Claude.VeronikaScript.Enqueue(FakeClaude.Stops("refusal"));
            _office.Claude.VeronikaScript.Enqueue(FakeClaude.Stops("refusal"));
            await _office.StartWorker();
            await _client.Request(new OwnerRequest("k1", "Meghívó", ""));
            await _client.Request(new OwnerRequest("k1", "Meghívó", ""));
            await Office.Until(() => _office.Work.Get(1)!.Status == WorkStatus.InOffice, "question");

            Assert.Equal(OfficeItemKind.Question, _office.Work.Get(1)!.OfficeKind);
            Assert.Contains("Veronika kétszer próbálta", _office.Work.Notes(1).Single().Text);
            Assert.Equal(2, (await _client.Work(true)).Count);
        }
    }

    [Fact]
    public async Task Adam_cannot_use_somebody_who_isnt_there()
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = _office.Client)
        {
            _office.Claude.AdamScript.Enqueue(FakeClaude.Calls("work_assign", new { assignee = "gizi", title = "x", details = "x" }));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", new { kind = "question", text = "Nincs ilyen kolléga." }));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
            await _office.StartWorker();
            await _client.Request(new OwnerRequest("k", "Számlák", ""));
            await Office.Until(() => _office.Work.Get(1)!.Status == WorkStatus.InOffice, "question");
            Assert.Empty(_office.Work.Subtasks(1));
            Assert.Contains("tool_failed:work_assign", new AuditLog(_office.Db).ActionsOf(1));
        }
    }

    [Fact]
    public async Task Restart_leaves_a_waiting_main_task_alone()
    {
        await using (Office _office = new Office())
        {
            WorkItem _main = _add(_office, "main");
            _office.Work.TakeNext(Staff.Adam);
            _office.Work.Assign(_main, new List<NewWork> { new NewWork("a", "", "", "") { Assignee = Staff.Veronika }, new NewWork("b", "", "", "") { Assignee = Staff.Veronika } });
            Assert.Equal(0, _office.Work.RecoverInterrupted(Staff.Adam));

            _office.Work.FinishSubtask(_office.Work.TakeNext(Staff.Veronika)!, "a kész");
            Assert.Null(_office.Work.TakeNext(Staff.Adam));
            _office.Work.FinishSubtask(_office.Work.TakeNext(Staff.Veronika)!, "b kész");
            Assert.Equal(_main.Id, _office.Work.TakeNext(Staff.Adam)!.Id);
            Assert.Equal(1, _office.Work.RecoverInterrupted(Staff.Adam));
        }
    }

    [Fact]
    public async Task Result_of_a_cancelled_task_is_thrown_away()
    {
        await using (Office _office = new Office())
        {
            WorkItem _main = _add(_office, "main");
            _office.Work.TakeNext(Staff.Adam);
            _office.Work.Assign(_main, new List<NewWork> { new NewWork("a", "", "", "") { Assignee = Staff.Veronika } });
            WorkItem _part = _office.Work.TakeNext(Staff.Veronika)!;
            Assert.True(_office.Work.Cancel(_main.Id));

            Assert.False(_office.Work.FinishSubtask(_part, "késő"));
            Assert.Empty(_office.Work.Notes(_part.Id));
            Assert.Empty(_office.Work.Open());
        }
    }

    [Fact]
    public async Task Splitting_stops_at_three_levels()
    {
        await using (Office _office = new Office())
        {
            long? _parent = null;
            for (int i = 0; i < 3; i++) _parent = _office.Work.Add(new NewWork("x", "", "test", i.ToString()) { ParentId = _parent }).Id;
            Assert.Throws<ArgumentException>(() => _office.Work.Add(new NewWork("x", "", "test", "deep") { ParentId = _parent }));
        }
    }

    [Fact]
    public async Task Repeating_task_runs_once_after_a_long_break()
    {
        await using (Office _office = new Office())
        {
            WorkItem _item = _office.Work.Add(new NewWork("Heti hírlevél", "", "test", "1")
            {
                Assignee = Staff.Adam,
                Status = WorkStatus.Scheduled,
                StartAt = DateTime.UtcNow.AddDays(-10),
                Schedule = "daily",
            });
            await _office.StartWorker();
            await Office.Until(() => _office.Work.Open().Count == 2, "copy of the task");
            await Task.Delay(2500, TestContext.Current.CancellationToken);

            Assert.Equal(2, _office.Work.Open().Count);
            Assert.InRange(_office.Work.Get(_item.Id)!.StartAt!.Value, DateTime.UtcNow, DateTime.UtcNow.AddDays(1.1));
        }
    }

    [Theory]
    [InlineData("weekdays", "2026-12-25T08:00", "2026-12-28T08:00")]
    [InlineData("daily", "2027-03-27T08:00", "2027-03-28T08:00")]
    [InlineData("weekly", "2026-12-25T08:00", "2027-01-01T08:00")]
    [InlineData("monthly", "2027-01-31T08:00", "2027-02-28T08:00")]
    public void Next_occasion_keeps_the_wall_clock(string repeat, string start, string expected)
    {
        OwnerTime _time = new OwnerTime(new WorkerOptions());
        DateTime _start = _time.Parse(start);
        Assert.Equal(_time.Parse(expected), new Scheduler(null!, _time, null!).Next(_start, repeat, _start));
    }

    [Fact]
    public async Task Office_command_answers_without_the_model()
    {
        await using (Office _office = new Office())
        {
            await _office.StartRelay();
            await _office.StartWorker();
            _office.Telegram.Write(Office.Owner, "/iroda");
            await Office.Until(() => _office.Telegram.Sent.Contains("Az Irodában most semmi nem vár rád."), "office list");
            Assert.Empty(_office.Claude.Requests);
        }
    }

    [Fact]
    public async Task Second_worker_on_the_same_data_refuses_to_start()
    {
        await using (Office _office = new Office())
        {
            await _office.StartWorker();
            await Assert.ThrowsAsync<InvalidOperationException>(() => _office.StartWorker());
        }
    }

    private static WorkItem _add(Office office, string title)
        => office.Work.Add(new NewWork(title, "", "test", title) { Assignee = Staff.Adam });
}
