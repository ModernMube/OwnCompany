using System.Diagnostics;

namespace OwnCompany.Worker.Setup;

/// <summary>The place of the bot token, the Google sign-in and the NAS password: the macOS Keychain, elsewhere a file only this user can read.</summary>
public class Secrets
{
    private readonly WorkerOptions _options;

    public Secrets(WorkerOptions options) { _options = options; }

    private bool _usesKeychain => OperatingSystem.IsMacOS() && _options.KeychainName != "";

    public string? Read(string name)
    {
        if (!_usesKeychain) return File.Exists(_file(name)) && File.ReadAllText(_file(name)) is { Length: > 0 } _text ? _text : null;
        (int _code, string _output) = _security($"find-generic-password -s \"{_options.KeychainName}\" -a {name} -w\n");
        return _code == 0 && _output != "" ? _output : null;
    }

    /// <summary>Empty value means we forget it. It travels on stdin, on the command line other programs could see it.</summary>
    public void Save(string name, string value)
    {
        if (_usesKeychain)
        {
            (int _code, string _) = _security($"add-generic-password -U -s \"{_options.KeychainName}\" -a {name} -w \"{value}\"\n");
            if (_code != 0) throw new InvalidOperationException("The Keychain didn't take the secret, code " + _code);
            return;
        }
        FileStreamOptions _new = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) _new.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (StreamWriter _writer = new StreamWriter(_file(name), _new)) _writer.Write(value);
    }

    private string _file(string name) => Path.Combine(_options.DataFolder, name + ".secret");

    private static (int, string) _security(string command)
    {
        ProcessStartInfo _info = new ProcessStartInfo("/usr/bin/security", new[] { "-i" });
        _info.RedirectStandardInput = true;
        _info.RedirectStandardOutput = true;
        _info.RedirectStandardError = true;
        using (Process _process = Process.Start(_info)!)
        {
            _process.StandardInput.Write(command);
            _process.StandardInput.Close();
            string _output = _process.StandardOutput.ReadToEnd().Trim();
            string _error = _process.StandardError.ReadToEnd();
            _process.WaitForExit();
            return (_error.Contains("returned") ? 1 : _process.ExitCode, _output);
        }
    }
}
