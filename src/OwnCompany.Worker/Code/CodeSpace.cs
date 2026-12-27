using System.Text;
using System.Text.RegularExpressions;
using OwnCompany.Core;

namespace OwnCompany.Worker.Code;

/// <summary>
/// One copy of a project. Every path is checked here: it can't leave the copy, not through a link either, and git's own files are out of
/// reach, those aren't even in the same folder.
/// </summary>
public class CodeSpace
{
    private const int _longestPart = 16_000;
    private const int _biggestFile = 1_000_000;
    private const int _biggestTaken = 20_000_000;
    private readonly string _git;
    private readonly string _base;

    public long TaskId { get; }
    public CodeProject Project { get; }
    public string Work { get; }

    /// <summary>What he wrote in this run. Only these get committed, what the check leaves behind doesn't.</summary>
    public HashSet<string> Touched { get; } = new HashSet<string>();

    public CodeSpace(long taskId, CodeProject project, string work, string git, string baseCommit)
    {
        TaskId = taskId;
        Project = project;
        Work = work;
        _git = git;
        _base = baseCommit;
    }

    public string Git(params string[] args) => GitTool.Run(Work, new[] { "--git-dir=" + _git, "--work-tree=" + Work }.Concat(args).ToArray());

    /// <summary>If there are too many files, just the folders with a count.</summary>
    public string List(string? folder)
    {
        string _under = folder == null || folder.Trim() is "." or "/" or "" ? "" : _checked(folder.TrimEnd('/')) + "/";
        List<string> _files = Git("ls-files", "-z", "--cached", "--others", "--exclude-standard").Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Where(f => f.StartsWith(_under, StringComparison.Ordinal) && File.Exists(Path.Combine(Work, f))).Distinct().Order(StringComparer.Ordinal).ToList();
        if (_files.Count == 0) return "Nothing there.";
        if (_files.Count <= 300) return string.Join("\n", _files);

        string _folderOf(string file)
        {
            int _end = file.IndexOf('/', _under.Length);
            return _end < 0 ? file : file[..(_end + 1)];
        }
        IEnumerable<string> _lines = _files.GroupBy(_folderOf).Take(300).Select(g => g.Key.EndsWith('/') ? $"{g.Key} ({g.Count()} files)" : g.Key);
        return "Too many files, ask for one of these folders:\n" + string.Join("\n", _lines);
    }

    public string Read(string path, int from)
    {
        string[] _lines = _load(path).text.Split('\n');
        if (from < 1 || from > _lines.Length) throw new CodeException($"it has {_lines.Length} lines");
        StringBuilder _text = new StringBuilder();
        int i = from - 1;
        for (; i < _lines.Length && _text.Length < _longestPart; i++) _text.Append(_lines[i].Cut(2000, "[cut]")).Append('\n');
        return $"{path}, lines {from}-{i} of {_lines.Length}\n{_text}";
    }

    public string Search(string words)
    {
        string _found;
        try
        {
            _found = Git("grep", "-n", "-I", "-i", "-F", "--untracked", "--max-count=20", "-e", words);
        }
        catch (CodeException ex) when (ex.Message == "git: ")
        {
            return "Not found.";
        }
        string[] _lines = _found.Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(l => !_isSecret(l.Split(':')[0])).ToArray();
        string _text = string.Join("\n", _lines.Take(80).Select(l => l.Cut(240)));
        return _lines.Length > 80 ? _text + $"\n({_lines.Length - 80} more)" : _text;
    }

    public void Write(string path, string text)
    {
        string _clean = _checked(path);
        string _full = Path.Combine(Work, _clean);
        if (Directory.Exists(_full)) throw new CodeException("that's a folder");
        bool _hasBom = false;
        if (File.Exists(_full))
        {
            (string _old, _hasBom, bool _isCrlf) = _load(path);
            if (_isCrlf) text = text.ReplaceLineEndings("\r\n");
        }
        _store(_clean, text, _hasBom);
    }

    public void Edit(string path, string oldText, string newText)
    {
        (string _text, bool _hasBom, bool _isCrlf) = _load(path);
        string _old = oldText.ReplaceLineEndings("\n");
        int _at = _text.IndexOf(_old, StringComparison.Ordinal);
        if (_at < 0) throw new CodeException("old_text isn't in the file. Copy it exactly, with the spaces");
        if (_text.IndexOf(_old, _at + 1, StringComparison.Ordinal) >= 0) throw new CodeException("old_text is there more than once, take more lines around it");
        string _new = _text[.._at] + newText.ReplaceLineEndings("\n") + _text[(_at + _old.Length)..];
        _store(_checked(path), _isCrlf ? _new.Replace("\n", "\r\n") : _new, _hasBom);
    }

    public void Delete(string path)
    {
        string _clean = _checked(path);
        if (!File.Exists(Path.Combine(Work, _clean))) throw new CodeException("no such file");
        File.Delete(Path.Combine(Work, _clean));
        Touched.Add(_clean);
    }

    /// <summary>A file from outside, any kind. Only the program calls it, with one the owner gave.</summary>
    public void Take(string file, string path)
    {
        string _clean = _checked(path);
        string _full = Path.Combine(Work, _clean);
        if (Directory.Exists(_full)) throw new CodeException("that's a folder, give the name of the file too");
        if (new FileInfo(file).Length > _biggestTaken) throw new CodeException("this file is too big for a project");
        Directory.CreateDirectory(Path.GetDirectoryName(_full)!);
        File.WriteAllBytes(_full, File.ReadAllBytes(file));
        Touched.Add(_clean);
    }

    /// <summary>Everything that changed in this task so far.</summary>
    public string Diff()
    {
        foreach (string _new in Touched.Where(f => File.Exists(Path.Combine(Work, f)))) Git("add", "-f", "-N", "--", ":(literal)" + _new);
        string _diff = Git("diff", "--no-ext-diff", "--no-textconv", "--no-color", _base, "--");
        return _diff == "" ? "Nothing changed yet." : _diff.Cut(_longestPart * 2, "\n[the rest is cut]");
    }

    /// <summary>In the owner's name, it's their repository. False if there was nothing to commit.</summary>
    public bool Commit(string message)
    {
        if (Touched.Count == 0) return false;
        Git("reset", "-q");
        foreach (string _file in Touched)
        {
            if (File.Exists(Path.Combine(Work, _checked(_file)))) Git("add", "-f", "--", ":(literal)" + _file);
            else Git("rm", "-q", "--cached", "--ignore-unmatch", "--", ":(literal)" + _file);
        }
        if (Git("diff", "--cached", "--name-only", "HEAD") == "") return false;
        string _name = GitTool.OwnerSetting(Project.Path, "user.name");
        string _mail = GitTool.OwnerSetting(Project.Path, "user.email");
        if (_name == "") _name = "OwnCompany";
        if (_mail == "") _mail = "owner@localhost";
        Git("-c", "user.name=" + _name, "-c", "user.email=" + _mail, "commit", "-q", "--no-verify", "-m", message);
        Touched.Clear();
        return true;
    }

    /// <summary>The path as git knows it. Throws if it points anywhere else than into the copy.</summary>
    private string _checked(string path)
    {
        string[] _parts = path.Trim().Split('/');
        if (_parts.Length > 1 && _parts[0] == ".") _parts = _parts[1..];
        bool _isOdd = path.Contains('\\') || path.Any(char.IsControl);
        if (_isOdd || _parts.Any(p => p is "" or "." or ".." || p.Trim() != p || p.Equals(".git", StringComparison.OrdinalIgnoreCase)))
            throw new CodeException("give the path from the project's folder, like src/Program.cs");
        string _at = Work;
        foreach (string _part in _parts)
        {
            _at = Path.Combine(_at, _part);
            if (new FileInfo(_at).LinkTarget != null) throw new CodeException("that's a link, those can't be followed");
        }
        string _clean = string.Join('/', _parts);
        if (_isSecret(_clean)) throw new CodeException("files with keys and passwords are off limits");
        return _clean;
    }

    private static bool _isSecret(string path)
    {
        const string _names = @"^(\.env(?!\.(example|sample|template)$)(\..*)?|id_(rsa|dsa|ecdsa|ed25519).*|\.npmrc|\.netrc|.*\.(pem|key|p12|pfx|keystore|jks))$";
        return Regex.IsMatch(Path.GetFileName(path), _names, RegexOptions.IgnoreCase);
    }

    /// <summary>Lines end in \n here, whatever the file has.</summary>
    private (string text, bool hasBom, bool isCrlf) _load(string path)
    {
        FileInfo _file = new FileInfo(Path.Combine(Work, _checked(path)));
        if (!_file.Exists) throw new CodeException("no such file");
        if (_file.Length > _biggestFile) throw new CodeException("this file is too big");
        byte[] _raw = File.ReadAllBytes(_file.FullName);
        bool _hasBom = _raw.AsSpan().StartsWith(Encoding.UTF8.Preamble);
        try
        {
            string _text = new UTF8Encoding(false, true).GetString(_hasBom ? _raw.AsSpan(3) : _raw);
            if (_text.Contains('\0')) throw new CodeException("this isn't a text file");
            return (_text.Replace("\r\n", "\n"), _hasBom, _text.Contains("\r\n"));
        }
        catch (DecoderFallbackException)
        {
            throw new CodeException("this isn't a UTF-8 text file");
        }
    }

    private void _store(string path, string text, bool hasBom)
    {
        if (text.Length > _biggestFile) throw new CodeException("that's too long for one file");
        string _full = Path.Combine(Work, path);
        Directory.CreateDirectory(Path.GetDirectoryName(_full)!);
        File.WriteAllText(_full, text, new UTF8Encoding(hasBom));
        Touched.Add(path);
    }
}
