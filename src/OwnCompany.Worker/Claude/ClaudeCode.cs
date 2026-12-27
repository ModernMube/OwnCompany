using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using OwnCompany.Core;

namespace OwnCompany.Worker.Claude;

/// <summary>
/// The official Claude Code program, signed in by the owner with their own subscription. We never see the sign-in itself,
/// Claude Code keeps that. API keys and Console sign-ins are hidden from it, so nothing can end up on a pay-per-use bill.
/// </summary>
public class ClaudeCode
{
    private readonly WorkerOptions _options;
    private readonly ILogger<ClaudeCode> _log;
    private readonly SemaphoreSlim _oneCheck = new SemaphoreSlim(1);
    private ClaudeStatus _last = new ClaudeStatus(ClaudeState.Missing);
    private DateTime _checked;
    private Process? _login;
    private string? _loginError;

    public ClaudeCode(WorkerOptions options, ILogger<ClaudeCode> log)
    {
        _options = options;
        _log = log;
    }

    public async Task<ClaudeStatus> Status(bool fresh)
    {
        await _oneCheck.WaitAsync();
        try
        {
            if (fresh || DateTime.UtcNow - _checked > TimeSpan.FromMinutes(1) || _last.State != ClaudeState.Ready) _last = await _check();
            _checked = DateTime.UtcNow;
            return _last;
        }
        finally
        {
            _oneCheck.Release();
        }
    }

    /// <summary>Opens the browser for the owner. The status turns Ready once they are through.</summary>
    public void StartSignIn()
    {
        if (_login is { HasExited: false } || _find() == null) return;
        _loginError = null;
        _login = Start("auth", "login", "--claudeai");
        _ = _watchSignIn(_login);
    }

    /// <summary>Starts it in an empty folder, so it doesn't pick up any project's instructions.</summary>
    public Process Start(params string[] args)
    {
        string _home = Path.Combine(_options.DataFolder, "claude");
        string _noConsole = Path.Combine(_home, "no-console");
        string _desk = Path.Combine(_home, "desk");
        Directory.CreateDirectory(_noConsole);
        Directory.CreateDirectory(_desk);

        ProcessStartInfo _info = new ProcessStartInfo(_find() ?? throw new FileNotFoundException("Claude Code is not installed"), args);
        _info.WorkingDirectory = _desk;
        _info.RedirectStandardInput = true;
        _info.RedirectStandardOutput = true;
        _info.RedirectStandardError = true;
        _info.CreateNoWindow = true;
        foreach (string _name in _info.Environment.Keys.Where(k => k.StartsWith("ANTHROPIC_") || k.StartsWith("CLAUDE") && k != "CLAUDE_CONFIG_DIR").ToList())
            _info.Environment.Remove(_name);
        _info.Environment["ANTHROPIC_CONFIG_DIR"] = _noConsole;
        _info.Environment["CLAUDE_CODE_DISABLE_AUTO_MEMORY"] = "1";
        return Process.Start(_info)!;
    }

    private async Task _watchSignIn(Process login)
    {
        try
        {
            using (CancellationTokenSource _clock = new CancellationTokenSource(TimeSpan.FromMinutes(10)))
            {
                Task<string> _output = login.StandardOutput.ReadToEndAsync(_clock.Token);
                Task<string> _errors = login.StandardError.ReadToEndAsync(_clock.Token);
                await Task.WhenAll(_output, _errors, login.WaitForExitAsync(_clock.Token));
                if (login.ExitCode != 0) _loginError = Texts.SignInFailed;
            }
        }
        catch (OperationCanceledException)
        {
            login.Kill(true);
            _loginError = Texts.SignInFailed;
        }
    }

    private async Task<ClaudeStatus> _check()
    {
        if (_find() == null) return new ClaudeStatus(ClaudeState.Missing);
        if (_login is { HasExited: false }) return new ClaudeStatus(ClaudeState.SigningIn);
        try
        {
            using (CancellationTokenSource _clock = new CancellationTokenSource(TimeSpan.FromSeconds(8)))
            using (Process _process = Start("auth", "status"))
            {
                _process.StandardInput.Close();
                Task<string> _errors = _process.StandardError.ReadToEndAsync(_clock.Token);
                JsonNode _json = JsonNode.Parse(await _process.StandardOutput.ReadToEndAsync(_clock.Token))!;
                await _errors;
                if (_json["loggedIn"]?.GetValue<bool>() != true || _json["authMethod"]?.ToString() != "claude.ai")
                    return new ClaudeStatus(ClaudeState.SignedOut, Error: _loginError);

                string? _plan = _json["subscriptionType"]?.ToString();
                DateTime? _ends = _json["loginExpiresAt"] is { } _date ? _date.GetValue<DateTime>().ToUniversalTime() : null;
                return new ClaudeStatus(_plan is null or "free" ? ClaudeState.NoSubscription : ClaudeState.Ready, _plan, _ends);
            }
        }
        catch (Exception ex) when (ex is JsonException or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            _log.LogWarning("Claude Code gave no usable status: {Error}", ex.Message);
            return new ClaudeStatus(ClaudeState.SignedOut, Error: _loginError);
        }
    }

    /// <summary>An app started from the Dock gets a bare PATH, so the usual places are checked first.</summary>
    private string? _find()
    {
        if (_options.ClaudePath != null) return File.Exists(_options.ClaudePath) ? _options.ClaudePath : null;

        string _file = OperatingSystem.IsWindows() ? "claude.exe" : "claude";
        string _home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new[] { Path.Combine(_home, ".local", "bin"), "/opt/homebrew/bin", "/usr/local/bin" }
            .Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            .Select(f => Path.Combine(f, _file)).FirstOrDefault(File.Exists);
    }
}
