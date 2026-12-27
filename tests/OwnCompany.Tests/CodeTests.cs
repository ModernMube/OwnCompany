using System.Diagnostics;
using OwnCompany.Core;
using OwnCompany.Worker;
using OwnCompany.Worker.Code;
using OwnCompany.Worker.Setup;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Tests;

/// <summary>Bálint, the copies he works on, and the walls around what he runs.</summary>
public class CodeTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ownco-code-" + Guid.NewGuid().ToString("N")[..8]);
    private string _repo => Path.Combine(_folder, "demo");

    public CodeTests()
    {
        Directory.CreateDirectory(_repo);
        File.WriteAllText(Path.Combine(_repo, "hello.txt"), "szia\r\nvilág\r\n");
        File.WriteAllText(Path.Combine(_repo, ".gitignore"), ".env\nbin/\n");
        File.WriteAllText(Path.Combine(_repo, ".env"), "SECRET=1");
        _git("init", "-q", "-b", "main");
        _git("add", ".");
        _git("-c", "user.name=T", "-c", "user.email=t@example.com", "commit", "-q", "-m", "first");
    }

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public async Task Code_waits_in_the_office_and_becomes_a_branch()
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = _office.Client)
        {
            File.WriteAllText(Path.Combine(_repo, "hello.txt"), "a tulajdonos épp ezt írja");
            await _office.StartWorker();
            Assert.Equal("Ez nem git-tároló. Azt a mappát válaszd ki, amelyikben a .git van.", await _client.SetProject(_folder, ""));
            Assert.Null(await _client.SetProject(_repo, OperatingSystem.IsMacOS() ? "grep -q hello hello.txt" : ""));
            Assert.Equal("demo", (await _client.Setup(false)).Projects!.Single().Name);

            _office.Claude.AdamScript.Enqueue(FakeClaude.Calls("work_assign", new { assignee = "balint", title = "Angol köszönés", details = "Írd át", project = "nincs" }));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Calls("work_assign", new { assignee = "balint", title = "Angol köszönés", details = "Írd át", project = "demo" }));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
            System.Collections.Concurrent.ConcurrentQueue<string> _script = _office.Claude.BalintScript;
            _script.Enqueue(FakeClaude.Calls("file_read", new { path = "hello.txt" }));
            if (OperatingSystem.IsMacOS()) _script.Enqueue(FakeClaude.Calls("run_check", new { }));
            _script.Enqueue(FakeClaude.Calls("file_edit", new { path = "hello.txt", old_text = "szia\nvilág", new_text = "hello\nvilág" }));
            _script.Enqueue(FakeClaude.Calls("file_write", new { path = "src/uj.txt", text = "új" }));
            if (OperatingSystem.IsMacOS()) _script.Enqueue(FakeClaude.Calls("run_check", new { }));
            _script.Enqueue(FakeClaude.Says("Átírtam."));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", new { kind = "result", text = "Kész", result_of = "2" }));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
            await _client.Request(new OwnerRequest("k", "Köszönjön angolul", ""));
            await Office.Until(() => _office.Work.Get(1)!.Status == WorkStatus.InOffice, "the code");

            CodeWork _code = (await _client.Details(1))!.Code!;
            Assert.Equal(("demo", "feladat-1", OperatingSystem.IsMacOS() ? true : null), (_code.Project, _code.Branch, _code.IsCheckOk));
            Assert.Equal(new[] { ("hello.txt", 1, 1), ("src/uj.txt", 1, 0) }, _code.Files.Select(f => (f.Path, f.Added, f.Removed)));
            Assert.Contains("+hello", _code.Files[0].Diff);
            Assert.Equal(new[] { "hello.txt", "src/uj.txt" }, (await _client.Details(1))!.Files);
            Assert.Equal("hello\r\nvilág\r\n", System.Text.Encoding.UTF8.GetString((await _client.WorkFile(1, "hello.txt")).content!));
            foreach (string _bad in new[] { ".env", ".gitignore", "../work/hello.txt", "/etc/hosts" })
                Assert.Equal(Texts.WorkFileGone, (await _client.WorkFile(1, _bad)).problem);
            if (OperatingSystem.IsMacOS()) Assert.Contains("sikeresen lefutott", _office.Work.Notes(1).Last().Text);

            _git("branch", "feladat-1");
            Assert.Null(await _client.TakeCode(1));
            Assert.Equal("hello\r\nvilág\r\n", _git("show", "feladat-1-2:hello.txt"));
            Assert.Equal("main", _git("branch", "--show-current").Trim());
            Assert.Equal("a tulajdonos épp ezt írja", File.ReadAllText(Path.Combine(_repo, "hello.txt")));
            Assert.StartsWith("Angol köszönés", _git("log", "-1", "--format=%B", "feladat-1-2"));
            Assert.DoesNotContain("Claude", _git("log", "-1", "--format=%an %ae %cn %ce %B", "feladat-1-2"));
            Assert.Equal(WorkStatus.Closed, _office.Work.Get(1)!.Status);
            Assert.NotNull(await _client.TakeCode(1));
            await Office.Until(() => !Directory.Exists(Path.Combine(_office.Options.DataFolder, "code", "1")), "the copy to go");
            Assert.DoesNotContain(_office.Db.Query("SELECT Detail FROM Audit WHERE Action LIKE 'tool:file_%'", r => r.GetString(0)), d => d.Contains("\"text\""));
        }
    }

    [Fact]
    public async Task Attached_picture_gets_into_the_project()
    {
        await using (Office _office = new Office())
        using (CompanyClient _client = _office.Client)
        {
            await _office.StartWorker();
            Assert.Null(await _client.SetProject(_repo, ""));
            byte[] _picture = { 137, 80, 78, 71, 0, 255, 13, 10 };
            string _number = (await _client.HandIn("logó.png", new MemoryStream(_picture), true)).No;
            _office.Claude.AdamScript.Enqueue(FakeClaude.Calls("work_assign", new { assignee = "balint", title = "Logó", details = "Tedd be", project = "demo" }));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
            _office.Claude.BalintScript.Enqueue(FakeClaude.Calls("document_copy", new { no = _number, path = "../logo.png" }));
            _office.Claude.BalintScript.Enqueue(FakeClaude.Calls("document_copy", new { no = _number, path = "img/logo.png" }));
            _office.Claude.BalintScript.Enqueue(FakeClaude.Says("Bekerült."));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Calls("office_post", new { kind = "result", text = "Kész", result_of = "2" }));
            _office.Claude.AdamScript.Enqueue(FakeClaude.Says("ok"));
            await _client.Request(new OwnerRequest("k", "Tedd be a logót", "", false, new List<string> { _number }));
            await Office.Until(() => _office.Work.Get(1)!.Status == WorkStatus.InOffice, "the code");
            Assert.Equal(new[] { "img/logo.png" }, (await _client.Details(1))!.Files);
            Assert.Equal(_picture, (await _client.WorkFile(1, "img/logo.png")).content);
        }
    }

    [Fact]
    public async Task Nothing_outside_the_copy_can_be_touched()
    {
        await using (Office _office = new Office())
        {
            CodeSpace _space = _enter(_office, "");
            Assert.False(File.Exists(Path.Combine(_space.Work, ".env")));
            File.CreateSymbolicLink(Path.Combine(_space.Work, "link"), _folder);
            foreach (string _path in new[] { "../x", "/etc/passwd", "a/../../x", ".git/config", ".GIT/hooks/x", "link/x", ".env", "src/.env.local", "id_rsa", "a//b", "a\\b", "" })
                Assert.Throws<CodeException>(() => _space.Write(_path, "x"));
            Assert.Throws<CodeException>(() => _space.Read("link/demo/.env", 1));
            _space.Write(".env.example", "A=");
            _space.Write("bin/kell.txt", "ezt ő írta");
            File.WriteAllText(Path.Combine(_space.Work, "szemet.log"), "a check left it here");
            Assert.True(_space.Commit("x"));
            Assert.Equal(".env.example\nbin/kell.txt", _space.Git("show", "--name-only", "--format=", "HEAD").Trim());
            Assert.False(_space.Commit("x"));
        }
    }

    [Fact]
    public async Task Edits_have_to_be_exact_and_search_finds()
    {
        await using (Office _office = new Office())
        {
            CodeSpace _space = _enter(_office, "");
            Assert.Throws<CodeException>(() => _space.Edit("hello.txt", "nincs", "x"));
            _space.Write("a.txt", "egy\negy\n");
            Assert.Throws<CodeException>(() => _space.Edit("a.txt", "egy", "x"));
            Assert.Contains("a.txt:1:egy", _space.Search("EGY"));
            Assert.Equal("Not found.", _space.Search("ilyen nincs"));
            Assert.Contains("+egy", _space.Diff());
            Assert.Contains("hello.txt", _space.List(null));
            _space.Delete("hello.txt");
            Assert.True(_space.Commit("x"));
            Assert.DoesNotContain("hello.txt", _space.Git("ls-files"));
        }
    }

    /// <summary>What was left there by a run that died doesn't count.</summary>
    [Fact]
    public async Task Half_done_work_goes_after_a_restart_and_the_next_round_builds_on_the_last()
    {
        await using (Office _office = new Office())
        {
            CodeSpace _space = _enter(_office, "");
            _space.Write("kész.txt", "1");
            _space.Commit("első");
            _space.Write("félkész.txt", "1");
            CodeSpace _next = _roomOf(_office).Enter(1, "demo", true);
            Assert.True(File.Exists(Path.Combine(_next.Work, "kész.txt")));
            Assert.False(File.Exists(Path.Combine(_next.Work, "félkész.txt")));
        }
    }

    [Fact]
    public async Task Files_come_out_byte_for_byte_and_deleted_ones_dont()
    {
        await using (Office _office = new Office())
        {
            CodeSpace _space = _enter(_office, "");
            byte[] _odd = { 0, 255, 13, 10, 200 };
            File.WriteAllBytes(Path.Combine(_space.Work, "kép és hang.bin"), _odd);
            _space.Touched.Add("kép és hang.bin");
            _space.Delete("hello.txt");
            Assert.Empty(_roomOf(_office).FilesOf(1));
            Assert.True(_space.Commit("x"));
            Assert.Equal(new[] { "kép és hang.bin" }, _roomOf(_office).FilesOf(1));
            Assert.Equal(_odd, _roomOf(_office).ReadFile(1, "kép és hang.bin"));
        }
    }

    [Fact]
    public async Task Check_is_walled_in()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "the walls are from macOS");
        await using (Office _office = new Office())
        {
            string _outside = Path.Combine(_folder, "canary.txt");
            File.WriteAllText(_outside, "CANARY");
            CodeSpace _space = _enter(_office, "sh probe.sh");
            _space.Write("probe.sh", $"cat '{_outside}'; echo x > '{_folder}/ki.txt'; echo x > be.txt && echo IN; env | grep -c ANTHROPIC; echo \"H=$HOME\"; /usr/bin/curl -s -m 5 http://example.com && echo NET; exit 3");
            CheckResult _result = _roomOf(_office).Check(_space, TestContext.Current.CancellationToken);
            Assert.False(_result.IsOk);
            Assert.DoesNotContain("CANARY", _result.Output);
            Assert.DoesNotContain("NET", _result.Output);
            Assert.Contains("IN\n0\nH=/private/tmp/ownco-", _result.Output);
            Assert.False(File.Exists(Path.Combine(_folder, "ki.txt")));
            Assert.False(_roomOf(_office).Show(1)?.IsCheckOk ?? false);
        }
    }

    [Fact]
    public async Task Check_cannot_run_forever()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "the walls are from macOS");
        await using (Office _office = new Office())
        {
            Sandbox _sandbox = new Sandbox(new WorkerOptions { CheckTimeoutMinutes = 0.02 });
            Stopwatch _clock = Stopwatch.StartNew();
            CheckResult _result = _sandbox.Run(_repo, "echo eleje; sleep 60 & sleep 60", TestContext.Current.CancellationToken);
            Assert.False(_result.IsOk);
            Assert.Contains("eleje", _result.Output);
            Assert.True(_clock.Elapsed < TimeSpan.FromSeconds(20));
        }
    }

    [Fact]
    public async Task Check_leaves_nothing_running_and_cannot_eat_the_memory()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "the walls are from macOS");
        Sandbox _sandbox = new Sandbox(new WorkerOptions { CheckMemoryMb = 300 });
        CheckResult _result = _sandbox.Run(_repo, "nohup sleep 61 >/dev/null 2>&1 & echo $!", TestContext.Current.CancellationToken);
        Assert.True(_result.IsOk, _result.Output);
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.DoesNotContain(Process.GetProcesses(), p => p.Id == int.Parse(_result.Output));

        Stopwatch _clock = Stopwatch.StartNew();
        _result = _sandbox.Run(_repo, "perl -e '$x = \"a\" x (600 * 1024 * 1024); sleep 30' & wait", TestContext.Current.CancellationToken);
        Assert.False(_result.IsOk);
        Assert.Contains("more than 300 MB", _result.Output);
        Assert.True(_clock.Elapsed < TimeSpan.FromSeconds(15));
    }

    private CodeSpace _enter(Office office, string check)
    {
        office.Work.Add(new NewWork("x", "", "office", "1") { Assignee = Staff.Adam });
        CodeRoom _room = _roomOf(office);
        Assert.Null(_room.SetProject(_repo, check));
        return _room.Enter(1, "demo", true);
    }

    private static CodeRoom _roomOf(Office office) => new CodeRoom(office.Db, new SetupStore(office.Options), new Sandbox(office.Options), office.Options);

    private string _git(params string[] args) => GitTool.Run(_repo, args);
}
