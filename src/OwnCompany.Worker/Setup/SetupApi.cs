using OwnCompany.Core;
using OwnCompany.Worker.Claude;
using OwnCompany.Worker.Code;
using OwnCompany.Worker.Files;
using OwnCompany.Worker.Mail;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Worker.Setup;

/// <summary>What the setup screen needs.</summary>
public static class SetupApi
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/setup", async (bool fresh, ClaudeCode claude, TelegramLink telegram, MailLink mail, CalendarKeeper calendar, NasLink nas, SetupStore setup, MandateStore mandates)
            => new SetupStatus(await claude.Status(fresh), telegram.Status, setup.Data.IsDone, mail.Status, calendar.Status, nas.Status, setup.Data.Projects, mandates.Current));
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
        app.MapPost("/setup/projects", (CodeProject project, CodeRoom code, AuditLog audit) =>
        {
            if (code.SetProject(project.Path, project.Check) is { } _problem) return Results.BadRequest(_problem);
            audit.Write(Staff.Owner, "project_set", null, $"{project.Path}: {project.Check}");
            return Results.Ok();
        });
        app.MapPost("/setup/projects/forget", (string name, CodeRoom code, AuditLog audit) =>
        {
            code.ForgetProject(name);
            audit.Write(Staff.Owner, "project_forgotten", null, name);
        });
        app.MapPost("/setup/mandate", (MandateEdit edit, MandateStore mandates, AuditLog audit) =>
        {
            try
            {
                Mandate _new = mandates.Give(edit);
                audit.Write(Staff.Owner, "mandate_given", null, $"#{_new.Id}, {_new.Scope}, {(_new.Partners.Count == 0 ? "known partners" : string.Join(", ", _new.Partners))}, {_new.DailyLimit} a day until {_new.ExpiresAt:u}");
                return Results.Ok();
            }
            catch (MandateRefusedException ex)
            {
                return Results.BadRequest(ex.Message);
            }
        });
        app.MapPost("/setup/mandate/revoke", (MandateStore mandates, AuditLog audit) =>
        {
            if (mandates.Revoke()) audit.Write(Staff.Owner, "mandate_revoked", null, "");
        });
        app.MapPost("/setup/done", (SetupStore setup) => setup.Change(s => s with { IsDone = true }));
        app.MapPost("/stop", (IHostApplicationLifetime life) => life.StopApplication());
    }
}
