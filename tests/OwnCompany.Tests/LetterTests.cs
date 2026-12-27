using System.Text;
using MimeKit;
using OwnCompany.Core;
using OwnCompany.Worker;
using OwnCompany.Worker.Mail;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Tests;

/// <summary>The gate: what goes out, and above all what doesn't.</summary>
public class LetterTests
{
    private static string _no(string letter, int n) => $"{letter}-{new OwnerTime(new WorkerOptions()).ToLocal(DateTime.UtcNow).Year}/{n:0000}";

    /// <summary>All the way to the archive copy. In the end the same letter is opened again, and gets a second answer.</summary>
    [Fact]
    public async Task Draft_goes_out_only_after_approval_and_as_it_was_approved()
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = _office.Client)
        {
            WorkItem _item = await _draft(_office, _client);
            OutgoingLetter _letter = (await _client.Details(_item.Id))!.Letter!;
            Assert.Equal(("valasz@example.com", "Re: Bemutató", _no("B", 1)), (_letter.To, _letter.Subject, _letter.AnswerTo));
            Assert.Equal(("Kedves Éva!\n\n[dátum] jó lesz.\n\nBéla", "a dátum"), (_letter.Body, _letter.Missing));
            await Task.Delay(700, TestContext.Current.CancellationToken);
            Assert.Empty(_office.Gmail.Sent);
            Assert.Equal(DateTime.UtcNow.AddHours(72), _office.Work.Reminders(DateTime.MaxValue).Single().DueAt!.Value, TimeSpan.FromMinutes(1));

            Assert.Equal(Texts.BadRecipient, await _client.SendLetter(_item.Id, new LetterEdit("nem cím", "x", "y")));
            Assert.Equal(Texts.LetterEmpty, await _client.SendLetter(_item.Id, new LetterEdit("eva@example.com", "x", " ")));
            LetterEdit _final = new LetterEdit("Kiss Éva <eva@example.com>", "Re: Bemutató", "Kedves Éva!\n\nPéntek jó lesz, árvíztűrő.\n\nBéla");
            await Task.WhenAll(Enumerable.Range(0, 5).Select(i => _client.SendLetter(_item.Id, _final)));
            await Office.Until(() => _office.Work.Get(_item.Id)!.Status == WorkStatus.Closed, "sent");
            await Office.Until(() => _office.Telegram.Sent.Any(t => t.StartsWith("Elment a levél: Re: Bemutató")), "word about it");

            (byte[] _raw, string? _thread) = _office.Gmail.Sent.Single();
            MimeMessage _mail = MimeMessage.Load(new MemoryStream(_raw), TestContext.Current.CancellationToken);
            Assert.Equal(("ta1", "a1@example.com", "Re: Bemutató"), (_thread, _mail.InReplyTo, _mail.Subject));
            Assert.Equal(_final.Body, _mail.TextBody!.ReplaceLineEndings("\n").TrimEnd());
            Assert.Equal(("bela@example.com", "eva@example.com"), (_mail.From.Mailboxes.Single().Address, _mail.To.Mailboxes.Single().Address));

            RegistryEntry _out = (await _client.Registry("arvizturo")).Single();
            Assert.Equal((_no("K", 1), DocumentStatus.Closed, "Kiss Éva", "eva@example.com"), (_out.No, _out.Status, _out.Partner, _out.Address));
            await Office.Until(() => _client.Fetch(_out.Id).Result.Path is { } _path && File.ReadAllBytes(_path).SequenceEqual(_raw), "the copy of the mail");
            Assert.Equal(DocumentStatus.Closed, (await _client.Registry("", LetterKind.Reply)).Single().Status);
            Assert.Empty(_office.Work.Reminders(DateTime.MaxValue));
            List<string> _log = _office.Db.Query("SELECT Action FROM Audit WHERE WorkItemId=$id AND Action LIKE 'letter%' ORDER BY Id",
                r => r.GetString(0), ("$id", _item.Id));
            Assert.Equal(new[] { "letter_approved", "letter_sent" }, _log);

            await _client.ReopenDocument(1);
            Assert.True(await _client.StartLetter(_item.Id));
            Assert.Null(await _client.SendLetter(_item.Id, _final with { Body = "Még valami." }));
            await Office.Until(() => _office.Gmail.Sent.Count == 2, "second answer");
        }
    }

    [Theory]
    [InlineData("refuse", 0)]
    [InlineData("lose", 0)]
    [InlineData("swallow", 1)]
    public async Task Trouble_never_sends_it_twice(string trouble, int sent)
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = _office.Client)
        {
            WorkItem _item = await _draft(_office, _client);
            _office.Gmail.Trouble = trouble;
            LetterEdit _letter = new LetterEdit("eva@example.com", "Re: Bemutató", "Jó lesz.");
            Assert.Null(await _client.SendLetter(_item.Id, _letter));
            if (sent == 1)
            {
                await Office.Until(() => _office.Work.Get(_item.Id)!.Status == WorkStatus.Closed, "found among the sent ones");
                Assert.Single(_office.Gmail.Sent);
                return;
            }
            await Office.Until(() => _client.Details(_item.Id).Result!.Letter!.State == LetterState.Failed, "failure");
            Assert.Equal(trouble == "lose" ? Texts.LetterUnsure : string.Format(Texts.LetterRefused, 400), (await _client.Details(_item.Id))!.Letter!.Error);
            await Task.Delay(700, TestContext.Current.CancellationToken);
            Assert.Empty(_office.Gmail.Sent);

            _office.Gmail.Trouble = "";
            Assert.Null(await _client.SendLetter(_item.Id, _letter with { Body = "Mégis jó lesz." }));
            await Office.Until(() => _office.Work.Get(_item.Id)!.Status == WorkStatus.Closed, "second try");
            Assert.Single(_office.Gmail.Sent);
            RegistryEntry _out = (await _client.Registry("", null, DocumentType.Outgoing)).Single();
            Assert.Equal(_no("K", 1), _out.No);
            Assert.Equal("Mégis jó lesz.", (await _client.Document(_out.Id))!.Text);
        }
    }

    [Fact]
    public async Task Crash_while_sending_is_looked_into_and_an_approved_letter_is_sealed()
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = _office.Client)
        {
            WorkItem _item = await _draft(_office, _client);
            await _office.StopWorker();
            OwnerTime _time = new OwnerTime(_office.Options);
            LetterDesk _desk = new LetterDesk(_office.Db, new Registry(_office.Db, _time, _office.Options), new MandateStore(_office.Db, _time));
            LetterEdit _letter = new LetterEdit("eva@example.com", "Re: Bemutató", "Jó lesz.");
            Assert.True(_desk.Approve(_item.Id, _letter, "bela@example.com"));
            Assert.False(_desk.Approve(_item.Id, _letter, "bela@example.com"));
            Assert.False(_desk.Save(_item.Id, _letter with { To = "mas@example.com" }));
            Assert.ThrowsAny<Exception>(() => _office.Db.Exec("UPDATE Letters SET Body='más'"));
            Assert.False(_office.Work.Cancel(_item.Id));
            Assert.False(_office.Work.Answer(_item.Id, "mégse"));
            byte[] _raw = LetterText.Write("bela@example.com", _letter.To, _letter.Subject, _letter.Body, null, null);
            Assert.True(_desk.SetSending(_desk.In(LetterState.Approved).Single().Id, _raw));
            _office.Gmail.Sent.Add((_raw, null));

            await _office.StartWorker();
            await Office.Until(() => _office.Work.Get(_item.Id)!.Status == WorkStatus.Closed, "found");
            Assert.Single(_office.Gmail.Sent);
        }
    }

    [Fact]
    public async Task Without_permission_nothing_goes_out_and_a_dropped_one_is_closed()
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = _office.Client)
        {
            WorkItem _item = await _draft(_office, _client, false);
            LetterEdit _letter = new LetterEdit("eva@example.com", "Re: Bemutató", "Jó lesz.");
            Assert.Equal(Texts.CantSend, await _client.SendLetter(_item.Id, _letter));
            Assert.True(await _client.SaveLetter(_item.Id, _letter));
            Assert.Equal("Jó lesz.", (await _client.Details(_item.Id))!.Letter!.Body);
            Assert.True(await _client.Accept(_item.Id));
            Assert.Empty(await _client.Registry("", null, DocumentType.Outgoing));
            Assert.Empty(_office.Gmail.Sent);
            Assert.Empty(_office.Work.Reminders(DateTime.MaxValue));
        }
    }

    [Fact]
    public async Task Address_nobody_gave_is_refused_and_the_owners_changes_go_back_to_the_team()
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = _office.Client)
        {
            _office.ConnectGmail(false, true);
            _office.Claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", new { kind = "letter", text = "Szia!", to = "hamis@example.com", subject = "Ajánlat" }));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", new { kind = "letter", text = "Szia!", to = "peter@example.com", subject = "Ajánlat" }));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
            await _office.StartWorker();
            await _client.Request(new OwnerRequest("k", "Írjatok Péternek", "A címe Peter@example.com."));
            await Office.Until(() => _office.Work.Get(1)?.Status == WorkStatus.InOffice, "letter");
            Assert.Contains("nobody gave the address hamis@example.com", _office.Claude.Requests.ElementAt(1).ToJsonString());
            OutgoingLetter _letter = (await _client.Details(1))!.Letter!;
            Assert.Equal(("peter@example.com", "Ajánlat", null), (_letter.To, _letter.Subject, _letter.AnswerTo));

            await _client.SaveLetter(1, new LetterEdit("peter@example.com", "Tavaszi ajánlat", "Szia Péter!"));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", new { kind = "letter", text = "Szia Péter! Üdv" }));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
            await _client.Answer(1, "Kell a végére köszönés");
            await Office.Until(() => _office.Work.Get(1)!.Status == WorkStatus.InOffice, "corrected letter");
            Assert.Contains("Subject: Tavaszi ajánlat\n\nSzia Péter!", _office.Claude.Requests.Last()["messages"]![0]!["content"]!.ToString());
            _letter = (await _client.Details(1))!.Letter!;
            Assert.Equal(("peter@example.com", "Tavaszi ajánlat", "Szia Péter! Üdv"), (_letter.To, _letter.Subject, _letter.Body));
        }
    }

    [Theory]
    [InlineData("a@example.com, Béla <b@example.com>", 2)]
    [InlineData("a@example.com; b@example.com", 2)]
    [InlineData("a@example.com\r\nBcc: b@example.com", 0)]
    [InlineData("a@example", 0)]
    [InlineData("csapat: a@example.com;", 0)]
    [InlineData("", 0)]
    public void Recipients_are_real_addresses(string to, int count) => Assert.Equal(count, LetterText.Recipients(to)?.Count ?? 0);

    [Theory]
    [InlineData("Szia!\n\nHiányzik: a dátum", "Szia!", "a dátum")]
    [InlineData("Szia!\n\n**Hiányzik:**\n- dátum\n- ár\n", "Szia!", "- dátum\n- ár")]
    [InlineData("**Tárgy:** Két polc\n\nSzia!\n\nTárgy: ez marad", "Szia!\n\nTárgy: ez marad", "")]
    [InlineData("Nekem nagyon hiányzik: te.\nBéla", "Nekem nagyon hiányzik: te.\nBéla", "")]
    public void Gaps_dont_stay_in_the_letter(string text, string body, string missing) => Assert.Equal((body, missing), LetterText.Split(text));

    /// <summary>Éva's letter came, the owner asked for a draft, and it's on the desk.</summary>
    private static async Task<WorkItem> _draft(Office office, CompanyClient client, bool canSend = true)
    {
        office.ConnectGmail(false, canSend);
        office.Gmail.ReceiveRaw("a1", "From: Éva <eva@example.com>\r\nReply-To: valasz@example.com\r\nTo: bela@example.com\r\nSubject: Bemutató\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nMikor lenne jó?");
        office.Claude.BrigiScript.Enqueue(FakeClaude.Says("1 | reply | - | Időpontot kér."));
        office.Claude.AdamScript.Enqueue(FakeClaude.Calls("work_assign", new { assignee = "veronika", title = "Válasz", details = "Írd meg" }));
        office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
        office.Claude.VeronikaScript.Enqueue(FakeClaude.Says("Kedves Éva!\n\n[dátum] jó lesz.\n\nBéla\n\nHiányzik: a dátum"));
        await office.StartRelay();
        await office.StartWorker();
        await Office.Until(() => office.Work.Open().Any(w => w.Title == "Levél: Bemutató"), "letter");
        WorkItem _item = office.Work.Open().Single(w => w.Title == "Levél: Bemutató");
        office.Claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", new { kind = "letter", result_of = (_item.Id + 1).ToString() }));
        office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
        await client.Answer(_item.Id, "Írjátok meg");
        await Office.Until(() => office.Work.Get(_item.Id)!.OfficeKind == OfficeItemKind.ApprovalRequest, "draft");
        return office.Work.Get(_item.Id)!;
    }
}
