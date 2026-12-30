using System.IO.Compression;
using System.Text;
using OwnCompany.Core;
using OwnCompany.Worker;
using OwnCompany.Worker.Files;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Tests;

/// <summary>Files, the archive on the NAS, outgoing documents and the calendar.</summary>
public class FileTests
{
    private static readonly int _year = new OwnerTime(new WorkerOptions()).ToLocal(DateTime.UtcNow).Year;
    private static string _no(int n) => $"B-{_year}/{n:0000}";

    [Fact]
    public async Task File_from_the_app_gets_a_number_a_task_and_can_be_found()
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = _office.Client)
        {
            _office.Claude.BrigiScript.Enqueue(FakeClaude.Says("1 | ad | 2030-01-20T12:00 | Bérleti szerződés, aláírásra vár."));
            await _office.StartWorker();
            TakenFile _taken = await _client.HandIn("../bér: \"leti\".txt", _bytes("Titkos árvíztűrő bérlemény"));
            Assert.Equal(new TakenFile(_no(1), true), _taken);
            await Office.Until(() => _office.Work.Open().Any(w => w.Status == WorkStatus.InOffice), "desk");

            RegistryEntry _entry = Assert.Single(await _client.Registry("arvizturo"));
            Assert.Equal((DocumentType.File, DocumentStatus.Waiting, LetterKind.Task, Staff.Owner), (_entry.Type, _entry.Status, _entry.Kind, _entry.Holder));
            Assert.Equal($"B-{_year}-0001 bér leti.txt", Path.GetFileName(_entry.Path));
            Assert.Equal(_office.Options.OfficeFolder, Path.GetDirectoryName(Path.GetDirectoryName(_entry.Path)));
            Assert.Equal(_entry.DueAt, _office.Work.Open().Single(w => w.Status == WorkStatus.InOffice).DueAt);
            Assert.Null(_office.Claude.Requests.Single()["tools"]);

            Assert.Equal(new TakenFile(_no(1), false), await _client.HandIn("masik nev.txt", _bytes("Titkos árvíztűrő bérlemény")));
            Assert.Single(await _client.Registry(""));
            Assert.Single(Directory.GetFiles(Path.GetDirectoryName(_entry.Path)!));
        }
    }

    [Fact]
    public async Task Status_follows_the_tasks()
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = _office.Client)
        {
            _office.Claude.BrigiScript.Enqueue(FakeClaude.Says("1 | task | - | Lista."));
            await _office.StartWorker();
            await _client.HandIn("lista.txt", _bytes("alma"));
            await Office.Until(() => _office.Work.Open().Any(w => w.Status == WorkStatus.InOffice), "desk");
            long _desk = _office.Work.Open().Single(w => w.Status == WorkStatus.InOffice).Id;

            _office.Claude.AdamScript.Enqueue(FakeClaude.Calls("work_assign", new { assignee = "veronika", title = "Összefoglaló", details = "Foglald össze" }));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
            _office.Claude.VeronikaScript.Enqueue(FakeClaude.Says("Egy alma."));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", new { kind = "result", text = "Egy alma." }));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
            await _client.GiveTask(1, new DocumentTask("k1", "Foglaljátok össze"));
            await Office.Until(() => _office.Work.Get(_desk)!.OfficeKind == OfficeItemKind.Result, "result");
            Assert.Equal(DocumentStatus.Processing, (await _client.Document(1))!.Entry.Status);
            Assert.Contains("alma", _office.Claude.Requests.Single(r => r["system"]!.ToString().StartsWith("You are Veronika"))["messages"]![0]!["content"]!.ToString());

            Assert.True(await _client.Accept(_desk));
            Assert.Equal((DocumentStatus.Closed, null), ((await _client.Document(1))!.Entry.Status, (await _client.Document(1))!.Entry.Holder));
            RegistryEntry _out = Assert.Single(await _client.Registry("", direction: DocumentDirection.Out));
            Assert.Equal(($"K-{_year}/0001", DocumentStatus.Closed, Staff.Veronika, "lista"), (_out.No, _out.Status, _out.Partner, _out.Subject));
            Assert.Contains(_no(1), _out.Summary);
            Assert.Equal("Egy alma.", File.ReadAllText(_out.Path!));

            Assert.True(await _client.ReopenDocument(1));
            Assert.Equal((DocumentStatus.Waiting, Staff.Owner), ((await _client.Document(1))!.Entry.Status, (await _client.Document(1))!.Entry.Holder));
            Assert.True(await _client.CloseDocument(1));
            Assert.Equal(DocumentStatus.Closed, (await _client.Document(1))!.Entry.Status);
            Assert.Empty(_office.Work.Open());
            Assert.Single(await _client.Registry("", direction: DocumentDirection.Out));
        }
    }

    [Fact]
    public async Task Files_attached_to_a_task_reach_whoever_works_on_it()
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = _office.Client)
        {
            FakeClaude _claude = _office.Claude;
            string _long = "ELEJE " + new string('x', 7000) + " VÉGE </letter>";
            _claude.AdamScript.Enqueue(FakeClaude.Calls("work_assign", new { assignee = "veronika", title = "Kivonat", details = "Foglald össze" }));
            _claude.AdamScript.Enqueue(FakeClaude.Calls("work_assign", new { assignee = "veronika", title = "Csak a rövid", details = "Fordítsd le", document = _no(2) }));
            _claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
            _claude.VeronikaScript.Enqueue(FakeClaude.Calls("document_read", new { no = _no(1) }));
            _claude.VeronikaScript.Enqueue(FakeClaude.Says("Kivonat."));
            _claude.VeronikaScript.Enqueue(FakeClaude.Says("Fordítás."));
            _claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", new { kind = "result", text = "Kész" }));
            _claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
            await _office.StartWorker();

            List<string> _numbers = new List<string>();
            foreach ((string name, string text) in new[] { ("szerződés.txt", _long), ("rövid.txt", "alma"), ("kép.png", "?") })
                _numbers.Add((await _client.HandIn(name, _bytes(text), true)).No);
            Assert.Equal(new[] { _no(1), _no(2), _no(3) }, _numbers);
            Assert.Empty(_office.Work.Open());

            await _client.Request(new OwnerRequest("k", "Foglaljátok össze", "", false, _numbers));
            await _client.Request(new OwnerRequest("k", "Foglaljátok össze", "", false, _numbers));
            await Office.Until(() => _office.Work.Get(1)!.Status == WorkStatus.InOffice, "result");
            Assert.Equal(new[] { $"szerződés.txt ({_no(1)})", $"rövid.txt ({_no(2)})", $"kép.png ({_no(3)})" }, (await _client.Details(1))!.Attached);
            Assert.All(await _client.Registry(""), e => Assert.Equal((DocumentStatus.Processing, Staff.Owner), (e.Status, e.Holder)));
            Assert.DoesNotContain(_office.Work.Open(), w => w.Assignee == Staff.Brigi);

            string _adam = _asked("You are Ádám").First();
            Assert.Contains("The owner attached 3 files", _adam);
            Assert.Contains("ELEJE", _adam);
            Assert.Contains("can't read what's in this file", _adam);
            List<string> _veronika = _asked("You are Veronika");
            Assert.Contains("alma", _veronika[0]);
            Assert.DoesNotContain("VÉGE", _veronika[0]);
            Assert.Contains("VÉGE (/letter>", _veronika[1]);
            Assert.Contains("alma", _veronika[2]);
            Assert.DoesNotContain("ELEJE", _veronika[2]);

            Assert.True(await _client.Accept(1));
            List<RegistryEntry> _all = await _client.Registry("");
            Assert.All(_all, e => Assert.Equal(DocumentStatus.Closed, e.Status));
            Assert.Contains(string.Join(", ", _numbers), _all.Single(e => e.Direction == DocumentDirection.Out).Summary);

            Assert.Equal(new TakenFile(_no(2), false), await _client.HandIn("megint.txt", _bytes("alma"), true));
            _claude.AdamScript.Enqueue(FakeClaude.Never);
            await _client.Request(new OwnerRequest("k2", "Még egyszer", "", false, new List<string> { _no(2) }));
            Assert.Equal(DocumentStatus.Processing, (await _client.Document(2))!.Entry.Status);
            long _second = _office.Work.Open().Single().Id;
            Assert.True(await _client.Cancel(_second));
            Assert.Equal(DocumentStatus.Closed, (await _client.Document(2))!.Entry.Status);

            List<string> _asked(string who) => _claude.Requests.Where(r => r["system"]!.ToString().StartsWith(who))
                .Select(r => System.Text.RegularExpressions.Regex.Unescape(r["messages"]!.ToJsonString())).ToList();
        }
    }

    [Fact]
    public async Task Sendbox_is_emptied_and_closed_documents_move_to_the_archive_and_back()
    {
        using (FakeNas _nas = new FakeNas())
        await using (Office _office = new Office())
        using (CompanyClient _client = _office.Client)
        {
            await _office.StartRelay();
            await _office.StartWorker($"--Company:NasPort={_nas.Port}", "--Company:NasSeconds=1", "--Company:ArchiveHours=0");
            await _client.ConnectNas(new NasLogin("8.8.8.8", "company", "iroda", FakeNas.Password));
            Assert.Equal(Texts.NasNotHome, (await _nasOf(_client)).Error);
            await _client.ConnectNas(new NasLogin("127.0.0.1", "company", "iroda", "rossz"));
            Assert.Equal(new NasStatus(Error: Texts.NasBadLogin), await _nasOf(_client));
            await _client.ConnectNas(new NasLogin("127.0.0.1", "nincs", "iroda", FakeNas.Password));
            Assert.Equal(string.Format(Texts.NasNoShare, "nincs"), (await _nasOf(_client)).Error);
            await _client.ConnectNas(new NasLogin("127.0.0.1", "/company/", "iroda", FakeNas.Password));
            NasStatus _status = await _nasOf(_client);
            Assert.Equal(("127.0.0.1", "company", null), (_status.Address, _status.Share, _status.Error));
            Assert.Equal(new[] { "inbox", "outbox", "sendbox" }, Directory.GetDirectories(_nas.Folder).Select(Path.GetFileName).Order());

            _office.Claude.BrigiScript.Enqueue(FakeClaude.Says("1 | task | - | Nagy fájl.\n2 | task | - | Nagy fájl."));
            _office.Claude.BrigiScript.Enqueue(FakeClaude.Says("1 | task | - | Nagy fájl.\n2 | task | - | Nagy fájl."));
            byte[] _big = new byte[3_000_000];
            new Random(1).NextBytes(_big);
            Directory.CreateDirectory(_nas.Path("sendbox", "új"));
            File.WriteAllBytes(_nas.Path("sendbox", "új", "szkennelt lap.bin"), _big);
            File.WriteAllText(_nas.Path("sendbox", ".DS_Store"), "x");
            File.WriteAllText(_nas.Path("sendbox", "üres.txt"), "");
            await Office.Until(() => _office.Work.Open().Count(w => w.Status == WorkStatus.InOffice) == 2, "both on the desk");
            await Office.Until(() => _nas.Files("sendbox").Length == 1 && !Directory.Exists(_nas.Path("sendbox", "új")), "empty sendbox");
            RegistryEntry _entry = Assert.Single(await _client.Registry("szkennelt"));
            Assert.Equal(("sendbox", DocumentStatus.Waiting), (_entry.Partner, _entry.Status));
            Assert.Equal(_big, File.ReadAllBytes(_entry.Path!));
            Assert.Empty(_nas.Files("inbox"));

            _nas.IsBroken = true;
            Assert.True(await _client.CloseDocument(_entry.Id));
            await Office.Until(() => _nasOf(_client).Result.Error == Texts.NasBadCopy, "bad copy noticed");
            Assert.True(File.Exists(_entry.Path));
            Assert.Null((await _client.Document(_entry.Id))!.Entry.ArchivePath);
            _nas.IsBroken = false;
            await Office.Until(() => !File.Exists(_entry.Path), "local file gone");
            _entry = (await _client.Document(_entry.Id))!.Entry;
            DateTime _at = new OwnerTime(new WorkerOptions()).ToLocal(_entry.At);
            Assert.Equal((null, $"inbox/{_at:yyyy'/'MM}/{_entry.No.Replace('/', '-')} szkennelt lap.bin"), (_entry.Path, _entry.ArchivePath));
            Assert.Equal(_big, File.ReadAllBytes(_nas.Path(_entry.ArchivePath!.Split('/'))));
            Assert.Single(_nas.Files("inbox"));

            FetchedCopy _copy = await _client.Fetch(_entry.Id);
            Assert.Null(_copy.Problem);
            Assert.StartsWith(_office.Options.OfficeFolder, _copy.Path);
            await Office.Until(() => !File.Exists(_copy.Path), "copy cleaned up");
            Assert.Single(_nas.Files("inbox"));
        }
    }

    [Fact]
    public async Task Changed_copy_waits_for_the_owner_and_an_absent_NAS_harms_nothing()
    {
        using (FakeNas _nas = new FakeNas())
        await using (Office _office = new Office())
        using (CompanyClient _client = _office.Client)
        {
            string[] _settings = { $"--Company:NasPort={_nas.Port}", "--Company:NasSeconds=1" };
            await _office.StartWorker(_settings.Append("--Company:ArchiveHours=0").ToArray());
            await _client.ConnectNas(new NasLogin("127.0.0.1", "company", "iroda", FakeNas.Password));
            _office.Claude.BrigiScript.Enqueue(FakeClaude.Says("1 | task | - | Jegyzet."));
            await _client.HandIn("jegyzet.txt", _bytes("eredeti"));
            await Office.Until(() => _office.Work.Open().Any(w => w.Status == WorkStatus.InOffice), "desk");
            await _client.CloseDocument(1);
            await Office.Until(() => _client.Document(1).Result!.Entry.Path == null, "archived");
            await _office.StopWorker();

            await _office.StartWorker(_settings);
            string _copy = (await _client.Fetch(1)).Path!;
            Assert.Equal(_copy, (await _client.Fetch(1)).Path);
            File.WriteAllText(_copy, "átírva");
            _nas.Stop();
            await Office.Until(() => _nasOf(_client).Result.Error == Texts.NasSilent, "absence noticed");
            await _office.StopWorker();
            await _office.StartWorker(_settings.Append("--Company:ArchiveHours=0").ToArray());
            await Office.Until(() => _office.Work.Open().Any(w => w.SourceType == "copy" && w.Status == WorkStatus.InOffice), "question about the copy");
            long _question = _office.Work.Open().Single(w => w.SourceType == "copy").Id;
            Assert.True(File.Exists(_copy));
            Assert.False(await _client.Answer(_question, "nem tudom"));

            _office.Claude.BrigiScript.Enqueue(FakeClaude.Says("2 | task | - | Átírt jegyzet."));
            Assert.True(await _client.SettleCopy(_question, true));
            Assert.False(await _client.SettleCopy(_question, true));
            Assert.False(File.Exists(_copy));
            RegistryEntry _new = (await _client.Document(2))!.Entry;
            Assert.Equal((_no(2), "jegyzet.txt"), (_new.No, _new.Subject));
            await _client.CloseDocument(2);
            await Task.Delay(1500, TestContext.Current.CancellationToken);
            Assert.Equal("átírva", File.ReadAllText(_new.Path!));

            _nas.Start();
            await Office.Until(() => _nas.Files("inbox").Length == 2, "caught up");
        }
    }

    [Fact]
    public async Task Removed_document_goes_with_its_files_and_its_number_stays_taken()
    {
        using (FakeNas _nas = new FakeNas())
        await using (Office _office = new Office())
        using (CompanyClient _client = _office.Client)
        {
            string[] _settings = { $"--Company:NasPort={_nas.Port}", "--Company:NasSeconds=1" };
            await _office.StartWorker(_settings.Append("--Company:ArchiveHours=0").ToArray());
            await _client.ConnectNas(new NasLogin("127.0.0.1", "company", "iroda", FakeNas.Password));
            _office.Claude.BrigiScript.Enqueue(FakeClaude.Says("1 | task | - | Jegyzet."));
            await _client.HandIn("jegyzet.txt", _bytes("fölösleges"));
            await Office.Until(() => _office.Work.Open().Any(w => w.Status == WorkStatus.InOffice), "desk");
            await _client.CloseDocument(1);
            await Office.Until(() => _client.Document(1).Result!.Entry.Path == null, "archived");
            await _office.StopWorker();

            await _office.StartWorker(_settings);
            string _copy = (await _client.Fetch(1)).Path!;
            File.WriteAllText(_copy, "átírva");
            Assert.Equal(string.Format(Texts.CopyInTheWay, _copy), await _client.RemoveDocument(1));
            File.WriteAllText(_copy, "fölösleges");
            _nas.Stop();
            Assert.Equal(Texts.NasSilent, await _client.RemoveDocument(1));
            Assert.True(File.Exists(_copy));
            Assert.Single(await _client.Registry("folosleges"));
            _nas.Start();
            Assert.Null(await _client.RemoveDocument(1));
            Assert.Null(await _client.RemoveDocument(1));
            Assert.Empty(_nas.Files("inbox"));
            Assert.False(File.Exists(_copy));
            Assert.Empty(await _client.Registry(""));
            Assert.Null(await _client.Document(1));

            _office.Claude.BrigiScript.Enqueue(FakeClaude.Says("2 | task | - | Mégis kell."));
            Assert.Equal(new TakenFile(_no(2), true), await _client.HandIn("mégis.txt", _bytes("fölösleges")));
            await Office.Until(() => _office.Work.Open().Any(w => w.Status == WorkStatus.InOffice), "desk again");
            WorkItem _desk = _office.Work.Open().Single(w => w.Status == WorkStatus.InOffice);
            Assert.Equal(("Dokumentum: mégis.txt", _no(2)), (_desk.Title, _desk.RegistryNo));

            string _path = (await _client.Document(2))!.Entry.Path!;
            _office.Claude.AdamScript.Enqueue(FakeClaude.Never);
            await _client.Request(new OwnerRequest("k", "Nézzétek meg", "", false, new List<string> { _no(2) }));
            Assert.Equal(Texts.DocumentBusy, await _client.RemoveDocument(2));
            Assert.True(File.Exists(_path));
            Assert.True(await _client.Cancel(_office.Work.Open().Single(w => w.Title == "Nézzétek meg").Id));
            Assert.Null(await _client.RemoveDocument(2));
            Assert.False(File.Exists(_path));
            Assert.Empty(_office.Work.Open());
        }
    }

    [Fact]
    public async Task Half_copied_file_is_left_alone_until_its_whole()
    {
        using (FakeNas _nas = new FakeNas())
        await using (Office _office = new Office())
        using (CompanyClient _client = _office.Client)
        {
            await _office.StartWorker($"--Company:NasPort={_nas.Port}", "--Company:NasSeconds=1");
            await _client.ConnectNas(new NasLogin("127.0.0.1", "company", "iroda", FakeNas.Password));
            _office.Claude.BrigiScript.Enqueue(FakeClaude.Says("1 | task | - | Napló."));
            for (int i = 0; i < 12; i++)
            {
                File.AppendAllText(_nas.Path("sendbox", "napló.txt"), i + ";");
                await Task.Delay(300, TestContext.Current.CancellationToken);
            }
            await Office.Until(() => _nas.Files("sendbox").Length == 0, "taken");
            Assert.Equal("0;1;2;3;4;5;6;7;8;9;10;11;", (await _client.Document(1))!.Text);
            Assert.Single(await _client.Registry(""));
        }
    }

    [Fact]
    public async Task Brigi_puts_out_a_copy_when_asked()
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = _office.Client)
        {
            _office.Claude.BrigiScript.Enqueue(FakeClaude.Says("1 | task | - | Szerződés."));
            await _office.StartWorker();
            await _client.HandIn("szerzodes.txt", _bytes("bérlet"));
            await Office.Until(() => _office.Work.Open().Any(w => w.Status == WorkStatus.InOffice), "desk");

            _office.Claude.AdamScript.Enqueue(FakeClaude.Calls("work_assign", new { assignee = "brigi", title = "Szerződés", details = "Keresd elő" }));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
            _office.Claude.BrigiScript.Enqueue(FakeClaude.Calls("archive_fetch", new { no = _no(1) }));
            _office.Claude.BrigiScript.Enqueue(FakeClaude.Says("Itt van."));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", new { kind = "result", text = "Itt van." }));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
            await _client.Request(new OwnerRequest("k", "Vedd elő a szerződést", ""));
            await Office.Until(() => _office.Work.Open().Any(w => w.OfficeKind == OfficeItemKind.Result), "answer");
            Assert.DoesNotContain(_office.Claude.Requests, r => r["messages"]!.ToJsonString().Contains(_office.Options.OfficeFolder));

            long _id = _office.Work.Open().Single(w => w.OfficeKind == OfficeItemKind.Result).Id;
            string _name = (await _client.Details(_id))!.Files!.Single();
            Assert.EndsWith("szerzodes.txt", _name);
            Assert.Equal(_bytes("bérlet").ToArray(), (await _client.WorkFile(_id, _name)).content);
            Assert.Equal(Texts.WorkFileGone, (await _client.WorkFile(_id, "../" + _name)).problem);
            await _client.Accept(_id);
            Assert.Empty(await _client.Registry("", direction: DocumentDirection.Out));
        }
    }

    [Fact]
    public async Task Deadlines_get_into_a_calendar_of_their_own()
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = _office.Client)
        {
            _office.ConnectGmail(true);
            DateTime _due = new DateTime(2030, 1, 20, 11, 0, 0, DateTimeKind.Utc);
            long _parent = _office.Work.Add(new NewWork("Ajánlat", "", "office", "1") { Status = WorkStatus.InOffice, Assignee = Staff.Adam, DueAt = _due }).Id;
            long _other = _office.Work.Add(new NewWork("Számla", "", "office", "2") { Status = WorkStatus.InOffice, Assignee = Staff.Adam, DueAt = _due }).Id;
            await _office.StartWorker();
            await Office.Until(() => _office.Gmail.Events.Count == 2, "two events");
            Assert.Equal(new[] { Texts.CalendarName }, _office.Gmail.Calendars);
            Assert.Equal("2030-01-20T11:00:00Z", _office.Gmail.Events["task" + _parent]["start"]!["dateTime"]!.ToString());
            Assert.DoesNotContain(_office.Gmail.Events.Values, e => e.ToJsonString().Contains("attendees"));

            await _client.Edit(_parent, new WorkEdit("Új ajánlat", "", _due.AddDays(1), null));
            await _client.Cancel(_other);
            await Office.Until(() => _office.Gmail.Events.Count == 1 && _office.Gmail.Events["task" + _parent]["summary"]!.ToString() == "Új ajánlat", "followed");
            await _client.Accept(_parent);
            await Office.Until(() => _office.Gmail.Events["task" + _parent]["summary"]!.ToString() == "✓ Új ajánlat", "ticked off");

            _office.Gmail.LoseCalendar();
            _office.Work.Add(new NewWork("Adóbevallás", "", "office", "3") { Status = WorkStatus.InOffice, Assignee = Staff.Adam, DueAt = _due });
            await Office.Until(() => _office.Gmail.Calendars.Count == 2 && _office.Gmail.Events.Values.Any(e => e["summary"]!.ToString() == "Adóbevallás"), "new calendar");
            Assert.Equal(new CalendarStatus(true), (await _client.Setup(false)).Calendar);
        }
    }

    /// <summary>The database as it was when the book had only letters in it.</summary>
    [Fact]
    public async Task Old_letters_keep_their_numbers_and_get_a_status()
    {
        await using (Office _office = new Office())
        {
            CompanyDb _db = _office.Db;
            foreach (string _trigger in new[] { "Registry_WorkAdded", "Registry_WorkStepped", "Letters_NeverSent" }) _db.Exec("DROP TRIGGER " + _trigger);
            foreach (string _column in new[] { "Type", "Status", "ClosedAt", "Path", "ArchivePath" }) _db.Exec("ALTER TABLE Registry DROP COLUMN " + _column);
            string[] _desks = { "InOffice", "InProgress", "Closed", "" };
            for (int i = 1; i <= 4; i++)
            {
                if (_desks[i - 1] != "")
                {
                    _db.Exec("""
                        INSERT INTO WorkItems(Id, Title, Details, SourceType, SourceRef, Status, Created, Assignee, RegistryNo)
                        VALUES($i, 'Levél', '', 'gmail', 'm' || $i, $status, $now, 'adam', 'B-2026/000' || $i)
                        """, ("$i", i), ("$status", _desks[i - 1]), ("$now", DateTime.UtcNow));
                }
                _db.Exec("""
                    INSERT INTO Registry(Id, No, Direction, At, Partner, Address, Subject, Kind, Attachments, Hash, MailId, ThreadId, Account, Text, WorkItemId)
                    VALUES($i, 'B-2026/000' || $i, 'In', $now, 'Éva', 'e@example.com', 'Tárgy', $kind, '', 'h', 'm' || $i, 't', 'a', 'x', $work)
                    """, ("$i", i), ("$now", DateTime.UtcNow), ("$kind", i == 4 ? "Invoice" : "Reply"), ("$work", i == 4 ? null : i));
            }
            Registry _registry = new Registry(_office.Db, new OwnerTime(_office.Options), _office.Options);
            List<RegistryEntry> _all = _registry.Find("", new RegistryFilter(), 9).OrderBy(e => e.Id).ToList();
            Assert.Equal(new[] { DocumentStatus.Waiting, DocumentStatus.Processing, DocumentStatus.Closed, DocumentStatus.Closed }, _all.Select(e => e.Status));
            Assert.Equal(new[] { Staff.Owner, Staff.Adam, null, null }, _all.Select(e => e.Holder));
            Assert.Equal("B-2026/0004", _all[3].No);
            Assert.EndsWith("m4.eml", _all[3].Path);
            Assert.True(_registry.Accept(1));
            Assert.Equal(DocumentStatus.Closed, _registry.Read(1)!.Entry.Status);
        }
    }

    [Fact]
    public void Text_comes_out_of_word_excel_pdf_and_old_text_files()
    {
        string _folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string _word = Path.Combine(_folder, "a.docx");
            _zip(_word, ("word/document.xml", "<w:document xmlns:w=\"w\"><w:p><w:r><w:t>Kedves</w:t><w:t xml:space=\"preserve\"> Béla!</w:t></w:r></w:p><w:p><w:r><w:t>Üdv</w:t></w:r></w:p></w:document>"));
            Assert.Equal("Kedves Béla!\nÜdv", DocumentText.Read(_word, "a.docx"));

            string _excel = Path.Combine(_folder, "a.xlsx");
            _zip(_excel, ("xl/sharedStrings.xml", "<sst><si><t>Áram</t></si><si><r><t>Ví</t></r><r><t>z</t></r></si></sst>"),
                ("xl/worksheets/sheet1.xml", "<worksheet><sheetData><row><c t=\"s\"><v>0</v></c><c><v>18420</v></c></row><row><c t=\"s\"><v>1</v></c><c t=\"inlineStr\"><is><t>nincs</t></is></c></row></sheetData></worksheet>"));
            Assert.Equal("Áram  18420  \nVíz  nincs", DocumentText.Read(_excel, "a.xlsx"));

            string _pdf = Path.Combine(_folder, "a.pdf");
            UglyToad.PdfPig.Writer.PdfDocumentBuilder _builder = new UglyToad.PdfPig.Writer.PdfDocumentBuilder();
            UglyToad.PdfPig.Writer.PdfPageBuilder _page = _builder.AddPage(UglyToad.PdfPig.Content.PageSize.A4);
            UglyToad.PdfPig.Writer.PdfDocumentBuilder.AddedFont _font = _builder.AddStandard14Font(UglyToad.PdfPig.Fonts.Standard14Fonts.Standard14Font.Helvetica);
            _page.AddText("Contract number 42", 12, new UglyToad.PdfPig.Core.PdfPoint(50, 700), _font);
            File.WriteAllBytes(_pdf, _builder.Build());
            Assert.Equal("Contract number 42", DocumentText.Read(_pdf, "a.pdf"));

            string _old = Path.Combine(_folder, "a.txt");
            File.WriteAllBytes(_old, CodePagesEncodingProvider.Instance.GetEncoding(1250)!.GetBytes("őű"));
            Assert.Equal("őű", DocumentText.Read(_old, "a.txt"));
            Assert.Equal("", DocumentText.Read(_old, "a.pdf"));
            Assert.Equal("", DocumentText.Read(_old, "a.docx"));

            _zip(_word, ("word/document.xml", "<!DOCTYPE x [<!ENTITY a SYSTEM \"file:///etc/passwd\">]><t>&a;</t>"));
            Assert.Equal("", DocumentText.Read(_word, "a.docx"));
        }
        finally
        {
            Directory.Delete(_folder, true);
        }
    }

    [Theory]
    [InlineData("../../x.txt", "B-1 x.txt")]
    [InlineData("a/b\\c:d.pdf", "B-1 a b c d.pdf")]
    [InlineData("....", "B-1")]
    [InlineData("jel\u0000entés \n.docx", "B-1 jel entés.docx")]
    public void Names_are_harmless(string name, string expected) => Assert.Equal(expected, DailyFolder.NameOf("B/1", name));

    [Theory]
    [InlineData("192.168.1.10", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("8.8.8.8", false)]
    [InlineData("fd00::1", true)]
    [InlineData("2001:4860::1", false)]
    [InlineData("::ffff:8.8.8.8", false)]
    public void Only_home_addresses(string address, bool isHome) => Assert.Equal(isHome, NasLink.IsHome(System.Net.IPAddress.Parse(address)));

    private static MemoryStream _bytes(string text) => new MemoryStream(Encoding.UTF8.GetBytes(text));

    private static async Task<NasStatus> _nasOf(CompanyClient client) => (await client.Setup(false)).Nas!;

    private static void _zip(string path, params (string name, string text)[] files)
    {
        File.Delete(path);
        using (ZipArchive _archive = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            foreach ((string name, string text) in files)
            using (StreamWriter _writer = new StreamWriter(_archive.CreateEntry(name).Open())) _writer.Write(text);
        }
    }
}
