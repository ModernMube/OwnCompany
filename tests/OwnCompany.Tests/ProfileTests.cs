using OwnCompany.Core;
using OwnCompany.Worker;
using OwnCompany.Worker.Agents;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Tests;

/// <summary>Szintia gets to know the owner: the questions, the md file made of them, and keeping that up to date.</summary>
public class ProfileTests
{
    private const string _file = "# A tulajdonos profilja\n\n## Hang\nRöviden.\n\n## Válaszok a kérdésekre\n\n1. Hogyan? Bélának\n\n## Változások\n\n- 2026.01.02. Régi\n";

    private static async Task _say(Office office, string text, string expected)
    {
        int _before = office.Telegram.Sent.Count;
        office.Telegram.Write(Office.Owner, text);
        await Office.Until(() => office.Telegram.Sent.Skip(_before).Any(t => t.Contains(expected)), $"'{expected}' after '{text}'");
    }

    private static List<string> _requests(Office office) => office.Claude.Requests.Select(r => r["messages"]![0]!["content"]!.ToString()).ToList();

    private static OwnerProfile _profile(Office office) => new OwnerProfile(office.Db, office.Work, new OwnerChat(office.Db), new OwnerTime(office.Options), office.Options);

    private static string _zoneWhereItIs(int hour)
    {
        int _ahead = (hour - DateTime.UtcNow.Hour + 36) % 24 - 12;
        return "--Company:TimeZone=Etc/GMT" + (_ahead > 0 ? $"-{_ahead}" : $"+{-_ahead}");
    }

    /// <summary>They don't have to write first, but nobody gets asked at night.</summary>
    [Theory]
    [InlineData(12, 1)]
    [InlineData(2, 0)]
    public async Task Asks_by_itself_in_the_daytime(int hour, int expected)
    {
        await using (Office _office = new Office())
        {
            _office.Profile = null;
            await _office.StartRelay();
            await _office.StartWorker(_zoneWhereItIs(hour));
            if (expected > 0) await Office.Until(() => _office.Telegram.Sent.Count > 0, "the question about time");
            await Task.Delay(1500, TestContext.Current.CancellationToken);
            Assert.Equal(expected, _office.Telegram.Sent.Count(t => t.Contains("20 rövid kérdésem")));
        }
    }

    [Fact]
    public async Task Twenty_answers_become_the_profile()
    {
        await using (Office _office = new Office())
        {
            _office.Profile = null;
            await _office.StartRelay();
            await _office.StartWorker(_zoneWhereItIs(2));
            _office.Claude.Script.Enqueue(FakeClaude.Says("Szia!"));
            await _say(_office, "Szia", "20 rövid kérdésem lenne");
            Assert.Contains("don't have the owner's profile", _requests(_office).Last());

            _office.Claude.Script.Enqueue(FakeClaude.Calls("profile_time", new { }));
            _office.Claude.Script.Enqueue(FakeClaude.Says("Rendben, kezdjük!"));
            await _say(_office, "Most jó", "1/20. Hogyan szólítsalak");

            _office.Claude.Script.Enqueue(FakeClaude.Calls("profile_answer", new { answer = "Béla, tegeződjünk" }));
            _office.Claude.Script.Enqueue(FakeClaude.Says("Örülök, Béla!"));
            await _say(_office, "Béla vagyok, tegezz", "2/20.");

            _office.Claude.Script.Enqueue(FakeClaude.Says("Az áfa hétfőn jár le."));
            await _say(_office, "Mikor jár le az áfa?", "ez a kérdés vár rád:\n2/20.");
            Assert.Contains("? Béla, tegeződjünk\n</answers_so_far>", _requests(_office).Last());
            await _say(_office, "kihagyom", "3/20.");
            await _say(_office, "Passz.", "4/20.");
            await _say(_office, "passz", "5/20. Milyen választ szeretsz?\nA) egy mondat");
            int _runs = _office.Claude.Requests.Count;
            await _say(_office, "b", "6/20.");

            await _office.StopWorker();
            await _office.StartWorker();
            for (int i = 7; i <= 20; i++) await _say(_office, ProfileQuestions.All[i - 2].Options.Length > 0 ? "A" : "kihagyom", $"{i}/20.");
            Assert.Equal(_runs, _office.Claude.Requests.Count);
            _office.Claude.Script.Enqueue(FakeClaude.Says("```markdown\n## Hang\nTegezd, szólítsd Bélának.\n\n## Időzítés\n- Reggeli összefoglaló: nincs\n- Csendes idő: nincs\n```"));
            await _say(_office, "kihagyom", "Elkészült a profilod");

            Assert.StartsWith("# A tulajdonos profilja\n\n## Hang\nTegezd, szólítsd Bélának.\n\n## Időzítés\n- Reggeli összefoglaló: nincs\n- Csendes idő: nincs\n\n## Válaszok a kérdésekre\n\n1. Hogyan szólítsalak", _office.Profile);
            Assert.Contains("? Béla, tegeződjünk\n2. ", _office.Profile);
            Assert.Contains("5. Milyen választ szeretsz? B) rövid összefoglaló", _office.Profile);
            Assert.Equal(0, _office.Db.Count("SELECT COUNT(*) FROM ProfileAnswers"));
            Assert.Equal(0, _office.Db.Count("SELECT COUNT(*) FROM Audit WHERE Detail LIKE '%tegez%' AND Action='replied'"));

            _office.Claude.Script.Enqueue(FakeClaude.Says("Itt vagyok."));
            await _say(_office, "Itt vagy?", "Itt vagyok.");
            string _last = _requests(_office).Last();
            Assert.Contains("<owner_profile>\n## Hang\nTegezd, szólítsd Bélának.\n\n## Időzítés", _last);
            Assert.DoesNotContain("Válaszok a kérdésekre", _last);
            await _say(_office, "/profil", "## Hang\nTegezd");
            Assert.Single(_office.Telegram.Sent, t => t.Contains("20 rövid kérdésem"));
        }
    }

    /// <summary>They name a time, the questions come then. Those who don't want it aren't asked before the day they get.</summary>
    [Fact]
    public async Task Questions_wait_for_the_time_the_owner_gives()
    {
        await using (Office _office = new Office())
        {
            _office.Profile = null;
            OwnerProfile _asks = _profile(_office);
            _asks.AskForTime();
            _asks.AskForTime();
            Assert.Single(new OwnerChat(_office.Db).Unsent());

            _asks.AskLater(DateTime.UtcNow.AddDays(3));
            _asks.AskForTime();
            _asks.Start(DateTime.UtcNow.AddHours(1));
            _asks.Keep();
            Assert.False(_asks.IsAsking);
            Assert.Single(new OwnerChat(_office.Db).Unsent());

            _asks.Start(DateTime.UtcNow.AddSeconds(-1));
            _asks.Keep();
            _asks.Keep();
            Assert.True(_asks.IsAsking);
            Assert.Contains("1/20.", Assert.Single(new OwnerChat(_office.Db).Unsent(), t => t.Key.StartsWith("profile-start")).Text);

            Assert.Contains("jelszó", _asks.Answer("A jelszavam almafa12"));
            Assert.StartsWith("1/20.", _asks.ShowCurrent());
            _asks.Answer("Béla");
            _asks.Start(DateTime.UtcNow.AddHours(1));
            _asks.Start();
            Assert.StartsWith("Folytassuk ott", _asks.Opening());
        }
    }

    [Fact]
    public async Task Profile_follows_how_the_owner_behaves()
    {
        await using (Office _office = new Office())
        {
            _office.Profile = _file;
            for (int i = 0; i < 9; i++) _office.Db.Exec("INSERT INTO ChatLog(FromOwner, Text, At) VALUES(1, 'Írd le részletesen ' || $i, $now), (0, 'idegen szöveg', $now)", ("$i", i), ("$now", DateTime.UtcNow));
            _profile(_office).Keep();
            Assert.Empty(_office.Work.Open());

            _office.Db.Exec("INSERT INTO ChatLog(FromOwner, Text, At) VALUES(1, 'Bővebben kérem', $now)", ("$now", DateTime.UtcNow));
            _office.Claude.Script.Enqueue(FakeClaude.Says("Változás: Részletesebb választ kér.\n## Hang\nRészletesen."));
            await _office.StartWorker();
            await Office.Until(() => _office.Profile!.Contains("Részletesen."), "new profile");
            await Office.Until(() => _office.Work.Get(1)!.Status == WorkStatus.Closed, "review closed");
            Assert.StartsWith("# A tulajdonos profilja\n\n## Hang\nRészletesen.\n\n## Válaszok a kérdésekre\n\n1. Hogyan? Bélának\n\n## Változások\n\n- ", _office.Profile);
            Assert.EndsWith(" Részletesebb választ kér.\n- 2026.01.02. Régi\n", _office.Profile);
            Assert.Contains("Bővebben kérem", _requests(_office).Single());
            Assert.DoesNotContain("idegen szöveg", _requests(_office).Single());
            Assert.Empty(new OwnerChat(_office.Db).Unsent());

            _profile(_office).Keep();
            Assert.Empty(_office.Work.Open());
        }
    }

    [Fact]
    public async Task Owner_can_have_it_corrected()
    {
        await using (Office _office = new Office())
        {
            _office.Profile = _file;
            await _office.StartRelay();
            await _office.StartWorker();
            _office.Claude.Script.Enqueue(FakeClaude.Calls("profile_fix", new { what = "Magázni kell" }));
            _office.Claude.Script.Enqueue(FakeClaude.Says("Rendben, átírom."));
            _office.Claude.Script.Enqueue(FakeClaude.Says("**Változás:** mostantól magázást kér.\n\n## Hang\nMagázd."));
            await _say(_office, "Inkább magázz", "Átírtam a profilodat. Mostantól magázást kér.");
            Assert.Contains("make it: Magázni kell", _requests(_office).Last());
            Assert.Contains("## Hang\nMagázd.", _office.Profile);
        }
    }

    /// <summary>If the model can't put it together, the answers alone are still a profile.</summary>
    [Fact]
    public async Task Answers_are_not_lost_when_the_summary_fails()
    {
        await using (Office _office = new Office())
        {
            _office.Profile = null;
            OwnerProfile _asks = _profile(_office);
            _asks.Start();
            for (int i = 0; i < 20; i++) _asks.Answer("válasz " + i);
            _office.Claude.Script.Enqueue(FakeClaude.Stops("refusal"));
            _office.Claude.Script.Enqueue(FakeClaude.Says(new string('x', 5000)));
            await _office.StartWorker();
            await Office.Until(() => _office.Work.Get(1)!.Status == WorkStatus.Closed, "giving up");
            Assert.Contains("válasz 19", _asks.Text);
            Assert.False(_asks.IsAsking);
        }
    }
}
