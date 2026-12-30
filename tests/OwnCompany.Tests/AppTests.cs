using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OwnCompany.App.ViewModels;
using OwnCompany.App.Views;
using OwnCompany.Core;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Tests;

/// <summary>One Avalonia for all the tests.</summary>
public static class HeadlessApp
{
    public static readonly Lazy<HeadlessUnitTestSession> Session
        = new Lazy<HeadlessUnitTestSession>(() => HeadlessUnitTestSession.StartNew(typeof(HeadlessApp)));

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App.App>()
        .UseSkia().WithInterFont().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>The real window without a screen, clicked and typed into like the owner would. SCREENSHOTS=folder saves what it looked like.</summary>
public class AppTests
{
    [Fact]
    public Task Task_goes_from_the_window_to_the_office_and_gets_closed() => _run(async (office, window, main) =>
    {
        office.Claude.AdamScript.Enqueue(FakeClaude.Calls("work_assign", new { assignee = "veronika", title = "Meghívó", details = "Írd meg" }));
        office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
        office.Claude.VeronikaScript.Enqueue(FakeClaude.Says("Gyertek pénteken!"));
        office.Claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", new { kind = "result", text = "Gyertek pénteken!" }));
        office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));

        await office.StartWorker();
        await main.Refresh();
        Assert.Equal("Semmi nem vár rád.", main.Office.Statement);
        _click(window, "Új feladat");
        _type(window, "Mit kell megcsinálni?", "Koncertmeghívó");
        _click(window, "Átadom");
        await _until(main, () => main.Office.Statement == "1 dolog vár rád.", "result in the office");

        Assert.Equal("Koncertmeghívó", main.Office.Selected!.Title);
        await _until(main, () => main.Office.Notes.Count == 1, "notes");
        Assert.Equal("Gyertek pénteken!", main.Office.FileText);

        office.Claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", new { kind = "result", text = "Gyertek szombaton!" }));
        office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
        _type(window, "Mit javítsanak rajta?", "Mégis szombat");
        _click(window, "Visszaadom javításra");
        await _until(main, () => main.Office.FileText == "Gyertek szombaton!", "corrected result");

        _click(window, "Rendben, lezárom");
        await _until(main, () => main.Office.Statement == "Semmi nem vár rád.", "empty office");
        Assert.Equal(WorkStatus.Closed, office.Work.Get(1)!.Status);
    });

    [Fact]
    public Task File_goes_along_with_a_new_task() => _run(async (office, window, main) =>
    {
        office.Claude.AdamScript.Enqueue(FakeClaude.Never);
        await office.StartWorker();
        await main.Refresh();
        _click(window, "Új feladat");
        _type(window, "Mit kell megcsinálni?", "Foglaljátok össze a bérleti szerződést");
        main.NewFiles.Add(new PickedFile("bérleti szerződés.txt", () => Task.FromResult<Stream>(new MemoryStream(new byte[] { 97, 98 }))));
        main.NewFiles.Add(new PickedFile("mégse.txt", () => throw new FileNotFoundException("mégse.txt")));
        _shoot(window, "csatolas");
        _click(window, "Átadom");
        await _until(main, () => main.NewMessage.StartsWith("Nem tudtam megnyitni"), "a missing file");
        Assert.Equal((2, "Foglaljátok össze a bérleti szerződést"), (main.NewFiles.Count, main.NewTitle));
        Assert.Empty(office.Work.Open());

        _click(window, b => (b.CommandParameter as PickedFile)?.Name == "mégse.txt");
        _click(window, "Átadom");
        await _until(main, () => !main.IsWriting && main.Workspace.Lanes.Any(l => l.Cards.Count > 0), "the task");
        Assert.Empty(main.NewFiles);
        _click(window, "Munkaterület");
        _click(window, b => (b.CommandParameter as WorkCard)?.Item.Id == 1);
        await _until(main, () => main.Workspace.Attached.Contains("bérleti szerződés.txt"), "its file");
        _shoot(window, "csatolt-fajl");
    });

    [Fact]
    public Task Memory_can_be_read_and_edited() => _run(async (office, window, main) =>
    {
        Worker.Storage.MemoryStore _memory = new Worker.Storage.MemoryStore(office.Db);
        _memory.Add(new MemoryEdit(MemoryLevel.LongTerm, MemoryEntry.Global, MemoryKind.Fact, "Kiss Péter az asztalos, a polcokat ő csinálja."), Staff.Szintia, false);
        _memory.Add(new MemoryEdit(MemoryLevel.ShortTerm, Staff.Brigi, MemoryKind.Fact, "Januárban zárva a műhely."), Staff.Szintia, false);
        await office.StartWorker();
        await _until(main, () => !main.IsOffline && main.Office.Statement != "", "worker");
        _click(window, "Memória");
        await _until(main, () => main.Memory.Entries.Count == 2, "memories");
        _shoot(window, "memoria-ures");

        _click(window, "Új bejegyzés");
        main.Memory.Level = main.Memory.Levels[0];
        main.Memory.Text = "Árat ne írjatok levélbe.";
        _click(window, "Mentés");
        await _until(main, () => main.Memory.Entries.Count == 3 && !main.Memory.IsNew, "a rule");
        Assert.Equal((MemoryLevel.Core, MemoryKind.Rule), (main.Memory.Opened!.Level, main.Memory.Opened.Kind));
        main.Memory.Text = "Árat csak kérésre írjatok.";
        await _until(main, () => true, "refresh");
        Assert.Equal("Árat csak kérésre írjatok.", main.Memory.Text);
        _click(window, "Mentés");
        await _until(main, () => main.Memory.Older.Count == 1, "older version");
        _shoot(window, "memoria-szabaly");
        main.Memory.Text = "A jelszó: almafa";
        _click(window, "Mentés");
        await _until(main, () => main.Memory.Message.StartsWith("Ebben jelszó"), "refusal");
        Assert.Equal("A jelszó: almafa", main.Memory.Text);

        main.Memory.Search = "muhely";
        Assert.Single(main.Memory.Entries);
        main.Memory.Selected = main.Memory.Entries[0];
        _click(window, "Maradjon meg végleg");
        await _until(main, () => main.Memory.Opened?.Level == MemoryLevel.LongTerm, "kept");
        _click(window, "Elfelejtjük");
        _shoot(window, "memoria-torles");
        _click(window, "Igen");
        await _until(main, () => main.Memory.IsArchived, "forgotten");
        Assert.Empty(main.Memory.Entries);
        main.Memory.Shelf = main.Memory.Shelves.Last();
        Assert.Single(main.Memory.Entries);
        _click(window, "Visszahozom");
        await _until(main, () => !main.Memory.IsArchived, "back again");
        main.Memory.Search = "";
        main.Memory.Shelf = main.Memory.Shelves[0];
        _click(window, "Stílus tanulása");
        _shoot(window, "memoria-stilus");
        _click(window, "Tanuljon a leveleimből");
        await _until(main, () => main.Memory.Message.StartsWith("Ehhez a Gmail"), "needs mail");
    });

    [Fact]
    public Task Bills_can_be_seen_written_in_and_paid() => _run(async (office, window, main) =>
    {
        BillBook _book = new BillBook(office.Db, new Worker.OwnerTime(office.Options));
        BillEdit _power = new BillEdit(BillDirection.Payable, BillKind.Invoice, "Áramszolgáltató Zrt.", "SZ-2026/0118", 18420, "HUF",
            new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 15), "");
        BillEdit _web = _power with { Partner = "Webtárhely Kft.", Number = "W-99", Amount = 49.9m, Currency = "EUR", Due = new DateOnly(2099, 1, 8) };
        BillEdit _income = _power with { Direction = BillDirection.Receivable, Partner = "Kovács Bt.", Number = "2026-7", Amount = 250000, Due = new DateOnly(2099, 1, 20) };
        _book.Add(_power, BillState.Open, "B-2026/0012");
        _book.Add(_web, BillState.Open, null);
        _book.Add(_income, BillState.Open, null);
        await office.StartWorker();
        await _until(main, () => !main.IsOffline && main.Office.Statement != "", "worker");
        _click(window, "Pénzügy");
        await _until(main, () => main.Finance.Bills.Count == 2, "what's to be paid");
        Assert.Equal("2 tétel, ebből 1 lejárt.", main.Finance.Statement);
        _shoot(window, "penzugy-ures");

        main.Finance.Selected = main.Finance.Bills[0];
        _shoot(window, "penzugy");
        main.Finance.Note = "Részletre is lehet";
        await _until(main, () => true, "refresh");
        Assert.Equal("Részletre is lehet", main.Finance.Note);
        _click(window, "Mentés");
        await _until(main, () => _book.Get(1)!.Note == "Részletre is lehet", "saved");
        _click(window, "Kifizetve");
        await _until(main, () => main.Finance.Bills.Count == 1, "paid");
        Assert.Equal(BillState.Paid, _book.Get(1)!.State);

        _click(window, "Új tétel");
        main.Finance.Kind = main.Finance.Kinds[1];
        main.Finance.Partner = "ÁFA november";
        main.Finance.Amount = "ezer";
        _click(window, "Mentés");
        await _until(main, () => main.Finance.Message.StartsWith("Az összeget"), "bad amount");
        main.Finance.Amount = "120 000";
        main.Finance.Due = new DateTime(2099, 12, 20);
        _shoot(window, "penzugy-uj");
        _click(window, "Mentés");
        await _until(main, () => main.Finance.Opened?.Partner == "ÁFA november", "a new one");
        Bill _tax = main.Finance.Opened!;
        Assert.Equal((120000m, BillKind.Tax, new DateOnly(2099, 12, 20)), (_tax.Amount!.Value, _tax.Kind, _tax.Due!.Value));

        main.Finance.Shelf = main.Finance.Shelves[2];
        main.Finance.Selected = main.Finance.Bills.Single();
        _click(window, "Megnézem a dokumentumot");
        Assert.True(main.IsInRegistry);
        Assert.Equal("B-2026/0012", main.Registry.Search);
    });

    [Fact]
    public Task Project_is_added_and_its_code_taken_over() => _run(async (office, window, main) =>
    {
        string _repo = Path.Combine(office.Options.DataFolder, "webshop");
        Directory.CreateDirectory(_repo);
        File.WriteAllText(Path.Combine(_repo, "Price.cs"), "public class Price\n{\n    public decimal WithTax(decimal net) => net * 1.25m;\n}\n");
        Worker.Code.GitTool.Run(_repo, "init", "-q");
        Worker.Code.GitTool.Run(_repo, "add", ".");
        Worker.Code.GitTool.Run(_repo, "-c", "user.name=T", "-c", "user.email=t@example.com", "commit", "-q", "-m", "first");
        await office.StartWorker();
        await _until(main, () => !main.IsOffline && main.Office.Statement != "", "worker");
        _click(window, "Beállítások");
        await _until(main, () => main.Setup.HasProjects, "settings");
        main.Setup.OpenProject(_repo);
        window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.IsEffectivelyVisible).ScrollToEnd();
        _type(window, "Ellenőrző parancs, például dotnet test", "grep -q 1.27 Price.cs");
        _shoot(window, "projekt-uj");
        _click(window, "Mentem a projektet");
        await _until(main, () => main.Setup.Projects.Count == 1, "the project");
        _shoot(window, "projekt");

        office.Claude.AdamScript.Enqueue(FakeClaude.Calls("work_assign", new { assignee = "balint", title = "Áfakulcs javítása", details = "27 százalék", project = "webshop" }));
        office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
        office.Claude.BalintScript.Enqueue(FakeClaude.Calls("file_edit", new { path = "Price.cs", old_text = "1.25m", new_text = "1.27m" }));
        office.Claude.BalintScript.Enqueue(FakeClaude.Calls("file_write", new { path = "docs/terv/uzleti-terv.html", text = "<h1>Terv</h1>" }));
        office.Claude.BalintScript.Enqueue(FakeClaude.Calls("file_write", new { path = "docs/arak.csv", text = "a;1" }));
        if (OperatingSystem.IsMacOS()) office.Claude.BalintScript.Enqueue(FakeClaude.Calls("run_check", new { }));
        office.Claude.BalintScript.Enqueue(FakeClaude.Says("Az áfakulcs 25 helyett 27 százalék lett. Egyetlen sor változott."));
        office.Claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", new { kind = "result", text = "Kész", result_of = "2" }));
        office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
        office.Work.Add(new NewWork("Rossz az áfa a webshopban", "", "office", "1") { Assignee = Staff.Adam });
        _click(window, "Kezdjük Telegram nélkül");
        await _until(main, () => main.Office.HasCode, "code in the office");
        window.GetVisualDescendants().OfType<Expander>().Last(e => e.IsEffectivelyVisible).IsExpanded = true;
        _shoot(window, "kod");

        string _mine = Path.Combine(office.Options.DataFolder, "letoltes");
        Directory.CreateDirectory(_mine);
        _click(window, "Lezárom átvétel nélkül");
        await _until(main, () => main.Office.Message.StartsWith("Ezeket a fájlokat még nem töltötted le"), "warning");
        Assert.Equal(WorkStatus.InOffice, office.Work.Get(1)!.Status);
        Assert.Equal(new[] { "Price.cs", "docs/arak.csv", "docs/terv/uzleti-terv.html" }, main.Office.Files);
        for (int i = 0; i < 2; i++) await main.Office.Download(_mine, "docs/terv/uzleti-terv.html");
        Assert.Equal("Letöltve: uzleti-terv (2).html, ide: " + _mine, main.Office.Message);
        Assert.Equal(new[] { "uzleti-terv (2).html", "uzleti-terv.html" }, Directory.GetFiles(_mine).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        await main.Office.Download(_mine, null);
        Assert.Equal("<h1>Terv</h1>", File.ReadAllText(Path.Combine(_mine, "docs/terv/uzleti-terv.html")));
        Assert.Contains("1.27m", File.ReadAllText(Path.Combine(_mine, "Price.cs")));
        _shoot(window, "letoltes");
        _click(window, "Átveszem a kódot");
        _shoot(window, "kod-atvetel");
        _click(window, "Igen, átveszem");
        await _until(main, () => office.Work.Get(1)!.Status == WorkStatus.Closed, "taken over");
        Assert.Contains("1.27m", Worker.Code.GitTool.Run(_repo, "show", "feladat-1:Price.cs"));
    });

    /// <summary>Text that's only half written has to survive a refresh, and a look at something else.</summary>
    [Fact]
    public Task Letter_is_corrected_and_sent_from_the_office() => _run(async (office, window, main) =>
    {
        office.ConnectGmail(true, true);
        office.Gmail.Receive("a1", "Kiss Éva <eva@example.com>", "Bemutató a műhelyben", "Kedves Béla!\n\nSzívesen megnézném az új gépeket. Mikor lenne jó?\n\nÉva");
        office.Claude.BrigiScript.Enqueue(FakeClaude.Says("1 | reply | - | Időpontot kér a műhely megnézésére."));
        await office.StartWorker();
        await _until(main, () => main.Office.IsFreshMail, "letter");
        _click(window, "Megírom magam");
        await _until(main, () => main.Office.IsWriting, "empty sheet");
        Assert.Equal(("eva@example.com", "Re: Bemutató a műhelyben", ""), (main.Office.To, main.Office.Subject, main.Office.Body));

        office.Claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", new { kind = "letter", text = "Kedves Éva!\n\nGyere [nap] délután, négytől nyitva áll az ajtó.\n\nÜdv,\nBéla\n\nHiányzik: melyik nap jó" }));
        office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
        _type(window, "Mit javítsanak rajta?", "Mégis ti írjátok meg");
        _click(window, "Visszaadom javításra");
        await _until(main, () => main.Office.Body.Contains("[nap]"), "draft");
        Assert.StartsWith("Hiányzik: melyik nap jó", main.Office.LetterNote);
        Assert.Contains("[nap]", main.Office.SendQuestion);
        window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.IsEffectivelyVisible && s.Extent.Height > s.Viewport.Height).ScrollToEnd();
        _shoot(window, "level");

        main.Office.Body = "Kedves Éva!\n\nGyere pénteken!\n\nBéla";
        main.Office.To = "mas@example.com";
        office.Work.Add(new NewWork("Másik", "", "office", "x") { Status = WorkStatus.InOffice, Assignee = Staff.Adam });
        await _until(main, () => main.Office.Waiting.Count == 2, "another one");
        Assert.Equal("Kedves Éva!\n\nGyere pénteken!\n\nBéla", main.Office.Body);
        Assert.Contains("A címzett nem az, aki a levelet írta", main.Office.LetterNote);
        main.Office.Selected = main.Office.Waiting.Single(w => w.Title == "Másik");
        await _until(main, () => !main.Office.IsLetter, "the other one");
        main.Office.Selected = main.Office.Waiting.Single(w => w.Title != "Másik");
        await _until(main, () => main.Office.IsLetter, "back");
        Assert.Equal(("mas@example.com", "Kedves Éva!\n\nGyere pénteken!\n\nBéla"), (main.Office.To, main.Office.Body));

        main.Office.To = "eva@";
        _click(window, "Elküldöm");
        _shoot(window, "level-kuldes");
        _click(window, "Igen, elküldöm");
        await _until(main, () => main.Office.Message.StartsWith("A címzett nem jó"), "wrong address");
        Assert.Equal("eva@", main.Office.To);
        main.Office.To = "eva@example.com";
        office.Gmail.Trouble = "refuse";
        await main.Office.SendLetterCommand.ExecuteAsync(null);
        await _until(main, () => main.Office.LetterError != "", "refused");
        _shoot(window, "level-hiba");
        office.Gmail.Trouble = "";
        await main.Office.SendLetterCommand.ExecuteAsync(null);
        await _until(main, () => main.Office.Waiting.Count == 1, "sent");
        Assert.Contains("eva@example.com", System.Text.Encoding.UTF8.GetString(office.Gmail.Sent.Single().raw));
        _click(window, "Iktató");
        await _until(main, () => main.Registry.Documents.Count == 2, "both in the book");
        main.Registry.Selected = main.Registry.Documents.Single(d => d.Entry.Direction == DocumentDirection.Out);
        await _until(main, () => main.Registry.HasOpened, "the sent one");
        _shoot(window, "level-iktato");
        _click(window, "Beállítások");
        await _until(main, () => main.Setup.IsGmailReady, "setup");
        window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.IsEffectivelyVisible).ScrollToEnd();
        _shoot(window, "level-beallitas");
        await _until(main, () => !main.OpenSetupCommand.IsRunning, "last refresh");
    });

    [Fact]
    public Task Mandate_is_given_seen_and_revoked() => _run(async (office, window, main) =>
    {
        office.ConnectGmail(false, true);
        await office.StartWorker();
        await _until(main, () => !main.IsOffline && main.Office.Statement != "", "worker");
        _click(window, "Beállítások");
        await _until(main, () => main.Setup.CanGiveMandate, "settings");
        Expander _card = window.GetVisualDescendants().OfType<Expander>().Single(e => e.Header as string == "Megbízást adok");
        _card.IsExpanded = true;
        _type(window, "E-mail-címek vesszővel, például eva@example.com", "eva");
        window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "MandateButton").BringIntoView();
        _shoot(window, "megbizas-uj");
        await main.Setup.GiveMandateCommand.ExecuteAsync(null);
        Assert.Equal("Az egyik cím nem jó. Teljes e-mail-címeket adj meg, vesszővel elválasztva.", main.Setup.MandateError);
        main.Setup.MandatePartners = "eva@example.com";
        Assert.Contains("7 napig jóváhagyás nélkül küldhet válaszlevelet ezekre a címekre: eva@example.com", main.Setup.MandateQuestion);
        window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "MandateButton").BringIntoView();
        _click(window, "Megadom a megbízást");
        _shoot(window, "megbizas-kerdes");
        _click(window, "Igen, megadom");
        await _until(main, () => main.Setup.HasMandate && main.MandateLine != "", "mandate");
        _shoot(window, "megbizas-el");

        office.Claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", new { kind = "letter", text = "Szia Éva!", to = "eva@example.com", subject = "Ajánlat" }));
        office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
        using (CompanyClient _client = office.Client)
        {
            await _client.Request(new OwnerRequest("k", "Írj Évának", "eva@example.com"));
            await main.Setup.FinishCommand.ExecuteAsync(null);
            await _until(main, () => main.Office.LetterNote.Contains("nem küldte el a megbízásodból, mert a megbízás csak válaszlevélre szól"), "held letter");
            _shoot(window, "megbizas-iroda");
            await _client.GiveMandate(new MandateEdit(MandateScope.Letters, "eva@example.com", 5, 7));
            await _client.Cancel(1);
            office.Claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", new { kind = "letter", text = "Szia Éva!\n\nKüldöm az ajánlatot.", to = "eva@example.com", subject = "Ajánlat" }));
            office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
            await _client.Request(new OwnerRequest("k2", "Írj Évának", "eva@example.com"));
            await _until(main, () => main.Office.AcceptText == "Láttam, lezárom" && main.Office.Notes.Count == 1, "what was sent");
            _shoot(window, "megbizas-elkuldve");
            _click(window, "Visszavonom");
            await _until(main, () => main.MandateLine == "" && !main.Setup.RevokeMandateCommand.IsRunning, "revoked");
            Assert.Null((await _client.Setup(false)).Mandate);
        }
    });

    [Fact]
    public Task Workspace_filters_and_edits() => _run(async (office, window, main) =>
    {
        await office.StartWorker();
        await _fill(office, main);
        WorkspaceViewModel _space = main.Workspace;
        _shoot(window, "iroda");
        Expander _task = window.GetVisualDescendants().OfType<Expander>().Single(e => e.IsEffectivelyVisible);
        _task.IsExpanded = true;
        _shoot(window, "iroda-feladat");
        _click(window, "Új feladat");
        _shoot(window, "uj-feladat");
        _click(window, "Mégse");
        _click(window, "Munkaterület");
        Assert.False(main.IsInOffice);
        _shoot(window, "munkaterulet");

        Assert.Equal(7, _space.Desks.Count);
        Assert.Equal(new[] { 1, 2, 2, 2 }, _space.Lanes.Select(l => l.Cards.Count));
        Assert.All(_space.Desks, d => Assert.NotNull(d.Person.Face));
        _space.Search = "hírlevél";
        Assert.Equal("Januári hírlevél", _space.Lanes.SelectMany(l => l.Cards).Single().Title);
        _space.ClearFiltersCommand.Execute(null);
        _space.Status = _space.Statuses.Single(s => s.Value == WorkStatus.InProgress);
        Assert.Equal(new[] { "Karácsonyi nyitvatartás kiírása", "Szórólap a tavaszi akcióhoz" }, _space.Lanes.SelectMany(l => l.Cards).Select(c => c.Title).Order());
        _space.ClearFiltersCommand.Execute(null);

        _space.Colleague = _space.Colleagues.Single(c => c.Value == Staff.Veronika);
        Assert.Equal(Staff.Veronika, _space.Desks.Single(d => d.IsPicked).Who.Id);
        Assert.Equal(2, _space.Lanes.Sum(l => l.Cards.Count));
        _shoot(window, "munkaterulet-veronika");
        _space.ClearFiltersCommand.Execute(null);
        Assert.Equal(7, _space.Lanes.Sum(l => l.Cards.Count));

        WorkCard _card = _space.Lanes[3].Cards[0];
        await _space.SelectCommand.ExecuteAsync(_card);
        _shoot(window, "reszletek");
        _space.Start = "holnap";
        await _space.SaveCommand.ExecuteAsync(null);
        Assert.StartsWith("A dátumot így írd", _space.Message);
        _space.Start = "2027.03.01. 08:30";
        _space.Title = "Átnevezve";
        await _space.SaveCommand.ExecuteAsync(null);
        WorkItem _saved = office.Work.Get(_card.Item.Id)!;
        Assert.Equal(("Átnevezve", new DateTime(2027, 3, 1, 8, 30, 0)), (_saved.Title, _saved.StartAt!.Value.ToLocalTime()));

        await _space.CancelCommand.ExecuteAsync(null);
        Assert.Equal(WorkStatus.Rejected, office.Work.Get(_card.Item.Id)!.Status);
        Assert.Single(_space.Lanes[3].Cards);
        _space.WithFinished = true;
        await _until(main, () => _space.Lanes.Count == 5 && _space.Lanes[4].Cards.Count == 1, "finished ones");
        _shoot(window, "munkaterulet-lezartak");
        _space.WithFinished = false;

        Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
        _click(window, "Bezárás");
        _shoot(window, "munkaterulet-sotet");
        _click(window, "Iroda");
        Assert.True(main.IsInOffice);
        _shoot(window, "iroda-sotet");
        Application.Current.RequestedThemeVariant = ThemeVariant.Light;
        window.Width = 920;
        window.Height = 640;
        _shoot(window, "iroda-kicsi");
        main.IsInOffice = false;
        _shoot(window, "munkaterulet-kicsi");
    });

    [Fact]
    public Task First_start_leads_through_the_setup() => _run(async (office, window, main) =>
    {
        office.ForgetSetup();
        office.ClaudePlan = "none";
        await office.StartWorker();
        await main.Refresh();
        Assert.True(main.IsSettingUp);
        _shoot(window, "beallitas-1");
        _click(window, "Bejelentkezem a böngészőben");
        await _until(main, () => main.Setup.IsSigningIn, "browser");
        _shoot(window, "beallitas-2");
        await _until(main, () => main.Setup.IsClaudeReady, "signed in");
        _shoot(window, "beallitas-3");

        _type(window, "Bot token", "1:abcdefghijklmnopqrstuvwxyz0123456789refused");
        _click(window, "Bekötöm a botot");
        await _until(main, () => main.Setup.TelegramError != "", "refused token");
        _type(window, "Bot token", "1:abcdefghijklmnopqrstuvwxyz0123456789");
        _click(window, "Bekötöm a botot");
        await _until(main, () => main.Setup.PairCode != "", "code");
        _shoot(window, "beallitas-4");
        Assert.Equal("https://t.me/szintia_bot?start=" + main.Setup.PairCode, main.Setup.PairLink!.ToString());
        office.Telegram.Write(Office.Owner, "/start " + main.Setup.PairCode);
        await _until(main, () => main.Setup.IsBotReady, "paired");
        _shoot(window, "beallitas-5");
        window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.IsEffectivelyVisible).ScrollToEnd();
        _type(window, "A NAS IP-címe, például 192.168.1.10", "8.8.8.8");
        _type(window, "A megosztott mappa neve", "ceg");
        _type(window, "Felhasználónév", "iroda");
        _type(window, "Jelszó", "jelszo");
        _click(window, "Kapcsolat próbája");
        await _until(main, () => main.Setup.NasError != "", "refused address");
        _shoot(window, "nas");

        _click(window, "Kezdhetjük");
        await _until(main, () => main.IsWorking, "office");
        _shoot(window, "beallitas-utan");
        office.ClaudePlan = "none";
        _click(window, "Beállítások");
        await _until(main, () => main.Setup.CanSignIn, "signed out");
        Assert.NotEqual("", main.Warning);
        await _until(main, () => !main.OpenSetupCommand.IsRunning, "last refresh");
    });

    [Fact]
    public Task Shows_what_is_left_of_the_plan() => _run(async (office, window, main) =>
    {
        office.UsePlan(84, 37);
        office.Work.Add(new NewWork("Tavaszi szórólap", "", "office", "1") { Assignee = Staff.Adam });
        await office.StartWorker();
        await _until(main, () => main.Quota?.TightUntil != null && main.Workspace.Lanes[3].Cards.Count == 1, "postponed task");
        Assert.Equal(("5 óra 84%", "Hét 37%"), (main.FiveHourText, main.WeeklyText));
        _click(window, "Munkaterület");
        await main.Workspace.SelectCommand.ExecuteAsync(main.Workspace.Lanes[3].Cards[0]);
        _shoot(window, "keret");
        office.Claude.AdamScript.Enqueue(FakeClaude.Never);
        main.Workspace.IsUrgent = true;
        await main.Workspace.SaveCommand.ExecuteAsync(null);
        await _until(main, () => office.Work.Get(1)!.Status == WorkStatus.InProgress, "urgent task");
        main.Workspace.CloseDetailsCommand.Execute(null);
        _click(window, "Új feladat");
        window.Width = 920;
        _shoot(window, "keret-kicsi");
    });

    [Fact]
    public Task Task_can_be_changed_while_somebody_works_on_it() => _run(async (office, window, main) =>
    {
        office.Claude.AdamScript.Enqueue(FakeClaude.Calls("work_assign", new { assignee = "veronika", title = "Szórólap szövege", details = "Tavaszi akció" }));
        office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
        office.Claude.VeronikaScript.Enqueue(FakeClaude.Never);
        office.Work.Add(new NewWork("Szórólap a tavaszi akcióhoz", "Április elejére", "office", "1") { Assignee = Staff.Adam });
        await office.StartWorker();
        await _until(main, () => office.Work.Get(2)?.Status == WorkStatus.InProgress && main.Workspace.Lanes[1].Cards.Count == 2, "Veronika at work");
        _click(window, "Munkaterület");
        await main.Workspace.SelectCommand.ExecuteAsync(main.Workspace.Lanes[1].Cards[1]);
        await main.Workspace.SendChangeCommand.ExecuteAsync(null);
        Assert.Equal("Írd le, mi változott.", main.Workspace.Message);
        main.Workspace.Change = "Mégsem kell, írjatok helyette plakátot.";
        _shoot(window, "modositas");
        office.Claude.AdamScript.Enqueue(FakeClaude.Calls("work_stop", new { id = "2" }));
        office.Claude.AdamScript.Enqueue(FakeClaude.Calls("work_assign", new { assignee = "veronika", title = "Plakát szövege", details = "Tavaszi akció" }));
        office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
        office.Claude.VeronikaScript.Enqueue(FakeClaude.Never);
        _click(window, "Módosítás küldése");
        await _until(main, () => office.Work.Get(3)?.Status == WorkStatus.InProgress && main.Workspace.Lanes[1].Cards.Count == 2, "the new part");
        await _until(main, () => !main.Workspace.SendChangeCommand.IsRunning, "answer");
        Assert.Equal(("", WorkStatus.Rejected), (main.Workspace.Change, office.Work.Get(2)!.Status));
        _shoot(window, "modositas-kesz");
    });

    [Fact]
    public Task Owner_rewrites_a_colleague() => _run(async (office, window, main) =>
    {
        await office.StartWorker();
        await main.Refresh();
        _click(window, "Munkaterület");
        AgentWindow _file = _open(window, main, Staff.Veronika);
        AgentViewModel _agent = (AgentViewModel)_file.DataContext!;
        await _until(main, () => _agent.IsLoaded, "file");
        Assert.Equal(("Veronika", "claude-opus-5-6", "low"), (_agent.Name, _agent.Model!.Value, _agent.Effort!.Value));
        Assert.Contains("You get one task from Ádám", _agent.Rules);
        _agent.Effort = _agent.Efforts[4];
        _shoot(_file, "adatlap");
        Assert.StartsWith("Ezen a szinten", _agent.EffortHint);

        _agent.Name = "Ádám";
        _click(_file, "Mentés");
        await _until(main, () => _agent.Message == "Ilyen nevű munkatársad már van.", "taken name");
        _agent.TakePhoto(new MemoryStream(new byte[] { 1, 2, 3 }));
        Assert.StartsWith("Ezt a képet nem tudom", _agent.Message);

        _agent.Name = "Kata";
        _agent.Prompt = "Mindig rímben írj.";
        _agent.Model = _agent.Models.Single(m => m.Value == "claude-haiku-5-5");
        _agent.Effort = _agent.Efforts.Single(e => e.Value == "high");
        using (Stream _photo = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "sideways.jpg"))) _agent.TakePhoto(_photo);
        _file.GetVisualDescendants().OfType<Expander>().Single().IsExpanded = true;
        _shoot(_file, "adatlap-kesz");
        _click(_file, "Mentés");
        await _until(main, () => !_file.IsVisible && main.Workspace.Desks.Any(d => d.Name == "Kata"), "new name");
        Assert.Contains(main.Workspace.Colleagues, c => c.Name == "Kata");
        Assert.Equal(512, main.Workspace.Desks[3].Person.Face!.PixelSize.Width);
        _shoot(window, "atnevezve");

        office.Claude.AdamScript.Enqueue(FakeClaude.Calls("work_assign", new { assignee = "veronika", title = "Vers", details = "Írd meg", careful = "yes" }));
        office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
        office.Claude.Script.Enqueue(FakeClaude.Says("Kész vers."));
        office.Claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", new { kind = "result", result_of = "2" }));
        office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
        office.Work.Add(new NewWork("Vers", "", "office", "1") { Assignee = Staff.Adam });
        await _until(main, () => main.Office.Waiting.Count == 1, "poem");
        System.Text.Json.Nodes.JsonNode _run = office.Claude.Requests.Single(r => r["system"]!.ToString().StartsWith("You are Kata"));
        Assert.Contains("Mindig rímben írj.", _run["system"]!.ToString());
        Assert.Contains("you can't send or publish anything", _run["system"]!.ToString());
        Assert.Equal(("claude-haiku-5-5", "xhigh"), (_run["model"]!.ToString(), _run["effort"]!.ToString()));
        Assert.Contains("veronika (Kata)", office.Claude.Requests.First()["messages"]!.ToJsonString());

        await office.StopWorker();
        await office.StartWorker();
        _file = _open(window, main, Staff.Veronika);
        _agent = (AgentViewModel)_file.DataContext!;
        await _until(main, () => _agent.IsLoaded, "file after a restart");
        Assert.Equal(("Kata", "Mindig rímben írj.", "high", "1"), (_agent.Name, _agent.Prompt, _agent.Effort!.Value, _agent.Finished));
        _click(_file, "Visszaállítom az eredetit");
        _click(_file, "Az eredeti kép");
        _agent.Name = "Veronika";
        _click(_file, "Mentés");
        await _until(main, () => main.Workspace.Desks[3].Who is { Name: "Veronika", FaceVersion: 0 }, "the old Veronika");

        _file = _open(window, main, Staff.Lajos);
        await _until(main, () => ((AgentViewModel)_file.DataContext!).IsLoaded, "Lajos");
        Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
        _file.Width = 560;
        _shoot(_file, "adatlap-lajos-sotet");
        Application.Current.RequestedThemeVariant = ThemeVariant.Light;
        _click(_file, "Mégse");
        Assert.False(_file.IsVisible);
    });

    /// <summary>Ádám goes on the moment Veronika is done, so his script is there before the task is handed over.</summary>
    [Fact]
    public Task Letter_goes_from_the_mailbox_to_a_draft() => _run(async (office, window, main) =>
    {
        await office.StartWorker();
        await main.Refresh();
        _click(window, "Beállítások");
        await _until(main, () => main.Setup.IsClientMissing, "Gmail card");
        window.GetVisualDescendants().OfType<Expander>().Single(e => e.IsEffectivelyVisible).IsExpanded = true;
        Dispatcher.UIThread.RunJobs();
        window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.IsEffectivelyVisible).ScrollToEnd();
        _shoot(window, "gmail-1");
        await main.Setup.TakeGoogleClient(FakeGmail.ClientFile);
        await _until(main, () => main.Setup.CanOpenGmail, "client taken");
        _click(window, "Bejelentkezem a Google-fiókomba");
        await _until(main, () => main.Setup.GmailPage != null, "Google's page");
        _shoot(window, "gmail-2");

        office.Gmail.Receive("a1", "Nagy Éva <eva@example.com>", "Időpont a bemutatóra", "Kedves Béla!\n\nMelyik nap lenne jó a jövő héten a bemutatóra? Nekem a szerda délután vagy a péntek a legjobb, és kb. két órára lenne szükségünk.\n\nÜdv,\nÉva");
        office.Gmail.Receive("a2", "Áramszolgáltató <szamla@example.com>", "Januári számla", "A számla összege 18 420 Ft, a fizetési határidő 2027. január 20.");
        office.Gmail.Receive("a3", "Bolt <akcio@example.com>", "Téli kiárusítás", "Minden féláron!", "CATEGORY_PROMOTIONS");
        office.Claude.BrigiScript.Enqueue(FakeClaude.Says($"1 | reply | - | Időpontot kér a jövő heti bemutatóra, szerda délután vagy péntek jó neki.\n2 | task | 2027-01-20T12:00 | 18 420 Ft-os áramszámla, január 20-ig kell befizetni."));
        await office.Gmail.Approve(main.Setup.GmailPage!.ToString());
        await _until(main, () => main.Setup.IsGmailReady, "mailbox");
        window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.IsEffectivelyVisible).ScrollToEnd();
        _shoot(window, "gmail-3");
        _click(window, "Kezdjük Telegram nélkül");
        await _until(main, () => main.Office.Waiting.Count == 2 && main.Office.HasDocument, "letters in the office");
        _shoot(window, "iroda-level");

        Stream _contract = new MemoryStream("Bérleti szerződés, amely létrejött a felek között."u8.ToArray());
        await main.Registry.HandIn(new (string, Func<Task<Stream>>)[] { ("bérleti szerződés.txt", () => Task.FromResult(_contract)) });
        Assert.Contains("iktatva, a száma B-", main.Registry.Message);
        office.Claude.BrigiScript.Enqueue(FakeClaude.Says("3 | task | - | Bérleti szerződés, aláírásra vár."));
        await _until(main, () => main.Office.Waiting.Count == 3, "the file in the office");
        main.Office.Selected = main.Office.Waiting.Single(c => c.Title.StartsWith("Dokumentum"));
        await _until(main, () => main.Office.HasDocument && !main.Office.IsMail, "file shown");
        _shoot(window, "iroda-fajl");

        main.Office.Selected = main.Office.Waiting.Single(c => c.Title.Contains("Időpont"));
        await _until(main, () => main.Office.Document?.Subject == "Időpont a bemutatóra", "the right letter");
        long _task = main.Office.Selected.Item.Id;
        office.Claude.VeronikaScript.Enqueue(FakeClaude.Says("Kedves Éva!\n\nA szerda délután tökéletes.\n\nÜdv,\nBéla"));
        office.Claude.AdamScript.Enqueue(FakeClaude.Calls("work_assign", new { assignee = "veronika", title = "Válasz Évának", details = "Írj választ, a szerda jó" }));
        office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
        long _sub = office.Db.Count("SELECT MAX(Id) + 1 FROM WorkItems");
        office.Claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", new { kind = "result", result_of = _sub.ToString() }));
        office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
        _type(window, "Mit csináljanak vele, vagy mi legyen a válaszban?", "Szerda jó");
        _click(window, "Vázlatot kérek");
        await _until(main, () => office.Work.Subtasks(_task).Any(w => w.Status == WorkStatus.Closed), "draft");
        await _until(main, () => main.Office.Waiting.Any(c => c.Item.Id == _task && c.Item.OfficeKind == OfficeItemKind.Result), "draft in the office");
        main.Office.Selected = main.Office.Waiting.Single(c => c.Item.Id == _task);
        await _until(main, () => main.Office.IsResult && main.Office.FileText.Contains("tökéletes"), "draft shown");
        _shoot(window, "iroda-vazlat");

        _click(window, "Iktató");
        await _until(main, () => main.Registry.Documents.Count == 3, "registry");
        Assert.False(main.IsInOffice || main.IsInWorkspace);
        _shoot(window, "iktato-ures");
        main.Registry.Search = "idopont";
        await _until(main, () => main.Registry.Documents.Count == 1, "search without accents");
        main.Registry.Selected = main.Registry.Documents[0];
        await _until(main, () => main.Registry.HasOpened, "opened letter");
        main.Registry.Search = "";
        await _until(main, () => main.Registry.Documents.Count == 3, "all again");
        _shoot(window, "iktato");
        main.Registry.Type = main.Registry.Types.Single(t => t.Value.Item2 == DocumentType.File);
        await _until(main, () => main.Registry.Documents.Count == 1, "only files");
        main.Registry.Selected = main.Registry.Documents[0];
        await _until(main, () => main.Registry.Opened?.IsMail == false, "opened file");
        _shoot(window, "iktato-fajl");
        _type(window, "Mit csináljanak vele?", "Még gondolkodom");
        main.Registry.Type = main.Registry.Types[0];
        await _until(main, () => main.Registry.Documents.Count == 3, "longer list");
        Assert.Equal(("Még gondolkodom", false), (main.Registry.Task, main.Registry.Opened!.IsMail));
        _click(window, "Lezárom");
        await _until(main, () => main.Registry.CanReopen, "closed");
        main.Registry.Selected = main.Registry.Documents.Single(d => d.Subject.Contains("Időpont"));
        await _until(main, () => main.Registry.Opened?.IsMail == true, "the letter again");
        main.Registry.SortedAs = main.Registry.Sorts.Single(k => k.Value == LetterKind.Info);
        await _until(main, () => office.Work.Get(_task)!.Status == WorkStatus.Rejected, "taken off the desk");
        await _until(main, () => main.Registry.Documents.Count == 2 && !main.Registry.HasOpened, "taken out of the list");
        main.Registry.Selected = main.Registry.Documents[0];
        await _until(main, () => main.Registry.HasOpened, "the other letter");
        Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
        window.Width = 920;
        window.Height = 640;
        _shoot(window, "iktato-sotet-kicsi");
        Application.Current.RequestedThemeVariant = ThemeVariant.Light;

        main.Registry.Picked.Add(main.Registry.Documents[1]);
        Assert.Equal("2 irat törlése", main.Registry.RemoveText);
        main.Registry.Type = main.Registry.Types[1];
        await _until(main, () => main.Registry.Picked.Count == 2, "both still marked");
        _click(window, "2 irat törlése");
        _shoot(window, "iktato-torles");
        Assert.Contains("A kijelölt 2 irat végleg kikerül az iktatóból", main.Registry.RemoveQuestion);
        await main.Registry.RemoveCommand.ExecuteAsync(null);
        Assert.Equal("2 irat törölve.", main.Registry.Message);
        Assert.Empty(main.Registry.Documents);
        Assert.False(main.Registry.HasOpened);
        Assert.Empty(main.Registry.Picked);
        window.GetVisualDescendants().OfType<RegistryView>().Single().FindControl<Button>("RemoveButton")!.Flyout!.Hide();
        _click(window, "Munkaterület");
        Assert.True(main.IsInWorkspace);
    });

    /// <summary>A phone picture lying on its side: 400x300, but its label says turn it right. The top is red then, the bottom blue.</summary>
    [Fact]
    public void Photo_becomes_an_upright_square()
    {
        using (Stream _file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "sideways.jpg")))
        using (SkiaSharp.SKBitmap _portrait = SkiaSharp.SKBitmap.Decode(Photo.Portrait(_file)))
        {
            Assert.Equal((512, 512), (_portrait.Width, _portrait.Height));
            SkiaSharp.SKColor _top = _portrait.GetPixel(256, 30);
            SkiaSharp.SKColor _bottom = _portrait.GetPixel(256, 480);
            Assert.True(_top.Red > 200 && _top.Blue < 60, _top.ToString());
            Assert.True(_bottom.Blue > 200 && _bottom.Red < 60, _bottom.ToString());
        }
    }

    [Fact]
    public Task Says_when_the_worker_is_down_and_comes_back() => _run(async (office, window, main) =>
    {
        await main.Refresh();
        Assert.True(main.IsOffline);
        _shoot(window, "nem-fut");
        main.NewTitle = "Elveszne?";
        await main.SendRequestCommand.ExecuteAsync(null);
        Assert.Equal("Elveszne?", main.NewTitle);

        await office.StartWorker();
        await main.SendRequestCommand.ExecuteAsync(null);
        Assert.False(main.IsOffline);
        Assert.Equal("Elveszne?", office.Work.Get(1)!.Title);
    });

    [Fact]
    public Task About_window_is_ours() => _run((office, window, main) =>
    {
        Assert.Equal("Az OwnCompany névjegye", NativeMenu.GetMenu(Application.Current!)!.Items.OfType<NativeMenuItem>().Single().Header);
        AboutWindow _about = new AboutWindow();
        _about.Show();
        _shoot(_about, "nevjegy");
        List<string?> _texts = _about.GetVisualDescendants().OfType<TextBlock>().Select(b => b.Text).ToList();
        Assert.Contains(_texts, t => t != null && System.Text.RegularExpressions.Regex.IsMatch(t, @"^Verzió: \d+\.\d+\.\d+$"));
        Assert.All(Staff.Everybody, id => Assert.Contains(Person.Of(id).Name, _texts));
        _click(_about, "Bezárás");
        Assert.False(_about.IsVisible);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Stop_button_stops_the_worker_for_good() => _run(async (office, window, main) =>
    {
        bool _isStopped = false;
        main.Stopped += () => _isStopped = true;
        await office.StartWorker();
        await main.Refresh();
        _click(window, "Leállítás");
        _shoot(window, "leallitas");
        Assert.False(_isStopped);

        _click(window, "Leállítom és kilépek");
        await office.WorkerStopped();
        await Office.Until(() => _isStopped, "the app to quit");
        await main.Refresh();
        Assert.False(main.IsOffline);
    });

    /// <summary>A busy day: two things in the office, two agents deep in work, some waiting and some for later.</summary>
    private static async Task _fill(Office office, MainViewModel main)
    {
        DateTime _now = DateTime.UtcNow;
        office.Claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", new { kind = "result", text = "Kedves Vendégünk!\n\nJanuár 16-án, pénteken délután négytől nyitva áll nálunk az ajtó. Meg lehet nézni a műhelyt, kipróbálni az új gépeket, és aki kérdezni szeretne, annak lesz ideje mindenkinek válaszolni.\n\nBelépő nincs, de jelezd, ha jössz, hogy legyen elég kávé." }));
        office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
        office.Claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", new { kind = "question", text = "Melyik cég számláit adjam össze? Az iktatóban kettő van." }));
        office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
        office.Claude.AdamScript.Enqueue(FakeClaude.Never);
        office.Claude.VeronikaScript.Enqueue(FakeClaude.Never);

        WorkStore _work = office.Work;
        _work.Add(new NewWork("Meghívó a januári nyílt napra", "Rövid, barátságos meghívó kell, amit a meglévő ügyfeleknek küldünk el.", "telegram", "1") { Assignee = Staff.Adam, Created = _now.AddHours(-3) });
        _work.Add(new NewWork("Őszi számlák összesítése", "Szeptembertől novemberig", "telegram", "2") { Assignee = Staff.Adam, Created = _now.AddHours(-26) });
        _work.Add(new NewWork("Szórólap a tavaszi akcióhoz", "", "agent", "3") { Assignee = Staff.Veronika });
        _work.Add(new NewWork("Bemutatkozó szöveg a honlapra", "", "agent", "4") { Assignee = Staff.Veronika, DueAt = _now.AddDays(3) });
        _work.Add(new NewWork("Karácsonyi nyitvatartás kiírása", "", "office", "5") { Assignee = Staff.Adam });
        _work.Add(new NewWork("Heti összefoglaló", "Mi készült el, mi maradt", "telegram", "6") { Assignee = Staff.Adam, Status = WorkStatus.Scheduled, StartAt = _now.AddDays(1), Schedule = "weekly" });
        _work.Add(new NewWork("Januári hírlevél", "", "telegram", "7") { Assignee = Staff.Adam, Status = WorkStatus.Scheduled, StartAt = _now.AddDays(9) });
        await _until(main, () => main.Workspace.Desks.Count(d => d.Who.CurrentWorkId != null) == 2 && main.Office.Waiting.Count == 2, "a busy company");
    }

    private static Task _run(Func<Office, MainWindow, MainViewModel, Task> test) => HeadlessApp.Session.Value.Dispatch(async () =>
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = _office.Client)
        {
            MainViewModel _main = new MainViewModel(_client);
            MainWindow _window = new MainWindow { DataContext = _main };
            _window.Show();
            await test(_office, _window, _main);
            while (_main.IsBusy || _main.Office.IsOpening) await Task.Delay(20);
            _window.Close();
            return true;
        }
    }, CancellationToken.None);

    private static async Task _until(MainViewModel main, Func<bool> condition, string what)
    {
        for (int i = 0; i < 200; i++)
        {
            await main.Refresh();
            Dispatcher.UIThread.RunJobs();
            if (condition()) return;
            await Task.Delay(50);
        }
        Assert.Fail("Timed out waiting for: " + what);
    }

    private static void _click(Window window, string text) => _click(window, b => b.Content as string == text);


    private static AgentWindow _open(MainWindow window, MainViewModel main, string id)
    {
        Dispatcher.UIThread.RunJobs();
        _click(window, b => (b.CommandParameter as DeskView)?.Who.Id == id);
        return window.OwnedWindows.OfType<AgentWindow>().Single();
    }

    private static void _click(Window window, Func<Button, bool> which)
    {
        Dispatcher.UIThread.RunJobs();
        Button _button = window.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && which(b));
        Assert.True(_button.IsEffectivelyEnabled);
        _button.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        Point _at = _button.TranslatePoint(new Point(_button.Bounds.Width / 2, _button.Bounds.Height / 2), window)!.Value;
        window.MouseDown(_at, MouseButton.Left);
        window.MouseUp(_at, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void _type(Window window, string hint, string text)
    {
        Dispatcher.UIThread.RunJobs();
        window.GetVisualDescendants().OfType<TextBox>().Single(b => b.IsEffectivelyVisible && b.PlaceholderText == hint).Focus();
        window.KeyTextInput(text);
        Dispatcher.UIThread.RunJobs();
    }

    private static void _shoot(Window window, string name)
    {
        string? _folder = Environment.GetEnvironmentVariable("SCREENSHOTS");
        Dispatcher.UIThread.RunJobs();
        using WriteableBitmap? _frame = window.CaptureRenderedFrame();
        Assert.NotNull(_frame);
        if (_folder != null) _frame.Save(Path.Combine(_folder, name + ".png"), new PngBitmapEncoderOptions());
    }
}
