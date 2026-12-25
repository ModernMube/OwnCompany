using OwnCompany.Core;
using OwnCompany.Worker.Agents;
using OwnCompany.Worker.Claude;
using OwnCompany.Worker.Mail;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Worker;

/// <summary>What the desktop app can ask for. Everything that comes in here is the owner's own doing.</summary>
public static class CompanyApi
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/work", (bool finished, WorkStore work) => finished ? work.Open().Concat(work.Finished(300)).ToList() : work.Open());
        app.MapGet("/work/{id}", (long id, WorkStore work, Registry registry) => work.Get(id) is { } _item
            ? Results.Ok(new WorkDetails(_item, work.Notes(id), work.Subtasks(id), _item.RegistryNo == null ? null : registry.Letter(_item.RegistryNo)))
            : Results.NotFound());
        app.MapGet("/staff", _staff);
        app.MapGet("/version", () => CompanyPaths.ApiVersion);
        app.MapGet("/staff/{id}", (string id, StaffFiles staff, TokenMeter meter, WorkStore work) => StaffList.All.FirstOrDefault(m => m.Id == id) is { } _who
            ? Results.Ok(staff.Profile(_who) with { TokensThisWeek = meter.SpentThisWeek(id), Finished = work.FinishedBy(id) })
            : Results.NotFound());
        app.MapGet("/staff/{id}/face", (string id, StaffFiles staff) => staff.FaceOf(id) is { } _face ? Results.Bytes(_face, "image/png") : Results.NotFound());
        app.MapPut("/staff/{id}", (string id, StaffEdit edit, StaffFiles staff, AuditLog audit) =>
        {
            if (StaffList.All.All(m => m.Id != id)) return Results.NotFound();
            if (staff.Save(id, edit) is { } _problem) return Results.BadRequest(_problem);
            audit.Write(Staff.Owner, "changed", null, $"{id}: {edit.Name}, {edit.Model}, {edit.Effort}");
            return Results.Ok();
        });
        app.MapGet("/quota", (PlanQuota quota) => quota.Status);

        app.MapPost("/work", (OwnerRequest request, WorkStore work, AuditLog audit) =>
        {
            WorkItem _item = work.Add(new NewWork(request.Title, request.Details, "office", request.Key) { Assignee = Staff.Adam, IsUrgent = request.IsUrgent });
            audit.Write(Staff.Owner, "requested", _item.Id, request.Title);
        });
        app.MapPost("/work/{id}/accept", (long id, WorkStore work, AuditLog audit) => _done(work.Accept(id), audit, "accepted", id, ""));
        app.MapPost("/work/{id}/answer", (long id, OwnerAnswer answer, WorkStore work, AuditLog audit)
            => _done(work.Answer(id, answer.Text), audit, "answered", id, answer.Text));
        app.MapPost("/work/{id}/cancel", (long id, WorkStore work, AuditLog audit) => _done(work.Cancel(id), audit, "cancelled", id, ""));
        app.MapPut("/work/{id}", (long id, WorkEdit edit, WorkStore work, AuditLog audit) => _done(work.Edit(id, edit), audit, "edited", id, edit.Title));
        _mapRegistry(app);
    }

    private static void _mapRegistry(WebApplication app)
    {
        app.MapGet("/registry", (string? search, string? kind, Registry registry)
            => registry.Find(search ?? "", Enum.TryParse(kind, out LetterKind _kind) ? _kind : null, 200));
        app.MapGet("/registry/{id}", (long id, Registry registry) => registry.Letter(id) is { } _letter ? Results.Ok(_letter) : Results.NotFound());
        app.MapGet("/registry/{id}/file", (long id, Registry registry) => registry.FileOf(id) is { } _path ? Results.File(_path, "message/rfc822") : Results.NotFound());
        app.MapPut("/registry/{id}/kind", (long id, LetterKindEdit edit, Registry registry, AuditLog audit) =>
        {
            if (!registry.Correct(id, edit.Kind)) return Results.NotFound();
            audit.Write(Staff.Owner, "resorted", registry.Letter(id)!.Entry.WorkItemId, $"letter {id}: {edit.Kind}");
            return Results.Ok();
        });
        app.MapPost("/mail/check", (MailWatcher mail) => mail.CheckNow());
    }

    private static IResult _done(bool ok, AuditLog audit, string action, long id, string detail)
    {
        if (!ok) return Results.Conflict();
        audit.Write(Staff.Owner, action, id, detail);
        return Results.Ok();
    }

    private static List<StaffStatus> _staff(WorkStore work, TokenMeter meter, StaffFiles staff)
    {
        List<WorkItem> _open = work.Open();
        return StaffList.All.Select(m =>
        {
            List<WorkItem> _own = _open.Where(w => w.Assignee == m.Id).ToList();
            WorkItem? _current = _own.FirstOrDefault(w => w.Status == WorkStatus.InProgress);
            int _queued = _own.Count(w => w.Status is WorkStatus.New or WorkStatus.Assigned);
            return new StaffStatus(m.Id, staff.NameOf(m.Id), m.Role, m.IsActive, _current?.Id, _current?.Title, _queued, meter.SpentToday(m.Id), staff.FaceVersionOf(m.Id));
        }).ToList();
    }
}
