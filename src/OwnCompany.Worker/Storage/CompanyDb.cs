using OwnCompany.Core;

namespace OwnCompany.Worker.Storage;

/// <summary>The company's own database. The audit table can only grow, triggers see to that.</summary>
public class CompanyDb : Db
{
    private const string _schema = """
        CREATE TABLE IF NOT EXISTS WorkItems(
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            ParentId INTEGER REFERENCES WorkItems(Id),
            Title TEXT NOT NULL,
            Details TEXT NOT NULL,
            SourceType TEXT NOT NULL,
            SourceRef TEXT NOT NULL,
            Assignee TEXT,
            Status TEXT NOT NULL,
            OfficeKind TEXT,
            Created TEXT NOT NULL,
            DueAt TEXT,
            Schedule TEXT,
            RegistryNo TEXT,
            Attempts INTEGER NOT NULL DEFAULT 0,
            StartAt TEXT,
            Urgent INTEGER NOT NULL DEFAULT 0,
            Postponed INTEGER NOT NULL DEFAULT 0,
            Careful INTEGER NOT NULL DEFAULT 0,
            UNIQUE(SourceType, SourceRef));
        CREATE INDEX IF NOT EXISTS IX_WorkItems_Status ON WorkItems(Status, Assignee);

        CREATE TABLE IF NOT EXISTS Notes(
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            WorkItemId INTEGER NOT NULL REFERENCES WorkItems(Id),
            Author TEXT NOT NULL,
            Text TEXT NOT NULL,
            At TEXT NOT NULL);
        CREATE INDEX IF NOT EXISTS IX_Notes_Item ON Notes(WorkItemId);

        CREATE TABLE IF NOT EXISTS ChatLog(
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            FromOwner INTEGER NOT NULL,
            Text TEXT NOT NULL,
            At TEXT NOT NULL);

        CREATE TABLE IF NOT EXISTS Outbox(
            Key TEXT PRIMARY KEY,
            Text TEXT NOT NULL,
            CreatedAt TEXT NOT NULL,
            HandedOverAt TEXT);

        CREATE TABLE IF NOT EXISTS TokenUsage(
            Day TEXT NOT NULL,
            Agent TEXT NOT NULL,
            Tokens INTEGER NOT NULL,
            PRIMARY KEY(Day, Agent));

        CREATE TABLE IF NOT EXISTS StaffFiles(
            Agent TEXT PRIMARY KEY,
            Name TEXT,
            Prompt TEXT,
            Model TEXT,
            Effort TEXT,
            FaceVersion INTEGER NOT NULL,
            Face BLOB);

        CREATE TABLE IF NOT EXISTS Registry(
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            No TEXT NOT NULL UNIQUE,
            Direction TEXT NOT NULL,
            At TEXT NOT NULL,
            Partner TEXT NOT NULL,
            Address TEXT NOT NULL,
            Subject TEXT NOT NULL,
            Kind TEXT,
            Summary TEXT NOT NULL DEFAULT '',
            DueAt TEXT,
            WorkItemId INTEGER REFERENCES WorkItems(Id),
            Attachments TEXT NOT NULL,
            Hash TEXT NOT NULL,
            MailId TEXT NOT NULL UNIQUE,
            ThreadId TEXT NOT NULL,
            Account TEXT NOT NULL,
            Text TEXT NOT NULL,
            BagId INTEGER REFERENCES WorkItems(Id),
            ByOwner INTEGER NOT NULL DEFAULT 0);
        CREATE INDEX IF NOT EXISTS IX_Registry_Bag ON Registry(BagId);
        CREATE INDEX IF NOT EXISTS IX_Registry_Address ON Registry(Address);
        CREATE VIRTUAL TABLE IF NOT EXISTS RegistryIndex USING fts5(No, Partner, Address, Subject, Summary, Text, tokenize='unicode61 remove_diacritics 2');

        CREATE TABLE IF NOT EXISTS LeftOut(
            MailId TEXT PRIMARY KEY,
            Account TEXT NOT NULL,
            At TEXT NOT NULL);

        CREATE TABLE IF NOT EXISTS Audit(
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            At TEXT NOT NULL,
            Actor TEXT NOT NULL,
            Action TEXT NOT NULL,
            WorkItemId INTEGER,
            Detail TEXT NOT NULL);
        CREATE TRIGGER IF NOT EXISTS Audit_NoUpdate BEFORE UPDATE ON Audit BEGIN SELECT RAISE(ABORT, 'audit is append only'); END;
        CREATE TRIGGER IF NOT EXISTS Audit_NoDelete BEFORE DELETE ON Audit BEGIN SELECT RAISE(ABORT, 'audit is append only'); END;
        """;

    public CompanyDb(WorkerOptions options) : base(Path.Combine(options.DataFolder, "company.db"), _schema)
    {
        _addColumn("StartAt", "TEXT");
        _addColumn("Urgent", "INTEGER NOT NULL DEFAULT 0");
        _addColumn("Postponed", "INTEGER NOT NULL DEFAULT 0");
        _addColumn("Careful", "INTEGER NOT NULL DEFAULT 0");
    }

    private void _addColumn(string name, string type)
    {
        if (Count("SELECT COUNT(*) FROM pragma_table_info('WorkItems') WHERE name=$name", ("$name", name)) == 0)
            Exec($"ALTER TABLE WorkItems ADD COLUMN {name} {type}");
    }
}
