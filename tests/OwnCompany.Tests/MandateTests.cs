using Microsoft.Data.Sqlite;
using OwnCompany.Core;
using OwnCompany.Worker;
using OwnCompany.Worker.Mail;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Tests;

/// <summary>What Szintia may send by the owner's mandate, and everything she may not.</summary>
public class MandateTests
{
    private static readonly MandateEdit _toEva = new MandateEdit(MandateScope.Replies, "Eva@example.com", 5, 7);

    [Fact]
    public async Task Reply_goes_out_by_the_mandate_and_is_shown_afterwards()
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = await _start(_office))
        {
            Assert.Null(await _client.GiveMandate(_toEva));
            WorkItem _item = await _reply(_office, _client, "a1", "eva@example.com", "Kedves Éva! Pénteken jó.");
            await Office.Until(() => _office.Work.Get(_item.Id)!.Status == WorkStatus.Closed, "sent by itself");
            Assert.Single(_office.Gmail.Sent);

            WorkItem _seen = _office.Work.Open().Single();
            Assert.Equal(("mandate", WorkStatus.InOffice, OfficeItemKind.Notice), (_seen.SourceType, _seen.Status, _seen.OfficeKind));
            Assert.Contains("Címzett: eva@example.com\nTárgy: Re: Bemutató\n\nKedves Éva! Pénteken jó.", _office.Work.Notes(_seen.Id).Single().Text);
            Assert.Equal(1, (await _client.Setup(false)).Mandate!.SentToday);
            await Office.Until(() => _office.Telegram.Sent.Any(t => t.StartsWith("A megbízásod alapján elküldtem")), "word about it");
            Assert.DoesNotContain(_office.Telegram.Sent, t => t.Contains("jóváhagyási kérés"));
            Assert.Contains("mandate #1", _office.Db.Query("SELECT Detail FROM Audit WHERE Action='letter_sent'", r => r.GetString(0)).Single());
            Assert.True(await _client.Accept(_seen.Id));
            Assert.Single(await _client.Registry("", null, DocumentType.Outgoing));
        }
    }

    /// <summary>The last case goes on: the owner's own yes works like always, and after a correction they get to see it again.</summary>
    [Theory]
    [InlineData("mas@example.com", "", "Jó lesz.", false, Texts.HeldPartner)]
    [InlineData("eva@example.com", "\r\nReply-To: csalo@example.com", "Jó lesz.", false, Texts.HeldOtherAddress)]
    [InlineData("eva@example.com", "", "Jó lesz [dátum].", false, Texts.HeldGaps)]
    [InlineData("eva@example.com", "", "Jó lesz.\n\nHiányzik: az ár", false, Texts.HeldGaps)]
    [InlineData("eva@example.com", "", "A számlaszámom 12345678-12345678.", false, Texts.HeldSecret)]
    [InlineData("eva@example.com", "", "Jó lesz.", true, Texts.HeldByAdam)]
    public async Task What_doesnt_fit_waits_for_the_owner(string from, string header, string text, bool showFirst, string reason)
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = await _start(_office))
        {
            Assert.Null(await _client.GiveMandate(_toEva));
            WorkItem _item = await _reply(_office, _client, "a1", from + header, text, showFirst);
            OutgoingLetter _letter = (await _client.Details(_item.Id))!.Letter!;
            Assert.Equal((LetterState.Draft, reason), (_letter.State, _letter.Held));
            await Task.Delay(700, TestContext.Current.CancellationToken);
            Assert.Empty(_office.Gmail.Sent);

            if (reason != Texts.HeldByAdam) return;
            _post(_office, "Javítva.");
            await _client.Answer(_item.Id, "Rövidebben");
            await Office.Until(() => _client.Details(_item.Id).Result!.Letter?.Body == "Javítva.", "correction");
            Assert.Equal(Texts.HeldSeen, (await _client.Details(_item.Id))!.Letter!.Held);
            Assert.Null(await _client.SendLetter(_item.Id, new LetterEdit("eva@example.com", "Re: Bemutató", "Javítva.")));
            await Office.Until(() => _office.Gmail.Sent.Count == 1, "sent by the owner");
            Assert.Equal(0, (await _client.Setup(false)).Mandate!.SentToday);
        }
    }

    [Fact]
    public async Task Without_names_only_those_count_the_owner_wrote_to_and_the_daily_limit_holds()
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = await _start(_office))
        {
            Assert.Null(await _client.GiveMandate(new MandateEdit(MandateScope.Replies, "", 1, 7)));
            WorkItem _first = await _reply(_office, _client, "a1", "eva@example.com", "Egy.");
            Assert.Equal(Texts.HeldPartner, (await _client.Details(_first.Id))!.Letter!.Held);
            Assert.Null(await _client.SendLetter(_first.Id, new LetterEdit("Éva <eva@example.com>, vele@example.com", "Re: Bemutató", "Egy.")));
            await Office.Until(() => _office.Gmail.Sent.Count == 1, "the owner's letter");
            await Office.Until(() => _office.Work.Get(_first.Id)!.Status == WorkStatus.Closed, "closed");

            await _reply(_office, _client, "a2", "eva@example.com", "Kettő.");
            await Office.Until(() => _office.Gmail.Sent.Count == 2, "by the mandate");
            WorkItem _third = await _reply(_office, _client, "a3", "eva@example.com", "Három.");
            Assert.Equal(Texts.HeldLimit, (await _client.Details(_third.Id))!.Letter!.Held);
            Assert.Equal(2, _office.Gmail.Sent.Count);
        }
    }

    [Fact]
    public async Task New_letters_need_the_wider_kind()
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = await _start(_office))
        {
            Assert.Null(await _client.GiveMandate(_toEva));
            await _write("1");
            await Office.Until(() => _office.Work.Get(1)!.Status == WorkStatus.InOffice, "letter");
            Assert.Equal(Texts.HeldNotReply, (await _client.Details(1))!.Letter!.Held);
            Assert.Null(await _client.GiveMandate(_toEva with { Scope = MandateScope.Letters }));
            await _write("2");
            await Office.Until(() => _office.Gmail.Sent.Count == 1, "new letter");

            async Task _write(string key)
            {
                _office.Claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", new { kind = "letter", text = "Szia!", to = "eva@example.com", subject = "Ajánlat" }));
                _office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
                await _client.Request(new OwnerRequest(key, "Írj Évának", "eva@example.com"));
            }
        }
    }

    /// <summary>In the second half a letter is approved by the mandate, and that ends before the gate gets there.</summary>
    [Fact]
    public async Task Revoked_mandate_stops_what_is_on_its_way_and_trouble_never_sends_twice()
    {
        await using (Office _office = new Office())
        {
            CompanyClient _client = await _start(_office);
            Assert.Null(await _client.GiveMandate(_toEva));
            _office.Gmail.Trouble = "lose";
            WorkItem _item = await _reply(_office, _client, "a1", "eva@example.com", "Jó lesz.");
            await Office.Until(() => _client.Details(_item.Id).Result!.Letter?.State == LetterState.Failed, "failure");
            _office.Gmail.Trouble = "";
            _post(_office, "Jó lesz.");
            await _client.Answer(_item.Id, "Próbáljátok újra");
            await Office.Until(() => _client.Details(_item.Id).Result is { Letter.State: LetterState.Draft, Item.Status: WorkStatus.InOffice }, "draft again");
            await Task.Delay(700, TestContext.Current.CancellationToken);
            Assert.Empty(_office.Gmail.Sent);
            await _office.StopWorker();
            _client.Dispose();

            MandateStore _mandates = _storeOf(_office);
            LetterDesk _desk = new LetterDesk(_office.Db, new Registry(_office.Db, new OwnerTime(_office.Options), _office.Options), _mandates);
            _mandates.Give(_toEva with { Scope = MandateScope.Letters });
            WorkItem _new = _office.Work.Add(new NewWork("Levél Évának", "eva@example.com", "office", "x") { Assignee = Staff.Adam });
            Assert.Equal(_new.Id, _office.Work.TakeNext(Staff.Adam)!.Id);
            Assert.True(_desk.Post(_new, "Szia!", "eva@example.com", "Üdv", null, "bela@example.com"));
            ApprovedLetter _letter = _desk.In(LetterState.Approved).Single();
            Assert.True(_desk.IsAllowed(_letter));
            Assert.ThrowsAny<SqliteException>(() => _office.Db.Exec("UPDATE Letters SET MandateId=NULL WHERE State='Approved'"));
            Assert.True(_mandates.Revoke());
            Assert.False(_mandates.Revoke());
            Assert.False(_desk.IsAllowed(_letter));
            Assert.ThrowsAny<SqliteException>(() => _desk.SetSending(_letter.Id, new byte[1]));

            await _office.StartWorker();
            using (CompanyClient _again = _office.Client)
            {
                await Office.Until(() => _again.Details(_new.Id).Result!.Letter?.State == LetterState.Failed, "held back");
                Assert.Equal(Texts.MandateEnded, (await _again.Details(_new.Id))!.Letter!.Error);
                Assert.Empty(_office.Gmail.Sent);
                Assert.Null(await _again.SendLetter(_new.Id, new LetterEdit("eva@example.com", "Üdv", "Szia!")));
                await Office.Until(() => _office.Gmail.Sent.Count == 1, "the owner's yes needs no mandate");
            }
        }
    }

    /// <summary>One that was written before the revoke doesn't count either, even if we got to it later.</summary>
    [Fact]
    public async Task Database_keeps_a_mandate_as_it_was_given()
    {
        await using (Office _office = new Office())
        {
            MandateStore _mandates = _storeOf(_office);
            Assert.Throws<MandateRefusedException>(() => _mandates.Give(_toEva with { Days = 31 }));
            Assert.Throws<MandateRefusedException>(() => _mandates.Give(_toEva with { Days = 0 }));
            Assert.Throws<MandateRefusedException>(() => _mandates.Give(_toEva with { DailyLimit = 21 }));
            Assert.Throws<MandateRefusedException>(() => _mandates.Give(_toEva with { Partners = "@example.com" }));
            Assert.Throws<MandateRefusedException>(() => _mandates.Give(_toEva with { Partners = "eva" }));
            Assert.Null(_mandates.Current);
            _mandates.Give(_toEva with { Partners = "a@example.com\nB@example.com, a@example.com" });
            Assert.Equal(new[] { "a@example.com", "b@example.com" }, _mandates.Current!.Partners);
            _mandates.Give(_toEva);
            Assert.Equal(1, _office.Db.Count("SELECT COUNT(*) FROM Mandates WHERE RevokedAt IS NULL"));
            string[] _tricks =
            {
                "UPDATE Mandates SET ExpiresAt='2099-01-01T00:00:00.000Z'",
                "UPDATE Mandates SET Partners=''",
                "UPDATE Mandates SET RevokedAt=NULL WHERE Id=1",
                "DELETE FROM Mandates",
                "INSERT INTO Mandates(Scope, Partners, DailyLimit, GivenAt, ExpiresAt, RevokedAt) VALUES('Letters', '', 1, '2026-01-01T00:00:00.000Z', '2027-01-01T00:00:00.000Z', 'x')",
            };
            foreach (string _sql in _tricks) Assert.Throws<SqliteException>(() => _office.Db.Exec(_sql));

            DateTime _sent = DateTime.UtcNow.AddMinutes(-5);
            _mandates.Revoke(DateTime.UtcNow.AddMinutes(-4));
            Assert.Throws<MandateRefusedException>(() => _mandates.Give(_toEva, _sent));
            Assert.NotNull(_mandates.Give(_toEva, DateTime.UtcNow.AddMinutes(-3)));
            Assert.Throws<MandateRefusedException>(() => _mandates.Give(_toEva with { Days = 1 }, DateTime.UtcNow.AddDays(-2)));
        }
    }

    [Fact]
    public async Task Telegram_gives_the_narrow_one_and_takes_it_back_even_while_szintia_is_busy()
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = await _start(_office))
        {
            await _say("/megbizas", "Most nincs megbízásom");
            await _say("/megbizas sok", "Megbízás adása");
            await _say("/megbízás 7 nap", "Megbízásod szerint válaszlevelet küldhetek");
            Mandate _given = (await _client.Setup(false)).Mandate!;
            Assert.Equal((MandateScope.Replies, 0, 5), (_given.Scope, _given.Partners.Count, _given.DailyLimit));
            Assert.Equal(DateTime.UtcNow.AddDays(7), _given.ExpiresAt, TimeSpan.FromMinutes(1));

            _office.Claude.Script.Enqueue(FakeClaude.Never);
            _office.Telegram.Write(Office.Owner, "Gondolkodj el ezen");
            await Office.Until(() => _office.Claude.Requests.Count == 1, "Szintia thinking");
            _office.Telegram.Write(Office.Owner, "/visszavon");
            await Office.Until(() => _client.Setup(false).Result.Mandate == null, "revoked at once");
            Assert.Contains("mandate_revoked", _office.Db.Query("SELECT Action FROM Audit", r => r.GetString(0)));

            async Task _say(string text, string answer)
            {
                _office.Telegram.Write(Office.Owner, text);
                await Office.Until(() => _office.Telegram.Sent.Any(t => t.StartsWith(answer)), answer);
            }
        }
    }

    [Fact]
    public async Task Szintia_takes_it_back_when_asked()
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = await _start(_office))
        {
            Assert.Null(await _client.GiveMandate(_toEva));
            _office.Claude.Script.Enqueue(FakeClaude.Calls("mandate_revoke", new { }));
            _office.Claude.Script.Enqueue(FakeClaude.Says("Visszavontam."));
            _office.Telegram.Write(Office.Owner, "Ne küldj többet magadtól levelet");
            await Office.Until(() => _office.Telegram.Sent.Contains("Visszavontam."), "answer");
            Assert.Null((await _client.Setup(false)).Mandate);
        }
    }

    private static MandateStore _storeOf(Office office) => new MandateStore(office.Db, new OwnerTime(office.Options));

    private static async Task<CompanyClient> _start(Office office)
    {
        office.ConnectGmail(false, true);
        await office.StartRelay();
        await office.StartWorker();
        return office.Client;
    }

    private static void _post(Office office, string text, bool showFirst = false)
    {
        office.Claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", showFirst ? new { kind = "letter", text, show_first = "yes" } : new { kind = "letter", text }));
        office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
    }

    /// <summary>A letter comes, the owner asks for an answer, and Ádám hands it in.</summary>
    private static async Task<WorkItem> _reply(Office office, CompanyClient client, string id, string from, string text, bool showFirst = false)
    {
        HashSet<long> _before = office.Work.Open().Select(w => w.Id).ToHashSet();
        office.Claude.BrigiScript.Enqueue(FakeClaude.Says($"{office.Db.Count("SELECT COALESCE(MAX(Id), 0) + 1 FROM Registry")} | reply | - | Időpontot kér."));
        office.Gmail.ReceiveRaw(id, $"From: {from}\r\nTo: bela@example.com\r\nSubject: Bemutató\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nMikor lenne jó? {id}");
        await client.CheckMail();
        await Office.Until(() => office.Work.Open().Any(w => !_before.Contains(w.Id) && w.Title == "Levél: Bemutató"), "letter");
        WorkItem _item = office.Work.Open().Single(w => !_before.Contains(w.Id) && w.Title == "Levél: Bemutató");
        _post(office, text, showFirst);
        await client.Answer(_item.Id, "Írjátok meg");
        await Office.Until(() => office.Work.Get(_item.Id)! is { OfficeKind: OfficeItemKind.ApprovalRequest } or { Status: WorkStatus.Closed }, "the answer");
        return _item;
    }
}
