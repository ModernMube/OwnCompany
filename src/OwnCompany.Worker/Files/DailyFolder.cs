using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace OwnCompany.Worker.Files;

/// <summary>The office on the disk: one folder for each day, with the documents that came or were made on it.</summary>
public class DailyFolder
{
    private const string _unfinished = ".part";
    private const int _longestName = 100;
    private static readonly char[] _forbidden = { '/', '\\', ':', '*', '?', '"', '<', '>', '|' };
    private readonly string _root;
    private readonly OwnerTime _time;

    public DailyFolder(WorkerOptions options, OwnerTime time)
    {
        _root = options.OfficeFolder;
        _time = time;
    }

    /// <summary>Other accounts on this machine have no business in here.</summary>
    public string Today()
    {
        string _today = Path.Combine(_root, _time.ToLocal(DateTime.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(_today);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(_root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return _today;
    }

    /// <summary>For something that's still on its way. What a crash leaves behind is gone in a day.</summary>
    public string Unfinished() => Path.Combine(Today(), "." + Guid.NewGuid().ToString("N") + _unfinished);

    /// <summary>Today's folder with this name, or with a (2) after it if that's taken.</summary>
    public string FreePath(string name)
    {
        string _path = Path.Combine(Today(), name);
        string _start = Path.GetFileNameWithoutExtension(name);
        for (int i = 2; File.Exists(_path); i++) _path = Path.Combine(Today(), $"{_start} ({i}){Path.GetExtension(name)}");
        return _path;
    }

    /// <summary>Number first, then a name that every system takes. The name can come from a stranger.</summary>
    public static string NameOf(string no, string name)
    {
        IEnumerable<char> _allowed = name.Normalize(NormalizationForm.FormC).Select(c => char.IsControl(c) || _forbidden.Contains(c) ? ' ' : c);
        string _clean = string.Concat(_allowed).Trim(' ', '.');
        string _end = Path.GetExtension(_clean);
        if (_end.Length is < 2 or > 10) _end = "";
        string _start = string.Join(' ', _clean[..^_end.Length].Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (_start.Length > _longestName) _start = _start[.._longestName];
        if (_start != "" && char.IsHighSurrogate(_start[^1])) _start = _start[..^1];
        return $"{no.Replace('/', '-')} {_start.TrimEnd(' ', '.')}".TrimEnd() + _end;
    }

    public static string HashOf(string path)
    {
        using (FileStream _file = File.OpenRead(path)) return Convert.ToHexString(SHA256.HashData(_file));
    }

    /// <summary>Registered originals are write protected, so nobody changes them by accident.</summary>
    public static void Protect(string path) => File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);

    public static void Remove(string path)
    {
        if (!File.Exists(path)) return;
        File.SetAttributes(path, FileAttributes.Normal);
        File.Delete(path);
    }

    /// <summary>Clears away the leftovers and the days that got empty.</summary>
    public void Tidy()
    {
        if (!Directory.Exists(_root)) return;
        foreach (string _day in Directory.GetDirectories(_root))
        {
            if (!DateTime.TryParseExact(Path.GetFileName(_day), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) continue;
            foreach (string _old in Directory.GetFiles(_day, ".*" + _unfinished))
                if (File.GetLastWriteTimeUtc(_old) < DateTime.UtcNow.AddDays(-1)) Remove(_old);
            if (_day == Today() || Directory.EnumerateFileSystemEntries(_day).Any(f => Path.GetFileName(f) != ".DS_Store")) continue;
            Directory.Delete(_day, true);
        }
    }
}
