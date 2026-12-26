using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace OwnCompany.Worker.Code;

public record CheckResult(bool IsOk, string Output);

/// <summary>
/// Runs a project's check where it can't do harm, for the code in it was written by a model. macOS holds the walls: it can write only into the
/// copy and a temp folder, can't read the owner's files, and there's no internet, no keychain and no other program within reach.
/// </summary>
public class Sandbox
{
    private const int _longestOutput = 6000;

    /// <summary>What the usual toolchains need from the owner's folder. Read only, and there are no passwords in these.</summary>
    private static readonly string[] _toolchains = { ".nuget/packages", ".dotnet", ".cargo/bin", ".cargo/registry", ".cargo/git", ".cargo/config.toml", ".rustup", "go/pkg" };
    private readonly WorkerOptions _options;

    public Sandbox(WorkerOptions options) { _options = options; }

    public CheckResult Run(string folder, string command, CancellationToken token)
    {
        if (!OperatingSystem.IsMacOS()) throw new CodeException("running code only works on macOS for now. Say in your answer that it wasn't tried");
        string _temp = "/private/tmp/ownco-" + Guid.NewGuid().ToString("N")[..12];
        Directory.CreateDirectory(_temp, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        try
        {
            string _output = Path.Combine(_temp, "check-output");
            ProcessStartInfo _info = new ProcessStartInfo("/usr/bin/sandbox-exec") { WorkingDirectory = folder, UseShellExecute = false };
            //Into a file, so whatever the check leaves running can't hold us up
            foreach (string _arg in new[] { "-p", _walls(_real(folder), _temp), "/bin/sh", "-c", "exec >\"$0\" 2>&1 </dev/null; ulimit -c 0; ulimit -f 8388608; eval \"$1\"", _output, command }) _info.ArgumentList.Add(_arg);
            _setEnvironment(_info, _temp);
            using (Process _check = Process.Start(_info)!)
            using (token.Register(() => { if (!_check.HasExited) _check.Kill(true); }))
            {
                bool _isDone = _check.WaitForExit(TimeSpan.FromMinutes(_options.CheckTimeoutMinutes));
                if (!_isDone) _check.Kill(true);
                token.ThrowIfCancellationRequested();
                string _text = _tail(_output);
                return _isDone ? new CheckResult(_check.ExitCode == 0, _text == "" ? $"exit code {_check.ExitCode}" : _text) : new CheckResult(false, _text + $"\n[stopped after {_options.CheckTimeoutMinutes} minutes]");
            }
        }
        finally
        {
            try { Directory.Delete(_temp, true); }
            catch (IOException) { }
        }
    }

    private static void _setEnvironment(ProcessStartInfo info, string temp)
    {
        string _home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        info.Environment.Clear();
        info.Environment["PATH"] = $"/usr/local/share/dotnet:{_home}/.dotnet:/opt/homebrew/bin:/usr/local/bin:{_home}/.cargo/bin:/usr/bin:/bin:/usr/sbin:/sbin";
        info.Environment["HOME"] = temp;
        info.Environment["TMPDIR"] = temp + "/";
        info.Environment["LANG"] = "en_US.UTF-8";
        info.Environment["CI"] = "true";
        info.Environment["NUGET_PACKAGES"] = _home + "/.nuget/packages";
        info.Environment["CARGO_HOME"] = _home + "/.cargo";
        info.Environment["RUSTUP_HOME"] = _home + "/.rustup";
        info.Environment["CARGO_NET_OFFLINE"] = "true";
        info.Environment["GOMODCACHE"] = _home + "/go/pkg/mod";
        info.Environment["GOPROXY"] = "off";
        //No servers that would stay behind, and nothing that would want the internet
        info.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        info.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
        info.Environment["UseSharedCompilation"] = "false";
        info.Environment["NuGetAudit"] = "false";
        info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        info.Environment["DOTNET_NOLOGO"] = "1";
        info.Environment["DOTNET_GENERATE_ASPNET_CERTIFICATE"] = "false";
    }

    /// <summary>The last rule that fits wins.</summary>
    private static string _walls(string work, string temp)
    {
        string _home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string _tools = string.Join(' ', _toolchains.Select(t => $"(subpath {_quoted(Path.Combine(_home, t))})"));
        string _ours = $"(subpath {_quoted(work)}) (subpath {_quoted(temp)}) (subpath \"/private/tmp/.dotnet\")";
        return $"""
            (version 1)
            (allow default)
            (deny network*)
            (allow network* (local ip "localhost:*"))
            (allow network-outbound (remote ip "localhost:*") (subpath {_quoted(temp)}))
            (allow network-bind (subpath {_quoted(temp)}))
            (deny file-write*)
            (allow file-write* {_ours} (literal "/dev/null") (literal "/dev/tty") (literal "/dev/dtracehelper"))
            (deny file-read-data (subpath "/Users") (subpath "/Volumes") (subpath "/private/tmp") (subpath "/private/var/folders") (subpath {_quoted(_home)}))
            (allow file-read-data {_tools} {_ours})
            (deny mach-lookup)
            (deny job-creation)
            (deny lsopen)
            (deny appleevent-send)
            (deny process-info*)
            (allow process-info* (target self) (target same-sandbox))
            (deny signal)
            (allow signal (target same-sandbox))
            """;
    }

    private static string _quoted(string path) => "\"" + path.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    /// <summary>The walls go by real paths, and on a Mac /var and /tmp are links.</summary>
    private static string _real(string path) => Regex.Replace(path, "^/(var|tmp)/", "/private/$1/");

    private static string _tail(string path)
    {
        if (!File.Exists(path) || new FileInfo(path).LinkTarget != null) return "";
        using (FileStream _file = File.OpenRead(path))
        {
            _file.Seek(-Math.Min(_file.Length, _longestOutput * 2), SeekOrigin.End);
            byte[] _raw = new byte[_longestOutput * 2];
            int _count = _file.ReadAtLeast(_raw, _raw.Length, false);
            string _text = Regex.Replace(Encoding.UTF8.GetString(_raw, 0, _count), @"\x1B\[[0-9;?]*[A-Za-z]", "").Trim();
            return _text.Length > _longestOutput ? "..." + _text[^_longestOutput..] : _text;
        }
    }
}
