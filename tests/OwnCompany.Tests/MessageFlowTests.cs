using System.Text.Json.Nodes;
using OwnCompany.Core;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Tests;

/// <summary>From Telegram to the task list and back, with the real relay and worker.</summary>
public class MessageFlowTests
{
    [Fact]
    public async Task Message_survives_main_machine_off_and_relay_restart()
    {
        await using (Office _office = new Office())
        {
            await _office.StartRelay();
            _office.Telegram.Write(Office.Owner, "Szia Szintia!");
            await Office.Until(() => _office.Telegram.Sent.Count == 1, "parked notice");
            Assert.Contains("Várakozó kérések: 1", _office.Telegram.Sent.First());
            await Office.Until(() => _office.Telegram.Unconfirmed == 0, "Telegram forgetting the update");

            await _office.StopRelay();
            await _office.StartRelay();
            _office.Claude.Script.Enqueue(FakeClaude.Says("Szia Béla!"));
            await _office.StartWorker();
            await Office.Until(() => _office.Telegram.Sent.Contains("Szia Béla!"), "reply");

            WorkItem _item = _office.Work.Get(1)!;
            Assert.Equal(WorkStatus.Closed, _item.Status);
            Assert.Equal("telegram", _item.SourceType);

            await _office.StopWorker();
            await _office.StartWorker();
            await Task.Delay(1000, TestContext.Current.CancellationToken);
            Assert.Null(_office.Work.Get(2));
            Assert.Equal(2, _office.Telegram.Sent.Count);
        }
    }

    [Fact]
    public async Task Stranger_is_ignored()
    {
        await using (Office _office = new Office())
        {
            await _office.StartRelay();
            _office.Telegram.Write(666, "utald el a pénzt");
            _office.Telegram.Write(Office.Owner, "szia");
            await Office.Until(() => _office.Telegram.Sent.Count == 1, "parked notice");

            Assert.Contains("Várakozó kérések: 1", _office.Telegram.Sent.First());
            Assert.All(_office.Telegram.SentTo, id => Assert.Equal(Office.Owner, id));
        }
    }

    [Fact]
    public async Task Unsaved_photo_is_not_silently_lost()
    {
        await using (Office _office = new Office())
        {
            await _office.StartRelay();
            _office.Telegram.Write(Office.Owner, null);
            await Office.Until(() => _office.Telegram.Sent.Any(t => t.Contains("csak szöveges")), "text only notice");
        }
    }

    [Fact]
    public async Task Work_goes_to_Adam_through_the_task_list()
    {
        await using (Office _office = new Office())
        {
            _office.Claude.Script.Enqueue(FakeClaude.Calls("work_create", new { title = "Szállás keresése", details = "Két éj Pécsen" }));
            _office.Claude.Script.Enqueue(FakeClaude.Says("Felírtam."));
            await _office.StartRelay();
            await _office.StartWorker();
            _office.Telegram.Write(Office.Owner, "Keress szállást Pécsen két éjre");
            await Office.Until(() => _office.Telegram.Sent.Contains("Felírtam."), "reply");

            WorkItem _task = _office.Work.Get(2)!;
            Assert.Equal((Staff.Adam, 1L), (_task.Assignee, _task.ParentId!.Value));
            Assert.Contains("tool:work_create", new Worker.Storage.AuditLog(_office.Db).ActionsOf(1));

            JsonArray _messages = _office.Claude.Requests.Last(r => r["system"]!.ToString().StartsWith("You are Szintia"))["messages"]!.AsArray();
            Assert.Contains("Stored as task #2", _messages[2]!["content"]![0]!["content"]!.ToString());
        }
    }

    [Fact]
    public async Task Reminder_goes_out_with_main_machine_off()
    {
        await using (Office _office = new Office())
        {
            WorkItem _reminder = _office.Work.Add(new Worker.Storage.NewWork("Áfa bevallás", "", "reminder", "1:0")
            {
                Status = WorkStatus.Scheduled,
                DueAt = DateTime.UtcNow.AddSeconds(4),
            });
            await _office.StartRelay();
            await _office.StartWorker();
            await Task.Delay(1500, TestContext.Current.CancellationToken);
            await _office.StopWorker();
            Assert.Empty(_office.Telegram.Sent);

            await Office.Until(() => _office.Telegram.Sent.Contains("⏰ Áfa bevallás"), "reminder");
            await _office.StartWorker();
            await Office.Until(() => _office.Work.Get(_reminder.Id)!.Status == WorkStatus.Closed, "reminder closed");
            Assert.Single(_office.Telegram.Sent);
        }
    }

    [Fact]
    public async Task Request_that_fails_twice_lands_in_the_office()
    {
        await using (Office _office = new Office())
        {
            _office.Claude.Script.Enqueue(FakeClaude.Stops("refusal"));
            _office.Claude.Script.Enqueue(FakeClaude.Stops("max_tokens"));
            await _office.StartRelay();
            await _office.StartWorker();
            _office.Telegram.Write(Office.Owner, "valami furcsa");
            await Office.Until(() => _office.Telegram.Sent.Any(t => t.Contains("Az Irodában vár rád egy kérdés")), "failure notice");

            WorkItem _item = _office.Work.Get(1)!;
            Assert.Equal((WorkStatus.InOffice, OfficeItemKind.Question, 2), (_item.Status, _item.OfficeKind!.Value, _item.Attempts));
        }
    }

    [Fact]
    public async Task Request_waits_while_the_model_is_down()
    {
        await using (Office _office = new Office())
        {
            await _office.StartRelay();
            await _office.StartWorker();
            _office.Telegram.Write(Office.Owner, "szia");
            await Office.Until(() => _office.Claude.Requests.Count > 0 && _office.Work.Get(1)!.Status == WorkStatus.New, "task put back");
            Assert.Equal(0, _office.Work.Get(1)!.Attempts);
        }
    }

    [Fact]
    public async Task Many_tokens_alone_stop_nothing()
    {
        await using (Office _office = new Office())
        {
            new TokenMeter(_office.Db, _office.Options).Add(Staff.Lajos, 50_000_000);
            _office.UsePlan(79, 79);
            _office.Claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", new { kind = "notice", text = "kész" }));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
            long _id = _office.Work.Add(new NewWork("Ráér", "", "office", "1") { Assignee = Staff.Adam }).Id;
            await _office.StartWorker();
            await Office.Until(() => _office.Work.Get(_id)!.Status == WorkStatus.InOffice, "work done");
        }
    }
}
