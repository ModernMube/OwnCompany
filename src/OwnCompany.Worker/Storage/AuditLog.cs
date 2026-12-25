namespace OwnCompany.Worker.Storage;

/// <summary>Who did what. Every tool call ends up here.</summary>
public class AuditLog
{
    private readonly CompanyDb _db;

    public AuditLog(CompanyDb db) { _db = db; }

    public void Write(string actor, string action, long? workItemId, string detail)
        => _db.Exec("INSERT INTO Audit(At, Actor, Action, WorkItemId, Detail) VALUES($at, $actor, $action, $item, $detail)",
            ("$at", DateTime.UtcNow), ("$actor", actor), ("$action", action), ("$item", workItemId), ("$detail", detail));

    /// <summary>Actions recorded for one task, oldest first.</summary>
    public List<string> ActionsOf(long workItemId)
        => _db.Query("SELECT Action FROM Audit WHERE WorkItemId=$id ORDER BY Id", r => r.GetString(0), ("$id", workItemId));
}
