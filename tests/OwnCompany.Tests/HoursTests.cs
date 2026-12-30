using OwnCompany.Core;
using OwnCompany.Worker;
using OwnCompany.Worker.Agents;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Tests;

/// <summary>The times in the profile: daily summaries, and what waits while the owner wants quiet.</summary>
public class HoursTests
{
    private const string _weekly = "# A tulajdonos profilja\n\n## Hang\nRöviden.\n\n## Időzítés\n- Reggeli összefoglaló: 07:30\n- Esti összefoglaló: hétköznap 18:00\n"
        + "- Csendes idő: 19:00-07:00\n- Csendes idő: vasárnap egész nap\n";

    /// <summary>In January 2026, where the 5th is a Monday.</summary>
    private static DateTime _at(int day, int hour, int minute = 0) => new DateTime(2026, 1, day, hour, minute, 0);

    private static DateTime _utc(Office office, DateTime local) => new OwnerTime(office.Options).FromLocal(local);

    private static DailyNews _news(Office office)
    {
        OwnerTime _time = new OwnerTime(office.Options);
        OwnerChat _chat = new OwnerChat(office.Db);
        OwnerProfile _profile = new OwnerProfile(office.Db, office.Work, _chat, _time, office.Options);
        return new DailyNews(_profile, _chat, _time, office.Work, new Registry(office.Db, _time, office.Options), new BillBook(office.Db, _time));
    }

    private static void _profileFrom(Office office, string text, DateTime written)
    {
        office.Profile = text;
        File.SetLastWriteTimeUtc(Path.Combine(office.Options.DataFolder, "profil.md"), written);
    }

    private static void _queue(Office office, string key, DateTime local)
        => office.Db.Exec("INSERT INTO Outbox(Key, Text, CreatedAt) VALUES($key, $text, $at)", ("$key", key), ("$text", "szöveg " + key), ("$at", _utc(office, local)));

    [Fact]
    public void Reads_the_times()
    {
        OwnerHours _hours = OwnerHours.Read(_weekly);
        Assert.Empty(_hours.Unclear);
        Assert.Equal(_at(5, 7, 30), _hours.Summary(true, _at(5, 12)));
        Assert.Equal(_at(5, 18), _hours.Summary(false, _at(5, 12)));
        Assert.Null(_hours.Summary(false, _at(10, 12)));
        Assert.True(_hours.IsQuiet(_at(5, 19)));
        Assert.True(_hours.IsQuiet(_at(6, 6, 59)));
        Assert.False(_hours.IsQuiet(_at(6, 7)));
        Assert.True(_hours.IsQuiet(_at(4, 12)));
        Assert.Equal(_at(12, 7), _hours.EndOfQuiet(_at(10, 20)));
        Assert.Equal(_at(10, 18, 59), _hours.BeforeQuiet(_at(11, 9)));
        Assert.False(OwnerHours.Read("## Hang\nRöviden.").IsGiven);

        OwnerHours _friday = OwnerHours.Read("## Időzítés\n- **Csendes idő:** péntek 22:00–24:00.\n- Csendes idő: péntek 23:00-06:00");
        Assert.Empty(_friday.Unclear);
        Assert.True(_friday.IsQuiet(_at(10, 5)));
        Assert.False(_friday.IsQuiet(_at(11, 5)));
    }

    [Theory]
    [InlineData("- Csendes idő: este")]
    [InlineData("- Csendes idő: 25:00-07:00")]
    [InlineData("- Csendes idő: hétfő-péntek 19:00-07:00")]
    [InlineData("- Reggeli összefoglaló: hétfő")]
    [InlineData("- Ebédszünet: 12:00")]
    [InlineData("- Csendes idő: egész nap")]
    [InlineData("- Csendes idő: hétköznap\n- Csendes idő: hétvége")]
    [InlineData("- Reggeli összefoglaló: 06:00\n- Csendes idő: 19:00-07:00")]
    public void Says_what_it_cannot_follow(string lines) => Assert.Single(OwnerHours.Read("## Időzítés\n" + lines).Unclear);

    [Fact]
    public async Task Summary_comes_once_at_its_time()
    {
        await using (Office _office = new Office())
        {
            _profileFrom(_office, _weekly, _utc(_office, _at(1, 12)));
            DailyNews _daily = _news(_office);
            OwnerChat _chat = new OwnerChat(_office.Db);
            _office.Work.Add(new NewWork("Ajánlat", "", "manual", "1") { Assignee = Staff.Adam, DueAt = _utc(_office, _at(5, 15)) });
            _office.Work.Add(new NewWork("Holnapi ügy", "", "manual", "2") { Assignee = Staff.Adam, DueAt = _utc(_office, _at(6, 15)) });

            _daily.Keep(_utc(_office, _at(5, 7, 29)));
            _daily.Keep(_utc(_office, _at(5, 11, 31)));
            _daily.Keep(_utc(_office, _at(4, 8)));
            Assert.Empty(_chat.Unsent());
            _daily.Keep(_utc(_office, _at(5, 7, 30)));
            _daily.Keep(_utc(_office, _at(5, 7, 31)));
            string _morning = Assert.Single(_chat.Unsent()).Text;
            Assert.StartsWith("Reggeli összefoglaló\n\n", _morning);
            Assert.Contains("Ma lejár:\n• 01.05. 15:00 Ajánlat (#1)", _morning);
            Assert.DoesNotContain("Holnapi", _morning);

            _daily.Keep(_utc(_office, _at(5, 18, 5)));
            string _evening = _chat.Unsent().Single(t => t.Key.EndsWith("evening")).Text;
            Assert.Contains("Holnapi ügy", _evening);

            _profileFrom(_office, _weekly, _utc(_office, _at(6, 8)));
            _daily.Keep(_utc(_office, _at(6, 8, 1)));
            Assert.Equal(2, _chat.Unsent().Count);
        }
    }

    [Fact]
    public async Task Notifications_wait_for_the_end_of_the_quiet()
    {
        await using (Office _office = new Office())
        {
            _office.Profile = _weekly;
            DailyNews _daily = _news(_office);
            _queue(_office, "office:1", _at(5, 18, 59));
            _queue(_office, "office:2", _at(5, 20));
            _queue(_office, "reply:3", _at(5, 21));
            _queue(_office, "letter:4", _at(6, 2));

            Assert.Equal(new[] { "reply:3" }, _daily.Outgoing(_utc(_office, _at(5, 22))).Select(p => p.Text.Key));
            List<Parcel> _all = _daily.Outgoing(_utc(_office, _at(6, 7)));
            Assert.Equal(new[] { "quiet:letter:4", "office:1", "reply:3" }, _all.Select(p => p.Text.Key));
            Assert.Equal(new[] { "office:2", "letter:4" }, _all[0].Keys);
            Assert.Equal("Ez érkezett a csendes idő alatt:\n\n• szöveg office:2\n\n• szöveg letter:4", _all[0].Text.Text);
        }
    }

    [Fact]
    public async Task Reminders_keep_out_of_the_quiet_unless_asked_for()
    {
        await using (Office _office = new Office())
        {
            DailyNews _daily = _news(_office);
            OwnerHours _hours = OwnerHours.Read(_weekly);
            WorkItem _task = _office.Work.Add(new NewWork("Ajánlat", "", "manual", "1") { DueAt = _utc(_office, _at(6, 6)) });
            DateTime _when(string sourceRef, DateTime due, DateTime now)
            {
                WorkItem _reminder = _office.Work.Add(new NewWork("x", "", "reminder", sourceRef) { Status = WorkStatus.Scheduled, DueAt = _utc(_office, due) });
                return new OwnerTime(_office.Options).ToLocal(_daily.When(_reminder, _hours, _utc(_office, now)));
            }

            Assert.Equal(_at(5, 21), _when("7:0", _at(5, 21), _at(5, 9)));
            Assert.Equal(_at(6, 7), _when("ask:1:x", _at(5, 21), _at(5, 9)));
            Assert.Equal(_at(12, 7), _when("bill:1:x", _at(11, 9), _at(5, 9)));
            Assert.Equal(_at(5, 18, 59), _when($"due:{_task.Id}:a", _at(6, 4), _at(5, 9)));
            Assert.Equal(_at(6, 4), _when($"due:{_task.Id}:b", _at(6, 4), _at(5, 23)));
            Assert.Equal(_at(5, 12), _when($"due:{_task.Id}:c", _at(5, 12), _at(5, 9)));
        }
    }

    /// <summary>The whole way to Telegram, with the quiet set around the present.</summary>
    [Fact]
    public async Task Quiet_owner_still_gets_answers()
    {
        await using (Office _office = new Office())
        {
            DateTime _local = new OwnerTime(_office.Options).ToLocal(DateTime.UtcNow);
            _office.Profile = $"# A tulajdonos profilja\n\n## Időzítés\n- Csendes idő: {_local.AddHours(-1):HH:mm}-{_local.AddHours(1):HH:mm}\n";
            new OwnerChat(_office.Db).Send("office:1", "elkészült valami");
            await _office.StartRelay();
            await _office.StartWorker();
            _office.Claude.Script.Enqueue(FakeClaude.Says("Itt vagyok."));
            _office.Telegram.Write(Office.Owner, "Itt vagy?");
            await Office.Until(() => _office.Telegram.Sent.Contains("Itt vagyok."), "answer");
            Assert.DoesNotContain("elkészült valami", _office.Telegram.Sent);

            _office.Profile = "# A tulajdonos profilja\n\n## Időzítés\n- Csendes idő: nincs\n";
            await Office.Until(() => _office.Telegram.Sent.Contains("elkészült valami"), "held message");
        }
    }
}
