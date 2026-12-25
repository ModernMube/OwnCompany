using System.Diagnostics;

namespace OwnCompany.App;

/// <summary>Starts the worker that sits next to the app. It lives on after the app is closed.</summary>
public class WorkerLauncher
{
    private DateTime _lastTry;

    /// <summary>Called whenever the worker doesn't answer, but tries only every 20 seconds.</summary>
    public void Start()
    {
        if (DateTime.UtcNow - _lastTry < TimeSpan.FromSeconds(20)) return;
        _lastTry = DateTime.UtcNow;

        string _worker = Path.Combine(AppContext.BaseDirectory, "OwnCompany.Worker");
        ProcessStartInfo _info = OperatingSystem.IsWindows()
            ? new ProcessStartInfo(_worker + ".exe")
            : new ProcessStartInfo("/bin/sh", new[] { "-c", "exec nohup \"$0\" >/dev/null 2>&1 </dev/null", _worker });
        _info.CreateNoWindow = true;
        _info.WorkingDirectory = AppContext.BaseDirectory;
        Process.Start(_info);
    }
}
