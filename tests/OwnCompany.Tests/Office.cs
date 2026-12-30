using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OwnCompany.Core;
using OwnCompany.Relay;
using OwnCompany.Worker;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Tests;

/// <summary>A whole little company on temp files: fake Telegram and Claude, real relay and worker.</summary>
public class Office : IAsyncDisposable
{
    public const long Owner = 4242;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "owncompany-" + Guid.NewGuid().ToString("N").Substring(0, 8));
    private readonly int _port = _freePort();
    private readonly string _claude;
    private WebApplication? _relay;
    private WebApplication? _worker;

    public FakeTelegram Telegram { get; } = new FakeTelegram();
    public FakeGmail Gmail { get; } = new FakeGmail();
    public FakeClaude Claude { get; } = new FakeClaude();
    public WorkerOptions Options => new WorkerOptions { DataPath = _folder };

    /// <summary>What the fake Claude Code says about its sign-in: pro, free, or none.</summary>
    public string ClaudePlan { set => File.WriteAllText(_claude + ".plan", value); }

    /// <summary>What the fake says about the plan, in percent. Both windows refill in two hours.</summary>
    public void UsePlan(int fiveHour, int weekly)
    {
        long _resets = DateTimeOffset.UtcNow.AddHours(2).ToUnixTimeSeconds();
        File.WriteAllText(_claude + ".usage", $$"""{"five_hour":{{fiveHour}},"seven_day":{{weekly}},"five_hour_resets":{{_resets}},"seven_day_resets":{{_resets}}}""");
    }

    public CompanyClient Client => new CompanyClient(Path.Combine(_folder, CompanyPaths.SocketName));
    public CompanyDb Db => new CompanyDb(Options);
    public WorkStore Work => new WorkStore(Db);

    public Office()
    {
        _claude = Path.Combine(_folder, "fake-claude");
        Directory.CreateDirectory(_folder);
        string _script = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fake-claude.py")).Replace("FAKE_URL", Claude.Url);
        File.WriteAllText(_claude, _script);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(_claude, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        ClaudePlan = "pro";
        UsePlan(10, 20);
        File.WriteAllText(Path.Combine(_folder, "setup.json"), """{"IsDone":true}""");
        Profile = "# A tulajdonos profilja\n\n## Hang\nTegezzük.\n";
    }

    /// <summary>The md file Szintia keeps about the owner. With null they are strangers yet.</summary>
    public string? Profile
    {
        get => File.Exists(Path.Combine(_folder, "profil.md")) ? File.ReadAllText(Path.Combine(_folder, "profil.md")) : null;
        set
        {
            if (value == null) File.Delete(Path.Combine(_folder, "profil.md"));
            else File.WriteAllText(Path.Combine(_folder, "profil.md"), value);
        }
    }

    /// <summary>As if the owner had signed in to Gmail earlier.</summary>
    public void ConnectGmail(bool withCalendar = false, bool canSend = false)
    {
        File.WriteAllText(Path.Combine(_folder, "gmail-client.secret"), "1.apps.googleusercontent.com secret");
        File.WriteAllText(Path.Combine(_folder, "gmail-token.secret"), FakeGmail.RefreshToken);
        var _setup = new { IsDone = true, MailAddress = "bela@example.com", HasCalendar = withCalendar, CanSend = canSend };
        File.WriteAllText(Path.Combine(_folder, "setup.json"), System.Text.Json.JsonSerializer.Serialize(_setup));
    }

    public void ForgetSetup() => File.Delete(Path.Combine(_folder, "setup.json"));

    public async Task StartRelay()
    {
        _relay = RelayApp.Build(new[]
        {
            "--Relay:BotToken=1:test", $"--Relay:OwnerChatId={Owner}", $"--Relay:Port={_port}",
            $"--Relay:DbPath={Path.Combine(_folder, "relay.db")}", $"--Relay:TelegramApiUrl={Telegram.Url}",
        });
        await _relay.StartAsync();
    }

    public async Task StopRelay()
    {
        if (_relay != null) await _relay.StopAsync();
        if (_relay != null) await _relay.DisposeAsync();
        _relay = null;
    }

    /// <summary>With a relay up it also waits for the two to find each other, else the first message gets the "parked" answer.</summary>
    public async Task StartWorker(params string[] more)
    {
        List<string> _args = new List<string>
        {
            $"--Company:DataPath={_folder}", $"--Company:ClaudePath={_claude}", "--Company:KeychainName=",
            $"--Company:TelegramApiUrl={Telegram.Url}", $"--Company:GoogleUrl={Gmail.Url}",
            $"--Company:Relay:LocalPort={_port}", "--Company:Relay:SshHost=",
            "--Company:SentCheckSeconds=0.05", "--Company:MemorySeconds=0.3", "--Company:AllowLocalWeb=true",
        };
        _args.AddRange(more);
        _worker = WorkerApp.Build(_args.ToArray());
        await _worker.StartAsync();
        if (_relay != null) await Until(() => _relay.Services.GetRequiredService<MainMachine>().IsOnline, "worker at the relay");
    }

    /// <summary>Waits until it goes down by itself.</summary>
    public Task WorkerStopped() => _worker!.WaitForShutdownAsync().WaitAsync(TimeSpan.FromSeconds(20));

    public async Task StopWorker()
    {
        if (_worker != null) await _worker.StopAsync();
        if (_worker != null) await _worker.DisposeAsync();
        _worker = null;
    }

    public static async Task Until(Func<bool> condition, string what)
    {
        for (int i = 0; i < 300; i++)
        {
            if (condition()) return;
            await Task.Delay(50);
        }
        Assert.Fail("Timed out waiting for: " + what);
    }

    public async ValueTask DisposeAsync()
    {
        await StopWorker();
        await StopRelay();
        await Telegram.DisposeAsync();
        await Claude.DisposeAsync();
        await Gmail.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    private static int _freePort()
    {
        using (TcpListener _listener = new TcpListener(IPAddress.Loopback, 0))
        {
            _listener.Start();
            return ((IPEndPoint)_listener.LocalEndpoint).Port;
        }
    }
}
