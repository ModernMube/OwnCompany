using OwnCompany.Core;
using OwnCompany.Worker.Claude;
using OwnCompany.Worker.Files;
using OwnCompany.Worker.Mail;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Worker.Setup;

/// <summary>What the setup screen needs.</summary>
public static class SetupApi
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/setup", async (bool fresh, ClaudeCode claude, TelegramLink telegram, MailLink mail, CalendarKeeper calendar, NasLink nas, SetupStore setup)
            => new SetupStatus(await claude.Status(fresh), telegram.Status, setup.Data.IsDone, mail.Status, calendar.Status, nas.Status));
        app.MapPost("/setup/claude", (ClaudeCode claude, AuditLog audit) =>
        {
            claude.StartSignIn();
            audit.Write(Staff.Owner, "claude_sign_in_started", null, "");
        });
        app.MapPost("/setup/telegram", async (BotToken bot, TelegramLink telegram, AuditLog audit) =>
        {
            await telegram.Connect(bot.Token.Trim());
            audit.Write(Staff.Owner, "telegram_bot_set", null, telegram.Status.BotName ?? "");
        });
        app.MapPost("/setup/gmail", (GoogleClientFile file, MailLink mail, AuditLog audit) =>
        {
            mail.SetClient(file.Json);
            audit.Write(Staff.Owner, "google_client_set", null, "");
        });
        app.MapPost("/setup/gmail/signin", async (MailLink mail) => Results.Json(await mail.StartSignIn()));
        app.MapPost("/setup/gmail/forget", async (MailLink mail, AuditLog audit) =>
        {
            await mail.Forget();
            audit.Write(Staff.Owner, "gmail_forgotten", null, "");
        });
        app.MapPost("/setup/nas", async (NasLogin login, NasLink nas, AuditLog audit) =>
        {
            await nas.Connect(login);
            audit.Write(Staff.Owner, "nas_set", null, nas.Status.Error ?? login.Address);
        });
        app.MapPost("/setup/nas/forget", (NasLink nas, AuditLog audit) =>
        {
            nas.Forget();
            audit.Write(Staff.Owner, "nas_forgotten", null, "");
        });
        app.MapPost("/setup/done", (SetupStore setup) => setup.Change(s => s with { IsDone = true }));
        app.MapPost("/stop", (IHostApplicationLifetime life) => life.StopApplication());
    }
}
