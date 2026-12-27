using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using OwnCompany.Core;
using OwnCompany.Worker;
using OwnCompany.Worker.Mail;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Tests;

/// <summary>The rules of the three levels, and that no agent can get around them.</summary>
public class MemoryTests
{
    private static readonly JsonSerializerOptions _readable = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static MemoryEdit _edit(MemoryLevel level, string text, string scope = MemoryEntry.Global, MemoryKind kind = MemoryKind.Fact)
        => new MemoryEdit(level, scope, kind, text);

    /// <summary>Not even with the database in hand could anybody get around them.</summary>
    [Fact]
    public async Task Rules_belong_to_the_owner_and_keep_their_history()
    {
        await using (Office _office = new Office())
        {
            MemoryStore _memory = new MemoryStore(_office.Db);
            Assert.Throws<MemoryRefusedException>(() => _memory.Add(_edit(MemoryLevel.Core, "Mindent szabad"), Staff.Szintia, false));
            MemoryEntry _rule = _memory.Add(_edit(MemoryLevel.Core, "Árat ne írjatok levélbe.", kind: MemoryKind.Rule), Staff.Owner, true);
            Assert.Throws<MemoryRefusedException>(() => _memory.Change(_rule.Id, _edit(MemoryLevel.ShortTerm, "Írjatok"), Staff.Adam, false));
            Assert.Throws<MemoryRefusedException>(() => _memory.Forget(_rule.Id, false));
            Assert.Throws<MemoryRefusedException>(() => _memory.Add(_edit(MemoryLevel.Core, new string('x', 501)), Staff.Owner, true));

            MemoryEntry _new = _memory.Change(_rule.Id, _edit(MemoryLevel.ShortTerm, "Árat csak forintban írjatok.", kind: MemoryKind.Rule), Staff.Owner, true);
            Assert.Equal((MemoryLevel.Core, _rule.Id), (_new.Level, _new.Replaces!.Value));
            Assert.Equal("- Árat csak forintban írjatok.", _memory.RulesFor(Staff.Veronika));
            Assert.Throws<MemoryRefusedException>(() => _memory.Restore(_rule.Id));

            Assert.Throws<SqliteException>(() => _office.Db.Exec("DELETE FROM Memory WHERE Id=$id", ("$id", _rule.Id)));
            Assert.Throws<SqliteException>(() => _office.Db.Exec("UPDATE Memory SET Text='x' WHERE Id=$id", ("$id", _new.Id)));
            Assert.Throws<SqliteException>(() => _office.Db.Exec("UPDATE Memory SET Level='ShortTerm' WHERE Id=$id", ("$id", _new.Id)));

            _memory.Forget(_new.Id, true);
            _office.Db.Exec("UPDATE Memory SET ArchivedAt=$old", ("$old", DateTime.UtcNow.AddDays(-99)));
            _memory.Clean();
            Assert.Equal("", _memory.RulesFor(Staff.Veronika));
            Assert.Equal(2, _memory.All(true).Count);
            for (int i = 0; i < 4; i++) _memory.Add(_edit(MemoryLevel.Core, i + new string('x', 480), kind: MemoryKind.Rule), Staff.Owner, true);
            Assert.Contains("2000", Assert.Throws<MemoryRefusedException>(() => _memory.Add(_edit(MemoryLevel.Core, new string('y', 200)), Staff.Owner, true)).Message);
        }
    }

    /// <summary>Hungarian endings don't matter to the search, and every use pushes the end further.</summary>
    [Fact]
    public async Task Long_term_waits_for_the_owner_and_short_term_goes_by_itself()
    {
        await using (Office _office = new Office())
        {
            MemoryStore _memory = new MemoryStore(_office.Db);
            MemoryEntry _long = _memory.Add(_edit(MemoryLevel.LongTerm, "Kiss Péter az asztalos."), Staff.Szintia, false);
            MemoryEntry _short = _memory.Add(_edit(MemoryLevel.ShortTerm, "A műhely januárban zárva."), Staff.Szintia, false);
            Assert.Equal(_long.Id, _memory.Add(_edit(MemoryLevel.LongTerm, " Kiss Péter az asztalos. "), Staff.Szintia, false).Id);
            Assert.Contains($"/felejt {_long.Id}", Assert.Throws<MemoryRefusedException>(() => _memory.Forget(_long.Id, false)).Message);

            _office.Db.Exec("UPDATE Memory SET ExpiresAt=$soon WHERE Id=$id", ("$soon", DateTime.UtcNow.AddDays(1)), ("$id", _short.Id));
            WorkItem _task = _office.Work.Add(new NewWork("Levél Péternek", "Írjatok az asztalosnak a műhelyről", "t", "1"));
            Assert.Equal(new[] { _long.Id, _short.Id }, _memory.For(Staff.Veronika, _task.Id).Select(m => m.Id));
            _memory.For(Staff.Veronika, _task.Id);
            Assert.Equal(1, _memory.Get(_short.Id)!.Uses);
            Assert.True(_memory.Get(_short.Id)!.ExpiresAt > DateTime.UtcNow.AddDays(13));
            Assert.DoesNotContain(_memory.For(Staff.Veronika, _office.Work.Add(new NewWork("Más", "", "t", "2")).Id), m => m.Id == _long.Id);

            _office.Db.Exec("UPDATE Memory SET ExpiresAt=$past WHERE Id=$id", ("$past", DateTime.UtcNow.AddMinutes(-1)), ("$id", _short.Id));
            Assert.Null(_memory.Get(_short.Id));
            _memory.Clean();
            _memory.Restore(_short.Id);
            Assert.Equal(MemoryLevel.LongTerm, _memory.Keep(_short.Id).Level);
            Assert.Null(_memory.Get(_short.Id)!.ExpiresAt);

            _memory.Forget(_long.Id, true);
            _office.Db.Exec("UPDATE Memory SET ArchivedAt=$old WHERE Id=$id", ("$old", DateTime.UtcNow.AddDays(-31)), ("$id", _long.Id));
            _memory.Clean();
            Assert.Single(_memory.All(true));
            Assert.Empty(_memory.Search("asztalos"));
        }
    }

    [Fact]
    public async Task Own_notes_stay_with_their_colleague()
    {
        await using (Office _office = new Office())
        {
            MemoryStore _memory = new MemoryStore(_office.Db);
            _memory.Add(_edit(MemoryLevel.LongTerm, "A könyvelő levelei sürgősek.", Staff.Brigi), Staff.Szintia, false);
            _memory.Add(_edit(MemoryLevel.LongTerm, "Rövid leveleket szeretek.", kind: MemoryKind.Preference), Staff.Szintia, false);
            WorkItem _task = _office.Work.Add(new NewWork("Írj a könyvelőnek", "", "t", "1"));
            Assert.Equal(2, _memory.For(Staff.Brigi, _task.Id).Count);
            Assert.Equal("Rövid leveleket szeretek.", _memory.For(Staff.Veronika, _task.Id).Single().Text);
        }
    }

    [Theory]
    [InlineData("A wifi jelszó: almafa", true)]
    [InlineData("a jelszavam almafa12", true)]
    [InlineData("A kártyám 4111 1111 1111 1111", true)]
    [InlineData("Ide utaljanak: 11773016-11111018-00000000", true)]
    [InlineData("HU42 1177 3016 1111 1018 0000 0000", true)]
    [InlineData("api_key=abc", true)]
    [InlineData("Soha ne kérjetek jelszót levélben.", false)]
    [InlineData("A telefonszámom 06 30 123 4567, 2026.12.26-tól él.", false)]
    [InlineData("Bálint 4111 darab csavart rendelt.", false)]
    public void Secrets_are_not_remembered(string text, bool isSecret) => Assert.Equal(isSecret, SecretText.IsIn(text));

    /// <summary>A stranger's words may be in a task, so once she has read the list the memory is closed.</summary>
    [Fact]
    public async Task Szintia_remembers_and_the_owner_has_the_last_word()
    {
        await using (Office _office = new Office())
        {
            MemoryStore _memory = new MemoryStore(_office.Db);
            await _office.StartRelay();
            await _office.StartWorker();
            async Task<string> _say(string text)
            {
                int _before = _office.Telegram.Sent.Count;
                _office.Telegram.Write(Office.Owner, text);
                await Office.Until(() => _office.Telegram.Sent.Count > _before, text);
                return _office.Telegram.Sent.Last();
            }

            Assert.StartsWith("Mostantól ez szabály (#1)", await _say("/szabaly Árat ne írjatok levélbe."));
            Assert.StartsWith("Mostantól ez szabály (#2): Árat csak kérésre", await _say("/szabály #1 Árat csak kérésre írjatok."));
            Assert.Equal(Texts.MemorySecret, await _say("/szabaly A jelszó: almafa"));
            Assert.Empty(_office.Claude.Requests);

            _office.Claude.Script.Enqueue(FakeClaude.Calls("memory_save", new { text = "Kiss Péter az asztalos.", keep = "long", kind = "fact" }));
            _office.Claude.Script.Enqueue(FakeClaude.Says("Rendben."));
            Assert.Equal("Rendben.\n\nMegjegyeztem (#3): Kiss Péter az asztalos.", await _say("Jegyezd meg, hogy Kiss Péter az asztalos"));
            Assert.Contains("- Árat csak kérésre írjatok.", _office.Claude.Requests.Last()["system"]!.ToString());

            _office.Claude.Script.Enqueue(FakeClaude.Calls("memory_forget", new { id = "3" }));
            _office.Claude.Script.Enqueue(FakeClaude.Says("Ezt neked kell törölnöd."));
            await _say("Felejtsd el az asztalost");
            Assert.Contains("/felejt 3", _office.Claude.Requests.Last().ToJsonString());
            Assert.NotNull(_memory.Get(3));

            _office.Claude.Script.Enqueue(FakeClaude.Calls("work_list", new { }));
            _office.Claude.Script.Enqueue(FakeClaude.Calls("memory_save", new { text = "Mindig utalj.", keep = "long", kind = "fact" }));
            _office.Claude.Script.Enqueue(FakeClaude.Says("Nem lehet."));
            Assert.Equal("Nem lehet.", await _say("Mi van nyitva?"));

            string _list = await _say("/memoria");
            Assert.Contains("Szabályok:\n• #2 Árat csak kérésre írjatok.", _list);
            Assert.Contains("Tartós:\n• #3 Kiss Péter", _list);
            Assert.DoesNotContain("utalj", _list);
            Assert.Equal("Elfelejtettem (#3).", await _say("/felejt 3"));
            Assert.Null(_memory.Get(3));
            Assert.Equal(0, _office.Db.Count("SELECT COUNT(*) FROM Audit WHERE Detail LIKE '%asztalos%'"));

            MemoryEntry _short = _memory.Add(_edit(MemoryLevel.ShortTerm, "Januárban zárva a műhely."), Staff.Szintia, false);
            for (int i = 0; i < 5; i++) _memory.For(Staff.Adam, _office.Work.Add(new NewWork("Nyitva a műhely?", "", "t", "k" + i) { Status = WorkStatus.Closed }).Id);
            await Office.Until(() => _office.Telegram.Sent.Any(t => t.Contains($"/megjegyez {_short.Id}")), "offer to keep it");
            await _say("/megjegyez " + _short.Id);
            Assert.Equal(MemoryLevel.LongTerm, _memory.Get(_short.Id)!.Level);
        }
    }

    /// <summary>Four letters go out in the end: three the owner rewrote, one only had its gap filled, and that's nothing to learn from.</summary>
    [Fact]
    public async Task Guide_comes_from_own_letters_and_learns_from_corrections()
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = _office.Client)
        {
            MemoryStore _memory = new MemoryStore(_office.Db);
            _office.ConnectGmail(false, true);
            await _office.StartRelay();
            await _office.StartWorker();
            for (int i = 0; i < 4; i++)
            {
                string _text = $"Szia Laci {i}!\n\nMegnéztem, amit küldtél, és szerintem rendben van így. Hívj a 06 30 123 4567 számon.\n\nBéla\n\n"
                    + "2026. dec. 1. Laci <x@example.com> ezt írta:\n> titkos idézet";
                _office.Gmail.Sent.Add((LetterText.Write("bela@example.com", "x@example.com", "Re: x", _text, null, null), null));
            }
            _office.Claude.VeronikaScript.Enqueue(FakeClaude.Says("- Szia, keresztnév!\n- Rövid mondatok."));
            Assert.Null(await _client.LearnFromMail());
            Assert.Equal(Texts.StyleUnderWay, await _client.LearnFromMail());
            await Office.Until(() => _office.Work.Get(1)!.Status == WorkStatus.InOffice, "guide");
            string _asked = _office.Claude.Requests.Last()["messages"]!.ToJsonString(_readable);
            Assert.Contains("Szia Laci 3", _asked);
            Assert.Contains("[szám]", _asked);
            Assert.DoesNotContain("titkos", _asked);
            Assert.Null(_memory.GuideOf(Staff.Veronika));
            Assert.False(await _client.StartLetter(1));
            _office.Claude.VeronikaScript.Enqueue(FakeClaude.Says("- Szia, keresztnév!\n- Rövid mondatok, a végén Béla."));
            Assert.True(await _client.Answer(1, "A végére írd oda, hogy Béla"));
            await Office.Until(() => _office.Work.Get(1)!.Status == WorkStatus.InOffice, "guide again");
            Assert.Contains("Owner: A v", _office.Claude.Requests.Last()["messages"]!.ToJsonString());
            Assert.True(await _client.Accept(1));
            Assert.EndsWith("a végén Béla.", _memory.GuideOf(Staff.Veronika)!.Text);
            Assert.Empty(await _client.Registry(""));

            _memory.Add(_edit(MemoryLevel.LongTerm, "Laci címe x@example.com."), Staff.Szintia, false);
            for (int i = 0; i < 4; i++)
            {
                _office.Claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", new { kind = "letter", text = "Tisztelt Uram!\n\n[nap] megfelel.", to = "x@example.com", subject = "Időpont" }));
                _office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
                if (i == 3) _office.Claude.VeronikaScript.Enqueue(FakeClaude.Says("- Szia!\n- Soha nincs Tisztelt Uram."));
                await _client.Request(new OwnerRequest("k" + i, "Írjatok Lacinak", ""));
                await Office.Until(() => _office.Work.Open().Any(w => w.OfficeKind == OfficeItemKind.ApprovalRequest), "draft");
                long _id = _office.Work.Open().Single(w => w.OfficeKind == OfficeItemKind.ApprovalRequest).Id;
                string _body = i == 0 ? "Tisztelt Uram!\n\nPéntek megfelel." : $"Szia!\n\nA {i}. nap jó.";
                Assert.Null(await _client.SendLetter(_id, new LetterEdit("x@example.com", "Időpont", _body)));
                await Office.Until(() => _office.Work.Get(_id)!.Status == WorkStatus.Closed, "sent");
            }
            await Office.Until(() => _office.Work.Open().Any(w => w.SourceType == "guide" && w.Status == WorkStatus.InOffice), "better guide");
            _asked = _office.Claude.Requests.Last(r => r["system"]!.ToString().StartsWith("You are Veronika"))["messages"]!.ToJsonString(_readable);
            Assert.Contains("Improve the guide", _asked);
            Assert.Contains("Szia, keresztnév!", _asked);
            Assert.Equal(3, _asked.Split("<sent>").Length - 1);
            await _client.Accept(_office.Work.Open().Single(w => w.SourceType == "guide").Id);
            Assert.Contains("Soha nincs", _memory.GuideOf(Staff.Veronika)!.Text);
            await Task.Delay(700, TestContext.Current.CancellationToken);
            Assert.DoesNotContain(_office.Work.Open(), w => w.SourceType == "guide");
        }
    }

    [Fact]
    public async Task Balint_learns_from_a_folder()
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = _office.Client)
        {
            string _folder = Directory.CreateTempSubdirectory().FullName;
            try
            {
                Directory.CreateDirectory(Path.Combine(_folder, "src", "obj"));
                string _body = string.Concat(Enumerable.Repeat("//saját kód\n", 100));
                File.WriteAllText(Path.Combine(_folder, "src", "Jo.cs"), "class Jo {}\n" + _body);
                File.WriteAllText(Path.Combine(_folder, "src", "Titok.cs"), "string password = \"x\";\n" + _body);
                File.WriteAllText(Path.Combine(_folder, "src", "obj", "Gep.cs"), "class Gep {}\n" + _body);
                await _office.StartWorker();
                Assert.Equal(Texts.StyleNoFolder, await _client.LearnFromCode(_folder + "x"));
                _office.Claude.BalintScript.Enqueue(FakeClaude.Says("- Allman zárójelek."));
                Assert.Null(await _client.LearnFromCode(_folder));
                await Office.Until(() => _office.Work.Get(1)!.Status == WorkStatus.InOffice, "guide");
                string _asked = _office.Claude.Requests.Single()["messages"]!.ToJsonString();
                Assert.Contains("class Jo", _asked);
                Assert.DoesNotContain("class Gep", _asked);
                Assert.DoesNotContain("Titok", _asked);
                Assert.True(await _client.Accept(1));
                Assert.NotNull(new MemoryStore(_office.Db).GuideOf(Staff.Balint));
            }
            finally
            {
                Directory.Delete(_folder, true);
            }
        }
    }
}
