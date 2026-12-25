using OwnCompany.Core;
using OwnCompany.Worker.Agents;
using OwnCompany.Worker.Claude;
using OwnCompany.Worker.Mail;
using OwnCompany.Worker.Relay;
using OwnCompany.Worker.Setup;
using OwnCompany.Worker.Storage;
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
        _builder.Services.AddHostedService<SshTunnel>();
        _builder.Services.AddHostedService<RelaySync>();
        _builder.Services.AddHostedService<Scheduler>();
        _builder.Services.AddHostedService<QuotaKeeper>();
        _builder.Services.AddHostedService<Szintia>();
        _builder.Services.AddHostedService<Adam>();
        _builder.Services.AddHostedService<Brigi>();
        foreach (StaffMember _who in StaffList.Colleagues.Where(c => c.Id != Staff.Brigi))
            _builder.Services.AddSingleton<IHostedService>(p => new Colleague(_who, p.GetRequiredService<DeskTools>()));

        WebApplication _app = _builder.Build();
        _app.Lifetime.ApplicationStopped.Register(_lock.Dispose);
        CompanyApi.Map(_app);
        SetupApi.Map(_app);
        ToolServer.Map(_app);
        return _app;
    }
}
