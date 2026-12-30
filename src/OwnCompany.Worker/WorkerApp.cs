using OwnCompany.Core;
using OwnCompany.Worker.Agents;
using OwnCompany.Worker.Claude;
using OwnCompany.Worker.Code;
using OwnCompany.Worker.Files;
using OwnCompany.Worker.Mail;
using OwnCompany.Worker.Relay;
using OwnCompany.Worker.Setup;
using OwnCompany.Worker.Storage;
using OwnCompany.Worker.Web;
using Serilog;
using Serilog.Events;

namespace OwnCompany.Worker;

/// <summary>Puts the background process together.</summary>
public static class WorkerApp
{
    public static WebApplication Build(string[] args)
    {
        WebApplicationBuilder _builder = WebApplication.CreateBuilder(
            new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory });
        string _folder = _builder.Configuration.GetSection("Company").Get<WorkerOptions>()?.DataFolder ?? new WorkerOptions().DataFolder;
        _builder.Configuration.AddJsonFile(Path.Combine(_folder, "worker.json"), true).AddEnvironmentVariables().AddCommandLine(args);
        WorkerOptions _options = _builder.Configuration.GetSection("Company").Get<WorkerOptions>() ?? new WorkerOptions();

        InstanceLock _lock = new InstanceLock(_folder);
        string _socket = Path.Combine(_folder, CompanyPaths.SocketName);
        File.Delete(_socket);
        _builder.WebHost.ConfigureKestrel(k => k.ListenUnixSocket(_socket));

        _builder.Services.AddSerilog(c => c
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
            .WriteTo.Console()
            .WriteTo.File(Path.Combine(_folder, "logs", "worker-.log"), rollingInterval: RollingInterval.Day, retainedFileCountLimit: 30));

        _builder.Services.AddSingleton(_options);
        _builder.Services.AddSingleton<CompanyDb>();
        _builder.Services.AddSingleton<AuditLog>();
        _builder.Services.AddSingleton<TokenMeter>();
        _builder.Services.AddSingleton<OwnerChat>();
        _builder.Services.AddSingleton<OwnerTime>();
        _builder.Services.AddSingleton<WorkStore>();
        _builder.Services.AddSingleton<Registry>();
        _builder.Services.AddSingleton<MandateStore>();
        _builder.Services.AddSingleton<LetterDesk>();
        _builder.Services.AddSingleton<MemoryStore>();
        _builder.Services.AddSingleton<StyleBook>();
        _builder.Services.AddSingleton<OwnerProfile>();
        _builder.Services.AddSingleton<DailyNews>();
        _builder.Services.AddSingleton<BillBook>();
        _builder.Services.AddSingleton<Sandbox>();
        _builder.Services.AddSingleton<CodeRoom>();
        _builder.Services.AddSingleton<WebReader>();
        _builder.Services.AddHostedService<MemoryKeeper>();
        _builder.Services.AddSingleton<RelayClient>();
        _builder.Services.AddSingleton<Secrets>();
        _builder.Services.AddSingleton<SetupStore>();
        _builder.Services.AddSingleton<ClaudeCode>();
        _builder.Services.AddSingleton<PlanQuota>();
        _builder.Services.AddSingleton<StaffFiles>();
        _builder.Services.AddSingleton<ToolServer>();
        _builder.Services.AddSingleton<AgentRunner>();
        _builder.Services.AddSingleton<DeskTools>();
        _builder.Services.AddSingleton<TelegramLink>();
        _builder.Services.AddHostedService(p => p.GetRequiredService<TelegramLink>());
        _builder.Services.AddSingleton<MailLink>();
        _builder.Services.AddSingleton<MailWatcher>();
        _builder.Services.AddHostedService(p => p.GetRequiredService<MailWatcher>());
        _builder.Services.AddSingleton<CalendarKeeper>();
        _builder.Services.AddHostedService(p => p.GetRequiredService<CalendarKeeper>());
        _builder.Services.AddSingleton<DailyFolder>();
        _builder.Services.AddSingleton<NasLink>();
        _builder.Services.AddSingleton<FileRoom>();
        _builder.Services.AddSingleton<WorkFiles>();
        _builder.Services.AddHostedService<FileKeeper>();
        _builder.Services.AddHostedService<OutboundGate>();
        _builder.Services.AddHostedService<SshTunnel>();
        _builder.Services.AddHostedService<RelaySync>();
        _builder.Services.AddHostedService<Scheduler>();
        _builder.Services.AddHostedService<QuotaKeeper>();
        _builder.Services.AddHostedService<Szintia>();
        _builder.Services.AddHostedService<Adam>();
        _builder.Services.AddHostedService<Brigi>();
        _builder.Services.AddSingleton<IHostedService>(p => new Colleague(StaffList.Of(Staff.Veronika), p.GetRequiredService<DeskTools>()));
        _builder.Services.AddHostedService<Balint>();
        _builder.Services.AddHostedService<Zsuzsa>();
        _builder.Services.AddHostedService<Lajos>();

        WebApplication _app = _builder.Build();
        _app.Lifetime.ApplicationStopped.Register(_lock.Dispose);
        CompanyApi.Map(_app);
        SetupApi.Map(_app);
        ToolServer.Map(_app);
        return _app;
    }
}
