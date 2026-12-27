using System.Text;
using OwnCompany.Core;
using OwnCompany.Worker;
using OwnCompany.Worker.Agents;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Tests;

/// <summary>Zsuzsa and her books.</summary>
public class FinanceTests
{
    private static BillBook _bookOf(Office office) => new BillBook(office.Db, new OwnerTime(office.Options));
    private static BillEdit _edit(string partner, string number, decimal? amount, DateOnly? due)
        => new BillEdit(BillDirection.Payable, BillKind.Invoice, partner, number, amount, "HUF", null, due, "");

    [Fact]
    public async Task Invoice_goes_from_the_registry_into_the_books_with_what_the_pdf_says()
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = _office.Client)
        {
            _office.ConnectGmail(withCalendar: true);
            _office.Gmail.ReceiveRaw("a1", _letterWithPdf("Invoice SZ-2030/12, total 18 420 Ft, due 2030.01.20."));
            _office.Claude.BrigiScript.Enqueue(FakeClaude.Says("1 | invoice | 2030-01-20T12:00 | Számla."));
            _office.Claude.ZsuzsaScript.Enqueue(_saves("18400", "2030-01-20"));
            _office.Claude.ZsuzsaScript.Enqueue(_saves("18420", "2030-01-21"));
            _office.Claude.ZsuzsaScript.Enqueue(_saves("18420", "2030-01-20"));
            _office.Claude.ZsuzsaScript.Enqueue(FakeClaude.Says("kész"));
            await _office.StartRelay();
            await _office.StartWorker();
            BillBook _book = _bookOf(_office);
            await Office.Until(() => _office.Telegram.Sent.Any(t => t.Contains("fizetendő tételt")), "word about it");

            Bill _bill = _book.All().Single();
            Assert.Equal((18420m, new DateOnly(2030, 1, 20), BillState.Open, "Áram Kft."), (_bill.Amount!.Value, _bill.Due!.Value, _bill.State, _bill.Partner));
            Assert.StartsWith("B-", _bill.RegistryNo);
            string _said = _office.Claude.Requests.Last()["messages"]!.ToJsonString().Replace("\\u0027", "'");
            Assert.Contains("the amount 18400 isn't in there", _said);
            Assert.Contains("the date 2030-01-21 isn't in there", _said);
            Assert.DoesNotContain(_office.Work.Open(), w => w.Status == WorkStatus.InOffice);
            Assert.Equal(DocumentStatus.Closed, _registryOf(_office).Read(_bill.RegistryNo!)!.Entry.Status);
            Assert.Equal(2, _office.Work.Reminders(DateTime.MaxValue).Count);
            await Office.Until(() => _office.Gmail.Events.ContainsKey("bill1"), "calendar");

            Assert.True(await _client.MoveBill(1, new BillMove(BillState.Paid)));
            Assert.Empty(_office.Work.Reminders(DateTime.MaxValue));
            await Office.Until(() => _office.Gmail.Events["bill1"]["summary"]!.ToString().StartsWith("✓ Fizetni: Áram"), "tick in the calendar");
            Assert.Single(_office.Gmail.Events);
        }
    }

    [Fact]
    public async Task She_asks_and_the_answer_counts_as_a_source()
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = _office.Client)
        {
            _office.ConnectGmail();
            _office.Gmail.Receive("a1", "Pista <p@example.com>", "Számla", "Kérlek utald át a szokásosat.");
            _office.Claude.BrigiScript.Enqueue(FakeClaude.Says("1 | invoice | - | Számla."));
            _office.Claude.ZsuzsaScript.Enqueue(FakeClaude.Calls("ask_owner", new { question = "Mennyi a szokásos?" }));
            _office.Claude.ZsuzsaScript.Enqueue(FakeClaude.Says("ok"));
            _office.Claude.ZsuzsaScript.Enqueue(FakeClaude.Calls("bill_save", new { kind = "invoice", direction = "payable", partner = "Pista", amount = "25000" }));
            _office.Claude.ZsuzsaScript.Enqueue(FakeClaude.Says("ok"));
            await _office.StartWorker();
            await Office.Until(() => _office.Work.Open().Any(w => w.Status == WorkStatus.InOffice), "question");
            WorkItem _item = _office.Work.Open().Single();
            Assert.Equal("Mennyi a szokásos?", (await _client.Details(_item.Id))!.Notes.Last().Text);
            Assert.True(await _client.Answer(_item.Id, "25 000 Ft"));
            await Office.Until(() => _bookOf(_office).All().Count == 1, "the bill");
            await Office.Until(() => _office.Work.Get(_item.Id)!.Status == WorkStatus.Closed, "the end");
        }
    }

    [Fact]
    public async Task Sorting_it_again_brings_it_to_her_and_takes_it_away()
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = _office.Client)
        {
            _office.ConnectGmail();
            _office.Gmail.Receive("a1", "Áram <a@example.com>", "Értesítő", "5000 Ft");
            _office.Claude.BrigiScript.Enqueue(FakeClaude.Says("1 | reply | - | Értesítő."));
            _office.Claude.ZsuzsaScript.Enqueue(FakeClaude.Never);
            await _office.StartWorker();
            await Office.Until(() => _office.Work.Open().Any(w => w.Status == WorkStatus.InOffice), "letter");
            await _client.SetLetterKind(1, LetterKind.Invoice);
            await Office.Until(() => _office.Work.Open().Any(w => w.SourceType == Zsuzsa.Source && w.Status == WorkStatus.InProgress), "Zsuzsa has it");
            Assert.DoesNotContain(_office.Work.Open(), w => w.Status == WorkStatus.InOffice);
            await _client.SetLetterKind(1, LetterKind.Task);
            Assert.DoesNotContain(_office.Work.Open(), w => w.SourceType == Zsuzsa.Source);
        }
    }

    [Fact]
    public async Task Adam_asks_her_and_gets_the_totals_of_the_program()
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = _office.Client)
        {
            BillBook _book = _bookOf(_office);
            _book.Add(_edit("Áram", "1", 18420, new DateOnly(2030, 1, 20)), BillState.Open, null);
            _book.Add(_edit("Víz", "2", 4580, null), BillState.Open, null);
            _office.Claude.AdamScript.Enqueue(FakeClaude.Calls("work_assign", new { assignee = "zsuzsa", title = "Mennyi van nyitva", details = "Add össze. Az Áram ki van fizetve, 1." }));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
            _office.Claude.ZsuzsaScript.Enqueue(FakeClaude.Calls("bills_list", new { }));
            _office.Claude.ZsuzsaScript.Enqueue(FakeClaude.Calls("bill_paid", new { id = "#1" }));
            _office.Claude.ZsuzsaScript.Enqueue(FakeClaude.Says("Összesen 23 000 Ft."));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Never);
            await _office.StartWorker();
            await _client.Request(new OwnerRequest("k", "Mennyi van nyitva?", ""));
            await Office.Until(() => _book.Get(1)!.State == BillState.Paid, "paid");
            Assert.Contains(_office.Claude.Requests, r => r["messages"]!.ToJsonString().Contains("Total payable: 23"));
        }
    }

    [Fact]
    public async Task Same_bill_gets_in_once_and_the_owner_can_write_in_one()
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = _office.Client)
        {
            BillBook _book = _bookOf(_office);
            Assert.True(_book.Add(_edit("Áram Kft.", "SZ-2026/12", 18420, null), BillState.Open, null).isNew);
            Assert.False(_book.Add(_edit("ÁRAM Zrt.", "sz 2026 12", 18420, null), BillState.Open, null).isNew);
            Assert.False(_book.Add(_edit("Áram Kft.", "SZ-2026/12", 1, null), BillState.Open, null).isNew);
            Assert.True(_book.Add(_edit("Víz", "SZ-2026/12", 99, null), BillState.Open, null).isNew);

            await _office.StartWorker();
            Assert.Equal("Ez már szerepel a könyvben: Víz.", await _client.SaveBill(null, _edit("Víz", "SZ-2026/12", 99, null)));
            Assert.NotNull(await _client.SaveBill(null, _edit("Gáz", "", null, null)));
            Assert.Null(await _client.SaveBill(null, _edit("ÁFA november", "", null, new DateOnly(2030, 12, 20)) with { Kind = BillKind.Tax }));
            Assert.Equal(2, _office.Work.Reminders(DateTime.MaxValue).Count);
            Assert.Null(await _client.SaveBill(3, _edit("ÁFA november", "", 12000, null) with { Kind = BillKind.Tax }));
            Assert.Empty(_office.Work.Reminders(DateTime.MaxValue));
            Assert.Equal(12000m, (await _client.Bills()).Single(b => b.Id == 3).Amount);
            Assert.True(await _client.MoveBill(1, new BillMove(BillState.Cancelled)));
            Assert.True(_book.Add(_edit("Áram Kft.", "SZ-2026/12", 18420, null), BillState.Open, null).isNew);
        }
    }

    [Fact]
    public async Task Open_bills_can_be_asked_on_Telegram_without_Claude()
    {
        await using (Office _office = new Office())
        {
            _bookOf(_office).Add(_edit("Áram", "1", 18420, new DateOnly(2020, 1, 20)), BillState.Open, null);
            await _office.StartRelay();
            await _office.StartWorker();
            _office.Telegram.Write(Office.Owner, "/szamlak");
            await Office.Until(() => _office.Telegram.Sent.Any(t => t.StartsWith("Fizetendő:\n• Áram (1)") && t.EndsWith("2020.01.20. (lejárt)")), "/szamlak");
            Assert.Empty(_office.Claude.Requests);
        }
    }

    [Theory]
    [InlineData("Összesen: 18 420 Ft", 18420)]
    [InlineData("Összesen: 18.420,- Ft", 18420)]
    [InlineData("Total 1,234.50 USD", 1234.5)]
    [InlineData("1.234.567,89 EUR", 1234567.89)]
    [InlineData("12,5 EUR", 12.5)]
    [InlineData("18420 Ft", 18420)]
    public void Amounts_are_found_however_they_are_written(string text, double amount) => Assert.Contains((decimal)amount, Zsuzsa.AmountsIn(text));

    [Fact]
    public void Part_of_a_number_is_not_an_amount()
    {
        Assert.DoesNotContain(420m, Zsuzsa.AmountsIn("18 420 Ft"));
        Assert.DoesNotContain(1842m, Zsuzsa.AmountsIn("18420 Ft"));
    }

    [Theory]
    [InlineData("2026. január 5.", true)]
    [InlineData("2026.01.05", true)]
    [InlineData("05/01/2026", true)]
    [InlineData("January 5, 2026", true)]
    [InlineData("5 Jan 2026", true)]
    [InlineData("20260105", true)]
    [InlineData("2026.01.15", false)]
    [InlineData("január 5.", false)]
    public void Dates_are_found_however_they_are_written(string text, bool isThere) => Assert.Equal(isThere, Zsuzsa.HasDate(text, new DateOnly(2026, 1, 5)));

    private static Registry _registryOf(Office office) => new Registry(office.Db, new OwnerTime(office.Options), office.Options);

    private static string _letterWithPdf(string text)
    {
        UglyToad.PdfPig.Writer.PdfDocumentBuilder _builder = new UglyToad.PdfPig.Writer.PdfDocumentBuilder();
        UglyToad.PdfPig.Writer.PdfDocumentBuilder.AddedFont _font = _builder.AddStandard14Font(UglyToad.PdfPig.Fonts.Standard14Fonts.Standard14Font.Helvetica);
        _builder.AddPage(UglyToad.PdfPig.Content.PageSize.A4).AddText(text, 12, new UglyToad.PdfPig.Core.PdfPoint(50, 700), _font);
        string _pdf = Convert.ToBase64String(_builder.Build(), Base64FormattingOptions.InsertLineBreaks);
        return "From: Aram <szamla@example.com>\r\nTo: bela@example.com\r\nSubject: Szamla\r\n"
            + "MIME-Version: 1.0\r\nContent-Type: multipart/mixed; boundary=b\r\n\r\n"
            + "--b\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nMellékelve.\r\n"
            + "--b\r\nContent-Type: application/pdf; name=\"szamla.pdf\"\r\nContent-Disposition: attachment; filename=\"szamla.pdf\"\r\n"
            + "Content-Transfer-Encoding: base64\r\n\r\n" + _pdf + "\r\n--b--\r\n";
    }

    private static string _saves(string amount, string due) => FakeClaude.Calls("bill_save",
        new { kind = "invoice", direction = "payable", partner = "Áram Kft.", number = "SZ-2030/12", amount, due });
}
