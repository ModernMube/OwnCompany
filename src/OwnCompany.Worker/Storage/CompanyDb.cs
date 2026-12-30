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
            Project TEXT,
            Changed INTEGER NOT NULL DEFAULT 0,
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
            ByOwner INTEGER NOT NULL DEFAULT 0,
            Type TEXT NOT NULL DEFAULT 'Mail',
            Status TEXT NOT NULL DEFAULT 'Waiting',
            ClosedAt TEXT,
            Path TEXT,
            ArchivePath TEXT);
        CREATE INDEX IF NOT EXISTS IX_Registry_Bag ON Registry(BagId);
        CREATE INDEX IF NOT EXISTS IX_Registry_Address ON Registry(Address);
        CREATE VIRTUAL TABLE IF NOT EXISTS RegistryIndex USING fts5(No, Partner, Address, Subject, Summary, Text, tokenize='unicode61 remove_diacritics 2');

        CREATE TABLE IF NOT EXISTS Letters(
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            WorkItemId INTEGER NOT NULL REFERENCES WorkItems(Id),
            Recipient TEXT NOT NULL,
            Subject TEXT NOT NULL,
            Body TEXT NOT NULL,
            Missing TEXT NOT NULL,
            AnswerTo TEXT,
            State TEXT NOT NULL,
            Account TEXT,
            Hash TEXT,
            ApprovedAt TEXT,
            RegistryId INTEGER REFERENCES Registry(Id),
            Raw BLOB,
            MailId TEXT,
            Error TEXT,
            MandateId INTEGER REFERENCES Mandates(Id),
            Held TEXT);
        CREATE UNIQUE INDEX IF NOT EXISTS IX_Letters_Open ON Letters(WorkItemId) WHERE State<>'Sent';
        CREATE TRIGGER IF NOT EXISTS Letters_Sealed BEFORE UPDATE OF Recipient, Subject, Body, AnswerTo, Account, Hash ON Letters
            WHEN OLD.State IN ('Approved', 'Sending', 'Sent') BEGIN SELECT RAISE(ABORT, 'an approved letter can not be changed'); END;
        CREATE TRIGGER IF NOT EXISTS Letters_OnTheWay BEFORE UPDATE OF Status ON WorkItems
            WHEN EXISTS (SELECT 1 FROM Letters WHERE WorkItemId=OLD.Id AND State IN ('Approved', 'Sending')) BEGIN SELECT RAISE(IGNORE); END;
        CREATE TRIGGER IF NOT EXISTS Letters_NeverSent AFTER UPDATE OF Status ON WorkItems WHEN NEW.Status IN ('Closed', 'Rejected')
        BEGIN
            UPDATE Registry SET Status='Closed', ClosedAt=strftime('%Y-%m-%dT%H:%M:%fZ', 'now'), Summary='Nem ment ki.'
            WHERE Status<>'Closed' AND Id IN (SELECT RegistryId FROM Letters WHERE WorkItemId=NEW.Id AND State<>'Sent');
        END;

        CREATE TABLE IF NOT EXISTS Mandates(
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            Scope TEXT NOT NULL,
            Partners TEXT NOT NULL,
            DailyLimit INTEGER NOT NULL,
            GivenAt TEXT NOT NULL,
            ExpiresAt TEXT NOT NULL,
            RevokedAt TEXT,
            CHECK(julianday(ExpiresAt) - julianday(GivenAt) <= 31));
        CREATE UNIQUE INDEX IF NOT EXISTS IX_Mandates_One ON Mandates((1)) WHERE RevokedAt IS NULL;
        CREATE TRIGGER IF NOT EXISTS Mandates_NoChange BEFORE UPDATE OF Id, Scope, Partners, DailyLimit, GivenAt, ExpiresAt ON Mandates
            BEGIN SELECT RAISE(ABORT, 'a mandate can only be revoked'); END;
        CREATE TRIGGER IF NOT EXISTS Mandates_StaysRevoked BEFORE UPDATE OF RevokedAt ON Mandates WHEN OLD.RevokedAt IS NOT NULL
            BEGIN SELECT RAISE(ABORT, 'a revoked mandate stays revoked'); END;
        CREATE TRIGGER IF NOT EXISTS Mandates_NoDelete BEFORE DELETE ON Mandates BEGIN SELECT RAISE(ABORT, 'mandates can not be deleted'); END;
        CREATE TABLE IF NOT EXISTS MandateStops(
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            At TEXT NOT NULL);

        CREATE TABLE IF NOT EXISTS Memory(
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            Level TEXT NOT NULL,
            Scope TEXT NOT NULL,
            Kind TEXT NOT NULL,
            Text TEXT NOT NULL,
            Author TEXT NOT NULL,
            Created TEXT NOT NULL,
            ExpiresAt TEXT,
            Replaces INTEGER,
            ArchivedAt TEXT);
        CREATE UNIQUE INDEX IF NOT EXISTS IX_Memory_Guide ON Memory(Scope) WHERE Kind='Guide' AND ArchivedAt IS NULL;
        CREATE TABLE IF NOT EXISTS MemoryUses(
            MemoryId INTEGER NOT NULL,
            WorkItemId INTEGER NOT NULL,
            At TEXT NOT NULL,
            PRIMARY KEY(MemoryId, WorkItemId));
        CREATE VIRTUAL TABLE IF NOT EXISTS MemoryIndex USING fts5(Text, tokenize='unicode61 remove_diacritics 2');
        CREATE TRIGGER IF NOT EXISTS Memory_Added AFTER INSERT ON Memory BEGIN INSERT INTO MemoryIndex(rowid, Text) VALUES(NEW.Id, NEW.Text); END;
        CREATE TRIGGER IF NOT EXISTS Memory_Gone AFTER DELETE ON Memory BEGIN DELETE FROM MemoryIndex WHERE rowid=OLD.Id; END;
        CREATE TRIGGER IF NOT EXISTS Memory_NoRewrite BEFORE UPDATE OF Text, Scope, Kind, Author, Created, Replaces ON Memory
            BEGIN SELECT RAISE(ABORT, 'memories can not be rewritten, only replaced'); END;
        CREATE TRIGGER IF NOT EXISTS Memory_OnlyUp BEFORE UPDATE OF Level ON Memory WHEN NOT (OLD.Level='ShortTerm' AND NEW.Level='LongTerm')
            BEGIN SELECT RAISE(ABORT, 'a memory can only go from short to long term'); END;
        CREATE TRIGGER IF NOT EXISTS Memory_NoDelete BEFORE DELETE ON Memory WHEN OLD.Level='Core' OR OLD.ArchivedAt IS NULL
            BEGIN SELECT RAISE(ABORT, 'only archived memories can be deleted, and rules never'); END;

        CREATE TABLE IF NOT EXISTS LeftOut(
            MailId TEXT PRIMARY KEY,
            Account TEXT NOT NULL,
            At TEXT NOT NULL);

        CREATE TABLE IF NOT EXISTS Removed(
            No TEXT PRIMARY KEY,
            MailId TEXT NOT NULL,
            Account TEXT NOT NULL,
            At TEXT NOT NULL,
            RemovedAt TEXT NOT NULL);

        CREATE TABLE IF NOT EXISTS WorkFiles(
            WorkItemId INTEGER NOT NULL REFERENCES WorkItems(Id),
            RegistryId INTEGER NOT NULL REFERENCES Registry(Id),
            PRIMARY KEY(WorkItemId, RegistryId));

        CREATE TABLE IF NOT EXISTS Enclosures(
            WorkItemId INTEGER NOT NULL REFERENCES WorkItems(Id),
            RegistryId INTEGER NOT NULL REFERENCES Registry(Id),
            PRIMARY KEY(WorkItemId, RegistryId));
        CREATE INDEX IF NOT EXISTS IX_Enclosures_Document ON Enclosures(RegistryId);

        CREATE TABLE IF NOT EXISTS Copies(
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            RegistryId INTEGER NOT NULL REFERENCES Registry(Id),
            Path TEXT NOT NULL,
            Hash TEXT NOT NULL,
            At TEXT NOT NULL,
            WorkItemId INTEGER REFERENCES WorkItems(Id));

        CREATE TABLE IF NOT EXISTS Bills(
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            Direction TEXT NOT NULL,
            Kind TEXT NOT NULL,
            Partner TEXT NOT NULL,
            Number TEXT NOT NULL,
            Amount TEXT,
            Currency TEXT NOT NULL,
            Issued TEXT,
            Due TEXT,
            State TEXT NOT NULL,
            PaidAt TEXT,
            RegistryNo TEXT,
            Note TEXT NOT NULL,
            Created TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS BillEvents(
            BillId INTEGER PRIMARY KEY REFERENCES Bills(Id),
            State TEXT NOT NULL);

        CREATE TABLE IF NOT EXISTS CodeJobs(
            WorkItemId INTEGER PRIMARY KEY REFERENCES WorkItems(Id),
            Project TEXT NOT NULL,
            Path TEXT NOT NULL,
            Branch TEXT NOT NULL,
            Base TEXT NOT NULL,
            CheckCommand TEXT NOT NULL,
            CheckOk INTEGER,
            CheckOutput TEXT NOT NULL);

        CREATE TABLE IF NOT EXISTS ProfileTalk(
            Id INTEGER PRIMARY KEY CHECK(Id=1),
            AskAt TEXT,
            StartAt TEXT,
            IsOn INTEGER NOT NULL DEFAULT 0,
            ReadUntil INTEGER NOT NULL DEFAULT 0,
            ReadAt TEXT);
        INSERT OR IGNORE INTO ProfileTalk(Id) VALUES(1);
        CREATE TABLE IF NOT EXISTS ProfileAnswers(
            No INTEGER PRIMARY KEY,
            Question TEXT NOT NULL,
            Answer TEXT);

        CREATE TABLE IF NOT EXISTS CalendarEvents(
            WorkItemId INTEGER PRIMARY KEY REFERENCES WorkItems(Id),
            State TEXT NOT NULL);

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

    /// <summary>
    /// A document goes where its tasks go: any work on it makes it Processing, the end of the last one closes it. In the office
    /// it keeps what it had, so a fresh one stays Waiting until the owner says something. What's attached to a task counts the same.
    /// </summary>
    private const string _follow = """
        BEGIN
            UPDATE Registry SET Status='Closed', ClosedAt=strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
            WHERE (No=NEW.RegistryNo OR Id IN (SELECT RegistryId FROM Enclosures WHERE WorkItemId=NEW.Id))
            AND Status<>'Closed' AND NEW.Status IN ('Closed', 'Rejected')
            AND NOT EXISTS (SELECT 1 FROM WorkItems w WHERE w.RegistryNo=Registry.No AND w.Status NOT IN ('Closed', 'Rejected'))
            AND NOT EXISTS (SELECT 1 FROM Enclosures e JOIN WorkItems w ON w.Id=e.WorkItemId WHERE e.RegistryId=Registry.Id AND w.Status NOT IN ('Closed', 'Rejected'));
            UPDATE Registry SET ClosedAt=NULL, Status=CASE WHEN NEW.Status<>'InOffice' THEN 'Processing' WHEN Status='Closed' THEN 'Waiting' ELSE Status END
            WHERE (No=NEW.RegistryNo OR Id IN (SELECT RegistryId FROM Enclosures WHERE WorkItemId=NEW.Id)) AND NEW.Status NOT IN ('Closed', 'Rejected');
        END;
        """;

    /// <summary>A letter without the owner's own yes can only move on while the mandate it goes by is alive.</summary>
    private const string _mandated = """
        CREATE TRIGGER IF NOT EXISTS Letters_ByMandate BEFORE UPDATE OF State ON Letters
            WHEN NEW.State IN ('Approved', 'Sending') AND NEW.MandateId IS NOT NULL
            AND NOT EXISTS (SELECT 1 FROM Mandates WHERE Id=NEW.MandateId AND RevokedAt IS NULL AND julianday(ExpiresAt) > julianday('now'))
            BEGIN SELECT RAISE(ABORT, 'the mandate is over'); END;
        CREATE TRIGGER IF NOT EXISTS Letters_MandateSealed BEFORE UPDATE OF MandateId ON Letters
            WHEN OLD.State IN ('Approved', 'Sending', 'Sent') BEGIN SELECT RAISE(ABORT, 'an approved letter can not be changed'); END;
        """;

    public CompanyDb(WorkerOptions options) : base(Path.Combine(options.DataFolder, "company.db"), _schema)
    {
        _addColumn("WorkItems", "StartAt", "TEXT");
        _addColumn("WorkItems", "Urgent", "INTEGER NOT NULL DEFAULT 0");
        _addColumn("WorkItems", "Postponed", "INTEGER NOT NULL DEFAULT 0");
        _addColumn("WorkItems", "Careful", "INTEGER NOT NULL DEFAULT 0");
        _addColumn("WorkItems", "Project", "TEXT");
        _addColumn("WorkItems", "Changed", "INTEGER NOT NULL DEFAULT 0");
        _addColumn("Letters", "MandateId", "INTEGER REFERENCES Mandates(Id)");
        _addColumn("Letters", "Held", "TEXT");
        Exec(_mandated);
        if (Count("SELECT COUNT(*) FROM pragma_table_info('Registry') WHERE name='Status'") == 0) _takeOverLetters(Path.Combine(options.DataFolder, "documents") + Path.DirectorySeparatorChar);
        Exec("CREATE INDEX IF NOT EXISTS IX_WorkItems_Registry ON WorkItems(RegistryNo);"
            + "DROP TRIGGER IF EXISTS Registry_NewWork; DROP TRIGGER IF EXISTS Registry_WorkMoved;"
            + "CREATE TRIGGER IF NOT EXISTS Registry_WorkAdded AFTER INSERT ON WorkItems WHEN NEW.RegistryNo IS NOT NULL " + _follow
            + "CREATE TRIGGER IF NOT EXISTS Registry_WorkStepped AFTER UPDATE OF Status ON WorkItems " + _follow
            + "CREATE TRIGGER IF NOT EXISTS Registry_Enclosed AFTER INSERT ON Enclosures BEGIN "
            + "UPDATE Registry SET Status='Processing', ClosedAt=NULL WHERE Id=NEW.RegistryId; END;");
    }

    /// <summary>The book used to hold only letters, without a status. Their numbers stay, the status comes from their tasks.</summary>
    private void _takeOverLetters(string folder) => Exec("""
        ALTER TABLE Registry ADD COLUMN Type TEXT NOT NULL DEFAULT 'Mail';
        ALTER TABLE Registry ADD COLUMN Status TEXT NOT NULL DEFAULT 'Waiting';
        ALTER TABLE Registry ADD COLUMN ClosedAt TEXT;
        ALTER TABLE Registry ADD COLUMN Path TEXT;
        ALTER TABLE Registry ADD COLUMN ArchivePath TEXT;
        UPDATE Registry SET Path=$folder || MailId || '.eml', Status=CASE
            WHEN Kind IS NULL THEN 'Waiting'
            WHEN Kind IN ('Info', 'Ad') OR NOT EXISTS (SELECT 1 FROM WorkItems w WHERE w.RegistryNo=Registry.No AND w.Status NOT IN ('Closed', 'Rejected')) THEN 'Closed'
            WHEN EXISTS (SELECT 1 FROM WorkItems w WHERE w.Id=Registry.WorkItemId AND w.Status='InOffice'
                AND NOT EXISTS (SELECT 1 FROM Notes n WHERE n.WorkItemId=w.Id AND n.Author='owner')) THEN 'Waiting'
            ELSE 'Processing' END;
        UPDATE Registry SET ClosedAt=$now WHERE Status='Closed';
        """, ("$folder", folder), ("$now", DateTime.UtcNow));

    private void _addColumn(string table, string name, string type)
    {
        if (Count($"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name=$name", ("$name", name)) == 0)
            Exec($"ALTER TABLE {table} ADD COLUMN {name} {type}");
    }
}
