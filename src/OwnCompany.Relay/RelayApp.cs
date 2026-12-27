using System.Net;
using OwnCompany.Core;
using Telegram.Bot;

namespace OwnCompany.Relay;

/// <summary>Puts the relay together. Listens on loopback only, the main machine comes in through SSH.</summary>
public static class RelayApp
{
    /// <summary>The worker runs one in its own process until there is a VPS, and passes its own log in.</summary>
    public static WebApplication Build(string[] args, ILoggerFactory? logs = null)
    {
        WebApplicationBuilder _builder = WebApplication.CreateBuilder(
            new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory });
        RelayOptions _options = _builder.Configuration.GetSection("Relay").Get<RelayOptions>() ?? new RelayOptions();
        if (_options.BotToken == "") throw new InvalidOperationException("Relay:BotToken is missing (env: Relay__BotToken)");

        if (logs != null) _builder.Services.AddSingleton(logs);
        else _builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
        _builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, _options.Port));
        _builder.Services.AddSingleton(_options);
        _builder.Services.AddSingleton<RelayStore>();
        _builder.Services.AddSingleton<MainMachine>();
        _builder.Services.AddSingleton<ITelegramBotClient>(
            new TelegramBotClient(new TelegramBotClientOptions(_options.BotToken, _options.TelegramApiUrl)));
        _builder.Services.AddHostedService<TelegramReceiver>();
        _builder.Services.AddHostedService<TelegramSender>();

        WebApplication _app = _builder.Build();
        if (_options.OwnerChatId == 0)
            _app.Logger.LogWarning("Relay:OwnerChatId is not set. Write to the bot, its log line shows your chat id");

        _app.MapGet("/health", (RelayStore store) => new { Pending = store.PendingCount() });
        _app.MapGet("/inbox", _inbox);
        _app.MapPost("/inbox/ack", (AckRequest ack, RelayStore store) => store.MarkDelivered(ack.MessageIds));
        _app.MapPost("/outbox", (OutgoingText text, RelayStore store) => store.QueueText(text.Key, text.Text));
        _app.MapPut("/reminders", (RelayReminder[] reminders, RelayStore store) => new ReminderReport(store.ReplaceReminders(reminders)));
        return _app;
    }

    /// <summary>Holds the request open for up to 'wait' seconds, so new messages get through right away.</summary>
    private static async Task<List<RelayMessage>> _inbox(int? wait, RelayStore store, RelayOptions options, MainMachine mainMachine,
        IHostApplicationLifetime life, CancellationToken token)
    {
        long _botId = long.Parse(options.BotToken.Split(':')[0]);
        DateTime _until = DateTime.UtcNow.AddSeconds(Math.Clamp(wait ?? 0, 0, 30));
        while (true)
        {
            mainMachine.Seen();
            List<RelayMessage> _messages = store.Pending();
            if (_messages.Count > 0) return _messages.Select(m => m with { BotId = _botId }).ToList();
            if (DateTime.UtcNow >= _until || life.ApplicationStopping.IsCancellationRequested) return _messages;
            await Task.Delay(300, token);
        }
    }
}
