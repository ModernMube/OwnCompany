using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using OwnCompany.Core;
using OwnCompany.Worker.Setup;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Worker.Code;

/// <summary>It can't be done, and the message says why. Goes back to the model or to the owner.</summary>
public class CodeException : Exception
{
    public CodeException(string message) : base(message) { }
}

/// <summary>
/// Where Bálint works. Every task gets its own copy of the project with a branch in it, the owner's folder is only read. Nothing gets back
/// there until the owner takes it over, and then only as a new branch. Uncommitted and ignored files, a .env for example, never come here.
/// </summary>
public class CodeRoom
{
    private const int _longestDiff = 60_000;
    private readonly CompanyDb _db;
    private readonly SetupStore _setup;
    private readonly Sandbox _sandbox;
    private readonly string _folder;

    /// <summary>A line of CodeJobs.</summary>
    private record Job(long WorkItemId, string Project, string Path, string Branch, string Base, string Check, bool? IsCheckOk, string CheckOutput);

    public CodeRoom(CompanyDb db, SetupStore setup, Sandbox sandbox, WorkerOptions options)
    {
        _db = db;
        _setup = setup;
        _sandbox = sandbox;
        _folder = Path.Combine(options.DataFolder, "code");
    }

    public List<CodeProject> Projects => _setup.Data.Projects;

    /// <summary>What the owner set. Null if it's fine, otherwise what's wrong with it.</summary>
    public string? SetProject(string path, string check)
    {
        string _path = Path.TrimEndingDirectorySeparator(path.Trim());
        string _check = check.Trim();
        if (!Path.IsPathRooted(_path) || !Directory.Exists(_path)) return Texts.StyleNoFolder;
        if (!Path.Exists(Path.Combine(_path, ".git"))) return Texts.CodeNoGit;
        if (_check.Length > 300 || _check.Contains('\n')) return Texts.CodeLongCheck;
        string _name = Path.GetFileName(_path);
        if (Projects.Any(p => p.Path != _path && p.Name.Equals(_name, StringComparison.OrdinalIgnoreCase))) return string.Format(Texts.CodeSameName, _name);
        CodeProject _new = new CodeProject(_name, _path, _check);
        _setup.Change(s => s with { Projects = s.Projects.Where(p => p.Path != _path).Append(_new).OrderBy(p => p.Name).ToList() });
        return null;
    }

    public void ForgetProject(string name) => _setup.Change(s => s with { Projects = s.Projects.Where(p => p.Name != name).ToList() });

    /// <summary>Which project a task is about, null if there's no code in it yet.</summary>
    public string? ProjectOf(long taskId) => _job(taskId)?.Project;

    /// <summary>Makes the copy, or goes on in the one we have. With isFresh, what was left there half done goes.</summary>
    public CodeSpace Enter(long taskId, string project, bool isFresh)
    {
        CodeProject _project = Projects.FirstOrDefault(p => p.Name == project) ?? throw new CodeException(string.Format(Texts.CodeUnknown, project));
        if (_job(taskId) is { } _old && Directory.Exists(_workOf(taskId)))
        {
            CodeSpace _space = _open(_old, _project);
            if (isFresh)
            {
                _space.Git("reset", "--hard", "-q");
                _space.Git("clean", "-fdq");
            }
            return _space;
        }

        _delete(taskId);
        Directory.CreateDirectory(_workOf(taskId));
        string _git = _gitOf(taskId);
        string _branch = $"feladat-{taskId}";
        GitTool.Run(null, "init", "-q", "--bare", "--template=", _git);
        try
        {
            GitTool.Run(null, "--git-dir=" + _git, "fetch", "-q", "--no-tags", "--no-recurse-submodules", _project.Path, "HEAD");
        }
        catch (CodeException)
        {
            throw new CodeException(string.Format(Texts.CodeNoCommit, project));
        }
        string _base = GitTool.Run(null, "--git-dir=" + _git, "rev-parse", "FETCH_HEAD").Trim();
        Job _new = new Job(taskId, project, _project.Path, _branch, _base, _project.Check, null, "");
        CodeSpace _fresh = _open(_new, _project);
        _fresh.Git("checkout", "-q", "-b", _branch, _base);
        _db.Exec("INSERT OR REPLACE INTO CodeJobs(WorkItemId, Project, Path, Branch, Base, CheckCommand, CheckOk, CheckOutput) VALUES($id, $project, $path, $branch, $base, $check, NULL, '')",
            ("$id", taskId), ("$project", project), ("$path", _project.Path), ("$branch", _branch), ("$base", _base), ("$check", _project.Check));
        return _fresh;
    }

    /// <summary>Runs the owner's command. How it went is written down here, so nobody has to take Bálint's word for it.</summary>
    public CheckResult Check(CodeSpace space, CancellationToken token)
    {
        if (space.Project.Check == "") throw new CodeException("the owner gave no command for this project, so it can't be tried. Say that in your answer");
        CheckResult _result = _sandbox.Run(space.Work, space.Project.Check, token);
        _db.Exec("UPDATE CodeJobs SET CheckCommand=$check, CheckOk=$ok, CheckOutput=$output WHERE WorkItemId=$id",
            ("$check", space.Project.Check), ("$ok", _result.IsOk), ("$output", _result.Output), ("$id", space.TaskId));
        return _result;
    }

    /// <summary>The code moved on, so the last check says nothing about it any more.</summary>
    public void ForgetCheck(long taskId) => _db.Exec("UPDATE CodeJobs SET CheckOk=NULL, CheckOutput='' WHERE WorkItemId=$id", ("$id", taskId));

    /// <summary>For the owner's desk. Null if there's no code, or nothing changed in it.</summary>
    public CodeWork? Show(long taskId)
    {
        if (_job(taskId) is not { } _of || !Directory.Exists(_gitOf(taskId))) return null;
        CodeSpace _space = _open(_of, new CodeProject(_of.Project, _of.Path, _of.Check));
        List<CodeFile> _files = new List<CodeFile>();
        string _list = _space.Git("diff", "--no-ext-diff", "--no-textconv", "--no-renames", "--numstat", _of.Base, "HEAD");
        foreach (string _line in _list.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] _cells = _line.Split('\t', 3);
            int.TryParse(_cells[0], out int _added);
            int.TryParse(_cells[1], out int _removed);
            string _diff = _space.Git("diff", "--no-ext-diff", "--no-textconv", "--no-renames", "--no-color", _of.Base, "HEAD", "--", ":(literal)" + _cells[2]);
            int _start = _diff.IndexOf("\n@@", StringComparison.Ordinal);
            if (_start >= 0) _diff = _diff[(_start + 1)..];
            _files.Add(new CodeFile(_cells[2], _added, _removed, _diff.Cut(_longestDiff, "\n...")));
        }
        return _files.Count == 0 ? null : new CodeWork(_of.Project, _of.Branch, _files, _of.Check, _of.IsCheckOk, _of.CheckOutput);
    }

    /// <summary>Paths of what he wrote for this task, without the ones he deleted.</summary>
    public List<string> FilesOf(long taskId)
    {
        if (_job(taskId) is not { } _of || !Directory.Exists(_gitOf(taskId))) return new List<string>();
        string _names = GitTool.Run(null, "--git-dir=" + _gitOf(taskId), "diff", "--no-renames", "--diff-filter=d", "--name-only", "-z", _of.Base, _of.Branch);
        return _names.Split('\0', StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    /// <summary>One of those, as he handed it in.</summary>
    public byte[] ReadFile(long taskId, string path)
        => GitTool.Bytes("--git-dir=" + _gitOf(taskId), "cat-file", "blob", $"{_job(taskId)!.Branch}:{path}");

    /// <summary>Puts the branch into the owner's repository. Their files and the branch they're on stay as they are. Returns the name it got.</summary>
    public string HandOver(long taskId)
    {
        if (_job(taskId) is not { } _of || !Directory.Exists(_gitOf(taskId))) throw new CodeException(Texts.CodeGone);
        if (!Directory.Exists(_of.Path)) throw new CodeException(Texts.StyleNoFolder);
        string _name = _of.Branch;
        for (int i = 2; GitTool.Run(null, "-C", _of.Path, "branch", "--list", _name).Trim() != ""; i++) _name = $"{_of.Branch}-{i}";
        GitTool.Run(null, "-C", _of.Path, "fetch", "-q", "--no-tags", "--no-recurse-submodules", "--no-write-fetch-head", "--no-auto-maintenance",
            _gitOf(taskId), $"refs/heads/{_of.Branch}:refs/heads/{_name}");
        return _name;
    }

    /// <summary>Copies of finished tasks go.</summary>
    public void Clean()
    {
        List<long> _finished = _db.Query("SELECT j.WorkItemId FROM CodeJobs j JOIN WorkItems w ON w.Id=j.WorkItemId WHERE w.Status IN ('Closed', 'Rejected')", r => r.GetInt64(0));
        foreach (long _id in _finished)
        {
            _delete(_id);
            _db.Exec("DELETE FROM CodeJobs WHERE WorkItemId=$id", ("$id", _id));
        }
    }

    private string _workOf(long id) => Path.Combine(_folder, id.ToString(), "work");
    private string _gitOf(long id) => Path.Combine(_folder, id.ToString(), "git");

    private CodeSpace _open(Job job, CodeProject project)
        => new CodeSpace(job.WorkItemId, project, _workOf(job.WorkItemId), _gitOf(job.WorkItemId), job.Base);

    private void _delete(long id)
    {
        string _path = Path.Combine(_folder, id.ToString());
        if (Directory.Exists(_path)) Directory.Delete(_path, true);
    }

    private Job? _job(long id)
        => _db.Query("SELECT WorkItemId, Project, Path, Branch, Base, CheckCommand, CheckOk, CheckOutput FROM CodeJobs WHERE WorkItemId=$id", r => new Job(
            r.GetInt64(0),
            r.GetString(1),
            r.GetString(2),
            r.GetString(3),
            r.GetString(4),
            r.GetString(5),
            r.IsDBNull(6) ? null : r.GetBoolean(6),
            r.GetString(7)), ("$id", id)).FirstOrDefault();
}

/// <summary>Calls git without anybody's settings: no hooks, no filters, no helpers that could start something else.</summary>
public static class GitTool
{
    private static readonly string[] _ownSettings =
    {
        "-c", "core.hooksPath=/dev/null",
        "-c", "core.fsmonitor=false",
        "-c", "core.symlinks=false",
        "-c", "core.quotepath=false",
        "-c", "core.precomposeunicode=true",
        "-c", "commit.gpgsign=false",
    };

    public static string Run(string? folder, params string[] args) => Encoding.UTF8.GetString(_run(folder, args));

    /// <summary>For files, those can be in any encoding.</summary>
    public static byte[] Bytes(params string[] args) => _run(null, args);

    private static byte[] _run(string? folder, string[] args)
    {
        ProcessStartInfo _info = new ProcessStartInfo("git", _ownSettings.Concat(args));
        _info.RedirectStandardOutput = true;
        _info.RedirectStandardError = true;
        if (folder != null) _info.WorkingDirectory = folder;
        foreach (string _name in _info.Environment.Keys.Where(k => k.StartsWith("GIT_")).ToList()) _info.Environment.Remove(_name);
        _info.Environment["GIT_CONFIG_GLOBAL"] = "/dev/null";
        _info.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        _info.Environment["GIT_TERMINAL_PROMPT"] = "0";
        _info.Environment["LC_ALL"] = "C";
        using (MemoryStream _output = new MemoryStream())
        using (Process _git = Process.Start(_info)!)
        {
            Task<string> _errors = _git.StandardError.ReadToEndAsync();
            Task _copying = _git.StandardOutput.BaseStream.CopyToAsync(_output);
            if (!_git.WaitForExit(TimeSpan.FromMinutes(2)))
            {
                _git.Kill(true);
                throw new CodeException("git takes too long");
            }
            if (_git.ExitCode != 0) throw new CodeException("git: " + _errors.Result.Trim());
            _copying.Wait();
            return _output.ToArray();
        }
    }

    /// <summary>The owner's own name for the commits, this is the only time we look at their settings.</summary>
    public static string OwnerSetting(string repository, string name)
    {
        ProcessStartInfo _info = new ProcessStartInfo("git", new[] { "-C", repository, "config", name });
        _info.RedirectStandardOutput = true;
        _info.RedirectStandardError = true;
        using (Process _git = Process.Start(_info)!)
        {
            string _value = _git.StandardOutput.ReadToEnd().Trim();
            _git.WaitForExit();
            return _value;
        }
    }
}
