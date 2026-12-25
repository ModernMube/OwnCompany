using System.Diagnostics;

namespace OwnCompany.Worker.Relay;

/// <summary>
/// Keeps an SSH port forward open to the VPS. We dial out, so nothing has to be opened at home.
/// Runs the system's own ssh: SSH.NET lost connections when two requests came in at the same moment.
/// </summary>
public class SshTunnel : BackgroundService
{
    private readonly RelayLink _link;
    private readonly ILogger<SshTunnel> _log;
    private string _lastError = "";

    public SshTunnel(WorkerOptions options, ILogger<SshTunnel> log)
    {
        _link = options.Relay;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_link.SshHost == "")
        {
            _log.LogInformation("No SSH host set, expecting the relay on local port {Port}", _link.LocalPort);
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await _holdOpen(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _log.LogError("Could not start ssh: {Error}", ex.Message);
            }
            await Task.Delay(5000, stoppingToken);
        }
    }

    /// <summary>The host key has to be in known_hosts already, ssh won't accept an unknown one.</summary>
    private async Task _holdOpen(CancellationToken token)
    {
        string _home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        List<string> _args = new List<string>
        {
            "-N", "-p", _link.SshPort.ToString(),
            "-i", _link.SshKeyPath.Replace("~", _home),
            "-L", $"127.0.0.1:{_link.LocalPort}:127.0.0.1:{_link.RemotePort}",
            "-o", "BatchMode=yes",
            "-o", "IdentitiesOnly=yes",
            "-o", "StrictHostKeyChecking=yes",
            "-o", "ExitOnForwardFailure=yes",
            "-o", "ConnectTimeout=15",
            "-o", "ServerAliveInterval=15",
            "-o", "ServerAliveCountMax=3",
        };
        if (_link.KnownHostsPath != "") _args.AddRange(new[] { "-o", "UserKnownHostsFile=" + _link.KnownHostsPath });
        _args.Add($"{_link.SshUser}@{_link.SshHost}");

        ProcessStartInfo _info = new ProcessStartInfo("ssh", _args);
        _info.RedirectStandardError = true;
        using (Process _ssh = Process.Start(_info)!)
        {
            try
            {
                string _error = await _ssh.StandardError.ReadToEndAsync(token);
                await _ssh.WaitForExitAsync(token);
                if (_error != _lastError) _log.LogWarning("SSH tunnel closed: {Error}", _error.Trim());
                _lastError = _error;
            }
            finally
            {
                if (!_ssh.HasExited) _ssh.Kill();
            }
        }
    }
}
