using Microsoft.AspNetCore.Http.Features;
using OwnCompany.Core;
using OwnCompany.Worker.Agents;
using OwnCompany.Worker.Claude;
using OwnCompany.Worker.Code;
using OwnCompany.Worker.Files;
using OwnCompany.Worker.Mail;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Worker;

/// <summary>What the desktop app can ask for. Everything that comes in here is the owner's own doing.</summary>
public static class CompanyApi
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/work", (bool finished, WorkStore work) => finished ? work.Open().Concat(work.Finished(300)).ToList() : work.Open());
        app.MapGet("/work/{id}", _details);
        app.MapGet("/work/{id}/file", async (long id, string name, WorkFiles files) =>
        {
            (byte[]? _content, string? _problem) = await files.Read(id, name);
            return _content == null ? Results.BadRequest(_problem) : Results.Bytes(_content);
        });
        app.MapGet("/staff", _staff);
        app.MapGet("/version", () => CompanyPaths.ApiVersion);
        app.MapGet("/staff/{id}", (string id, StaffFiles staff, TokenMeter meter, WorkStore work) =>
        {
            StaffMember? _who = StaffList.All.FirstOrDefault(m => m.Id == id);
            if (_who == null) return Results.NotFound();
            return Results.Ok(staff.Profile(_who) with { TokensThisWeek = meter.SpentThisWeek(id), Finished = work.FinishedBy(id) });
        });
        app.MapGet("/staff/{id}/face", (string id, StaffFiles staff)
            => staff.FaceOf(id) is { } _face ? Results.Bytes(_face, "image/png") : Results.NotFound());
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
            NewWork _asked = new NewWork(request.Title, request.Details, "office", request.Key)
            {
                Assignee = Staff.Adam,
                IsUrgent = request.IsUrgent,
                Enclosures = request.Documents ?? new List<string>(),
            };
            audit.Write(Staff.Owner, "requested", work.Add(_asked).Id, request.Title);
        });
        app.MapPost("/work/{id}/accept", _accept);
        app.MapPost("/work/{id}/code", (long id, CodeRoom code, WorkStore work, AuditLog audit) =>
        {
            if (work.Get(id)?.Status != WorkStatus.InOffice) return Results.BadRequest(Texts.CodeGone);
            try
            {
                string _branch = code.HandOver(id);
                work.Close(id);
                audit.Write(Staff.Owner, "code_taken", id, _branch);
                return Results.Ok();
            }
            catch (CodeException ex)
            {
                return Results.BadRequest(ex.Message);
            }
        });
        app.MapPost("/work/{id}/copy", (long id, bool keep, FileRoom room, AuditLog audit)
            => _done(room.SettleCopy(id, keep), audit, keep ? "copy_registered" : "copy_deleted", id, ""));
        app.MapPost("/work/{id}/answer", (long id, OwnerAnswer answer, WorkStore work, AuditLog audit)
            => _done(work.Answer(id, answer.Text), audit, "answered", id, answer.Text));
        app.MapPost("/work/{id}/change", (long id, OwnerAnswer change, WorkStore work, AuditLog audit)
            => _done(work.Change(id, Staff.Owner, change.Text) != null, audit, "changed", id, change.Text));
        app.MapPost("/work/{id}/cancel", (long id, WorkStore work, AuditLog audit) => _done(work.Cancel(id), audit, "cancelled", id, ""));
        app.MapPut("/work/{id}", (long id, WorkEdit edit, WorkStore work, AuditLog audit) => _done(work.Edit(id, edit), audit, "edited", id, edit.Title));
        _mapLetters(app);
        _mapRegistry(app);
        _mapMemory(app);
        _mapBills(app);
    }

    private static IResult _details(long id, WorkStore work, Registry registry, LetterDesk letters, CodeRoom code, WorkFiles files)
    {
        if (work.Get(id) is not { } _item) return Results.NotFound();
        Document? _document = _item.RegistryNo == null ? null : registry.Read(_item.RegistryNo);
        OutgoingLetter? _letter = _item.OfficeKind == OfficeItemKind.ApprovalRequest ? letters.Get(id) : null;
        CodeWork? _code = _item.Status == WorkStatus.InOffice ? code.Show(id) : null;
        List<string>? _files = _item.Status == WorkStatus.InOffice ? files.Of(id) : null;
        List<string> _attached = registry.Enclosed(id).Select(e => $"{e.Subject} ({e.No})").ToList();
        return Results.Ok(new WorkDetails(_item, work.Notes(id), work.Subtasks(id), _document, _letter, _code, _files, _attached));
    }

    /// <summary>A guide goes into the memory, a result into the registry. Code that wasn't taken over isn't a document of ours.</summary>
    private static IResult _accept(long id, Registry registry, FileRoom room, StyleBook styles, CodeRoom code, WorkStore work, AuditLog audit)
    {
        if (styles.Accept(id)) return _done(true, audit, "guide_accepted", id, "");
        if (code.Show(id) != null) return _done(work.Close(id), audit, "code_left", id, "");
        bool _isDone = registry.Accept(id);
        if (_isDone) room.WriteOutgoing();
        return _done(_isDone, audit, "accepted", id, "");
    }

    private static void _mapBills(WebApplication app)
    {
        app.MapGet("/bills", (BillBook bills) => bills.All());
        app.MapPost("/bills", (BillEdit edit, BillBook bills, AuditLog audit) => _write(() =>
        {
            (Bill _bill, bool _isNew) = bills.Add(edit, BillState.Open, null);
            if (!_isNew) throw new BillRefusedException(string.Format(Texts.BillTwice, _bill.Partner));
            audit.Write(Staff.Owner, "bill_added", null, "#" + _bill.Id);
        }));
        app.MapPut("/bills/{id}", (long id, BillEdit edit, BillBook bills, AuditLog audit) => _write(() =>
        {
            if (bills.Change(id, edit)) audit.Write(Staff.Owner, "bill_changed", null, "#" + id);
        }));
        app.MapPost("/bills/{id}/state", (long id, BillMove move, BillBook bills, AuditLog audit)
            => _done(bills.Move(id, move.State, move.PaidAt), audit, "bill_" + move.State.ToString().ToLower(), null, "#" + id));
    }

    private static IResult _write(Action step)
    {
        try
        {
            step();
            return Results.Ok();
        }
        catch (BillRefusedException ex)
        {
            return Results.BadRequest(ex.Message);
        }
    }

    private static void _mapMemory(WebApplication app)
    {
        app.MapGet("/memory", (MemoryStore memory) => memory.All(true));
        app.MapPost("/memory", (MemoryEdit edit, MemoryStore memory, AuditLog audit)
            => _remember(() => memory.Add(edit, Staff.Owner, true).Id, audit, "memory_added"));
        app.MapPut("/memory/{id}", (long id, MemoryEdit edit, MemoryStore memory, AuditLog audit)
            => _remember(() => memory.Change(id, edit, Staff.Owner, true).Id, audit, "memory_changed"));
        app.MapPost("/memory/{id}/keep", (long id, MemoryStore memory, AuditLog audit)
            => _remember(() => memory.Keep(id).Id, audit, "memory_kept"));
        app.MapPost("/memory/{id}/forget", (long id, MemoryStore memory, AuditLog audit)
            => _remember(() => { memory.Forget(id, true); return id; }, audit, "memory_forgotten"));
        app.MapPost("/memory/{id}/restore", (long id, MemoryStore memory, AuditLog audit)
            => _remember(() => { memory.Restore(id); return id; }, audit, "memory_restored"));
        app.MapPost("/style/mail", (StyleBook styles) => _okUnless(styles.StartFromMail()));
        app.MapPost("/style/code", (CodeFolder folder, StyleBook styles) => _okUnless(styles.StartFromCode(folder.Path)));
    }

    private static IResult _okUnless(string? problem) => problem == null ? Results.Ok() : Results.BadRequest(problem);

    /// <summary>Only the number goes into the audit log. That can never be deleted, but what's remembered can.</summary>
    private static IResult _remember(Func<long> step, AuditLog audit, string action)
    {
        try
        {
            long _id = step();
            audit.Write(Staff.Owner, action, null, $"#{_id}");
            return Results.Ok(_id);
        }
        catch (MemoryRefusedException ex)
        {
            return Results.BadRequest(ex.Message);
        }
    }

    private static void _mapLetters(WebApplication app)
    {
        app.MapPost("/work/{id}/letter", (long id, LetterDesk letters, AuditLog audit) => _done(letters.Start(id), audit, "letter_started", id, ""));
        app.MapPut("/work/{id}/letter", (long id, LetterEdit edit, LetterDesk letters) => letters.Save(id, edit) ? Results.Ok() : Results.Conflict());
        app.MapPost("/work/{id}/send", (long id, LetterEdit edit, LetterDesk letters, MailLink mail, AuditLog audit) =>
        {
            LetterEdit _letter = new LetterEdit(edit.To.Trim(), edit.Subject.ReplaceLineEndings(" ").Trim(), edit.Body.Trim());
            if (!mail.CanSend) return Results.BadRequest(Texts.CantSend);
            if (LetterText.Recipients(_letter.To) == null) return Results.BadRequest(Texts.BadRecipient);
            if (_letter.Subject == "" || _letter.Body == "") return Results.BadRequest(Texts.LetterEmpty);
            return _done(letters.Approve(id, _letter, mail.Account), audit, "letter_approved", id, $"{_letter.To}, {LetterDesk.HashOf(mail.Account, _letter)}");
        });
    }

    private static void _mapRegistry(WebApplication app)
    {
        app.MapGet("/registry", (string? search, LetterKind? kind, DocumentType? type, DocumentStatus? status, DocumentDirection? direction, Registry registry)
            => registry.Find(search ?? "", new RegistryFilter(kind, type, status, direction), 200));
        app.MapGet("/registry/{id}", (long id, Registry registry)
            => registry.Read(id) is { } _document ? Results.Ok(_document) : Results.NotFound());
        app.MapPost("/registry/files", async (HttpContext context, string name, bool? forTask, FileRoom room) =>
        {
            context.Features.Get<IHttpMaxRequestBodySizeFeature>()!.MaxRequestBodySize = null;
            return await room.TakeIn(context.Request.Body, name, forTask == true, context.RequestAborted);
        });
        app.MapPost("/registry/{id}/fetch", async (long id, Registry registry, FileRoom room)
            => registry.Read(id) is { } _document ? Results.Ok(await room.Fetch(_document.Entry)) : Results.NotFound());
        app.MapPost("/registry/{id}/task", (long id, DocumentTask task, Registry registry, AuditLog audit) =>
        {
            if (registry.Read(id) is not { } _document) return Results.NotFound();
            WorkItem _item = registry.GiveTask(id, new NewWork(string.Format(Texts.WorkWith, _document.Entry.Subject), task.Text, "office", task.Key))!;
            audit.Write(Staff.Owner, "requested", _item.Id, $"{_document.Entry.No}: {task.Text}");
            return Results.Ok();
        });
        app.MapPost("/registry/{id}/close", (long id, Registry registry, AuditLog audit)
            => _done(registry.Close(id), audit, "document_closed", null, registry.Read(id)?.Entry.No ?? ""));
        app.MapPost("/registry/{id}/reopen", (long id, Registry registry, AuditLog audit)
            => _done(registry.Reopen(id), audit, "document_reopened", null, registry.Read(id)?.Entry.No ?? ""));
        app.MapDelete("/registry/{id}", async (long id, FileRoom room)
            => await room.Discard(id) is { } _problem ? Results.BadRequest(_problem) : Results.Ok());
        app.MapPut("/registry/{id}/kind", (long id, LetterKindEdit edit, Registry registry, AuditLog audit) =>
        {
            if (!registry.Correct(id, edit.Kind)) return Results.NotFound();
            audit.Write(Staff.Owner, "resorted", registry.Read(id)!.Entry.WorkItemId, $"letter {id}: {edit.Kind}");
            return Results.Ok();
        });
        app.MapPost("/mail/check", (MailWatcher mail) => mail.CheckNow());
    }

    private static IResult _done(bool ok, AuditLog audit, string action, long? id, string detail)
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
            return new StaffStatus(m.Id, staff.NameOf(m.Id), m.Role, m.IsActive,
                _current?.Id, _current?.Title, _queued, meter.SpentToday(m.Id), staff.FaceVersionOf(m.Id));
        }).ToList();
    }
}
