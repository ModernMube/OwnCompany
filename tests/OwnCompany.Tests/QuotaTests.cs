using OwnCompany.Core;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Tests;

/// <summary>Near the plan's limit only what can't wait gets done.</summary>
public class QuotaTests
{
    [Theory]
    [InlineData(85, 20)]
    [InlineData(20, 95)]
    public async Task Only_urgent_work_runs_near_the_limit(int fiveHour, int weekly)
    {
        await using (Office _office = new Office())
        {
            _office.UsePlan(fiveHour, weekly);
            WorkStore _work = _office.Work;
            long _later = _work.Add(new NewWork("Ráér", "", "office", "1") { Assignee = Staff.Adam }).Id;
            long _urgent = _work.Add(new NewWork("Sürgős", "", "office", "2") { Assignee = Staff.Adam, IsUrgent = true }).Id;
            long _due = _work.Add(new NewWork("Egy óra múlva kell", "", "office", "3") { Assignee = Staff.Adam, DueAt = DateTime.UtcNow.AddHours(1) }).Id;
            for (int i = 0; i < 2; i++)
            {
                _office.Claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", new { kind = "notice", text = "kész" }));
                _office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
            }
            await _office.StartRelay();
            await _office.StartWorker();

            await Office.Until(() => _work.Get(_urgent)!.Status == WorkStatus.InOffice && _work.Get(_due)!.Status == WorkStatus.InOffice, "urgent ones");
            await Office.Until(() => _work.Get(_later)!.IsPostponed, "postponing");
            WorkItem _moved = _work.Get(_later)!;
            Assert.Equal((WorkStatus.Scheduled, 0), (_moved.Status, _moved.Attempts));
            Assert.InRange(_moved.StartAt!.Value, DateTime.UtcNow.AddMinutes(110), DateTime.UtcNow.AddMinutes(121));
            await Office.Until(() => _office.Telegram.Sent.Any(t => t.StartsWith("Fogytán a Claude-előfizetésed kerete")), "notice");

            _office.Telegram.Write(Office.Owner, "/keret");
            await Office.Until(() => _office.Telegram.Sent.Any(t => t.StartsWith($"Claude-keret: az 5 órásból {fiveHour}%, a hetiből {weekly}% fogyott el. Most csak")), "/keret");

            _office.Claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", new { kind = "notice", text = "ez is kész" }));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
            using (CompanyClient _client = _office.Client) Assert.True(await _client.Edit(_later, new WorkEdit("Ráér", "", null, null, true)));
            await Office.Until(() => _work.Get(_later)!.Status == WorkStatus.InOffice, "the one that became urgent");
        }
    }

    [Fact]
    public async Task Postponed_work_goes_on_when_there_is_room_again()
    {
        await using (Office _office = new Office())
        {
            _office.UsePlan(85, 20);
            WorkStore _work = _office.Work;
            long _id = _work.Add(new NewWork("Ráér", "", "office", "1") { Assignee = Staff.Adam }).Id;
            await _office.StartWorker();
            await Office.Until(() => _work.Get(_id)!.IsPostponed, "postponing");
            Assert.Empty(_office.Claude.Requests);
            await _office.StopWorker();

            _office.UsePlan(2, 21);
            _office.Claude.AdamScript.Enqueue(FakeClaude.Calls("work_assign", new { assignee = "veronika", title = "Szöveg", details = "Írd meg", careful = "yes" }));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
            _office.Claude.VeronikaScript.Enqueue(FakeClaude.Says("Hosszú, kész szöveg."));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", new { kind = "result", result_of = "2" }));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
            await _office.StartWorker();
            await Office.Until(() => _work.Get(_id)!.Status == WorkStatus.InOffice, "result");
            Assert.Equal("Hosszú, kész szöveg.", _work.Notes(_id).Single().Text);
            Assert.True(_work.Subtasks(_id).Single().IsCareful);
            Assert.False(_work.Get(_id)!.IsPostponed);
        }
    }

    [Fact]
    public async Task Limit_reached_during_a_run_postpones_the_rest()
    {
        await using (Office _office = new Office())
        {
            WorkStore _work = _office.Work;
            long _first = _work.Add(new NewWork("Egyik", "", "office", "1") { Assignee = Staff.Adam }).Id;
            long _second = _work.Add(new NewWork("Másik", "", "office", "2") { Assignee = Staff.Adam }).Id;
            _office.Claude.AdamScript.Enqueue(FakeClaude.Limit(DateTimeOffset.UtcNow.AddHours(3).ToUnixTimeSeconds(), false));
            await _office.StartWorker();
            await Office.Until(() => _work.Get(_first)!.IsPostponed && _work.Get(_second)!.IsPostponed, "postponing");
            Assert.Single(_office.Claude.Requests);
        }
    }

    [Fact]
    public async Task Urgency_counts_for_the_whole_job()
    {
        await using (Office _office = new Office())
        {
            WorkStore _work = _office.Work;
            WorkItem _main = _work.Add(new NewWork("Fő", "", "office", "1") { Assignee = Staff.Adam });
            _work.TakeNext(Staff.Adam);
            _work.Assign(_main, new List<NewWork> { new NewWork("Rész", "", "", "") { Assignee = Staff.Veronika } });
            WorkItem _part = _work.Postpone(DateTime.UtcNow.AddHours(1)).Single();
            _work.Edit(_part.Id, new WorkEdit("Rész", "", null, null, true));
            Assert.True(_work.Get(_main.Id)!.IsUrgent);
            Assert.Equal(WorkStatus.Assigned, _work.BringBack(DateTime.UtcNow.AddHours(1)).Single().Status);
        }
    }
}
