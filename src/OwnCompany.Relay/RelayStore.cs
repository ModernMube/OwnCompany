using OwnCompany.Core;

namespace OwnCompany.Relay;

/// <summary>One piece of a queued message, already cut to Telegram size.</summary>
public record OutboxPart(long Id, string Text);

/// <summary>Everything the VPS has to remember: requests in, texts out, reminders.</summary>
public class RelayStore
{
    private const int _maxLength = 4096;

    private const string _schema = """
        CREATE TABLE IF NOT EXISTS Inbox(
            MessageId INTEGER PRIMARY KEY,
            ChatId INTEGER NOT NULL,
            Text TEXT NOT NULL,
            ReceivedAt TEXT NOT NULL,
            DeliveredAt TEXT);
        CREATE TABLE IF NOT EXISTS Outbox(
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            Key TEXT NOT NULL,
            Part INTEGER NOT NULL,
            Text TEXT NOT NULL,
            CreatedAt TEXT NOT NULL,
            SentAt TEXT,
            Failed INTEGER NOT NULL DEFAULT 0,
            UNIQUE(Key, Part));
        CREATE TABLE IF NOT EXISTS Reminders(
            Key TEXT PRIMARY KEY,
            DueAt TEXT NOT NULL,
            Text TEXT NOT NULL,
            SentAt TEXT);
        """;

    private readonly Db _db;

    public RelayStore(RelayOptions options)
    {
        _db = new Db(options.DbPath, _schema);
    }

    /// <summary>False when we already had it.</summary>
    public bool AddIncoming(RelayMessage message)
        => _db.Exec("INSERT OR IGNORE INTO Inbox(MessageId, ChatId, Text, ReceivedAt) VALUES($id, $chat, $text, $at)",
            ("$id", message.MessageId), ("$chat", message.ChatId), ("$text", message.Text), ("$at", message.ReceivedAt)) > 0;

    public List<RelayMessage> Pending()
        => _db.Query("SELECT MessageId, ChatId, Text, ReceivedAt FROM Inbox WHERE DeliveredAt IS NULL ORDER BY MessageId LIMIT 100",
            r => new RelayMessage(r.GetInt64(0), r.GetInt64(1), r.GetString(2), Db.ReadUtc(r, 3)));

    public long PendingCount() => _db.Count("SELECT COUNT(*) FROM Inbox WHERE DeliveredAt IS NULL");

    public void MarkDelivered(long[] messageIds)
    {
        foreach (long _id in messageIds)
            _db.Exec("UPDATE Inbox SET DeliveredAt=$now WHERE MessageId=$id AND DeliveredAt IS NULL", ("$now", DateTime.UtcNow), ("$id", _id));
    }

    /// <summary>Queues a text for the owner, cut up if it's too long for one Telegram message.</summary>
    public void QueueText(string key, string text)
    {
        List<string> _parts = Split(text);
        for (int i = 0; i < _parts.Count; i++)
            _db.Exec("INSERT OR IGNORE INTO Outbox(Key, Part, Text, CreatedAt) VALUES($key, $part, $text, $now)",
                ("$key", key), ("$part", i), ("$text", _parts[i]), ("$now", DateTime.UtcNow));
    }

    public OutboxPart? NextToSend()
        => _db.Query("SELECT Id, Text FROM Outbox WHERE SentAt IS NULL AND Failed=0 ORDER BY Id LIMIT 1",
            r => new OutboxPart(r.GetInt64(0), r.GetString(1))).FirstOrDefault();

    public void MarkSent(long id) => _db.Exec("UPDATE Outbox SET SentAt=$now WHERE Id=$id", ("$now", DateTime.UtcNow), ("$id", id));

    public void MarkFailed(long id) => _db.Exec("UPDATE Outbox SET Failed=1 WHERE Id=$id", ("$id", id));

    /// <summary>Swaps the unsent reminders for the fresh list, and tells which ones are done.</summary>
    public string[] ReplaceReminders(RelayReminder[] reminders)
    {
        string _json = System.Text.Json.JsonSerializer.Serialize(
            reminders.Select(r => new { r.Key, DueAt = r.DueAt.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ"), r.Text }));

        _db.Exec("""
            DELETE FROM Reminders WHERE SentAt IS NULL;
            INSERT OR IGNORE INTO Reminders(Key, DueAt, Text)
                SELECT value->>'Key', value->>'DueAt', value->>'Text' FROM json_each($json);
            """, ("$json", _json));

        return _db.Query("SELECT Key FROM Reminders WHERE SentAt IS NOT NULL", r => r.GetString(0)).ToArray();
    }

    /// <summary>Moves the due reminders over to the outbox.</summary>
    public void ReleaseDueReminders(DateTime now)
        => _db.Exec("""
            INSERT OR IGNORE INTO Outbox(Key, Part, Text, CreatedAt)
                SELECT 'reminder:' || Key, 0, substr(Text, 1, 4000), $now FROM Reminders WHERE SentAt IS NULL AND DueAt <= $now;
            UPDATE Reminders SET SentAt=$now WHERE SentAt IS NULL AND DueAt <= $now;
            """, ("$now", now));

    /// <summary>Drops old texts from the VPS. Keys stay, so a late resend is still recognised.</summary>
    public void Purge(DateTime olderThan)
        => _db.Exec("""
            DELETE FROM Inbox WHERE DeliveredAt < $limit;
            UPDATE Outbox SET Text='' WHERE SentAt < $limit OR (Failed=1 AND CreatedAt < $limit);
            UPDATE Reminders SET Text='' WHERE SentAt < $limit;
            """, ("$limit", olderThan));

    /// <summary>Breaks at a line end if there is one nearby, otherwise wherever it fits.</summary>
    public static List<string> Split(string text)
    {
        List<string> _parts = new List<string>();
        while (text.Length > _maxLength)
        {
            int _cut = text.LastIndexOf('\n', _maxLength - 1, _maxLength / 2);
            if (_cut <= 0) _cut = _maxLength;
            if (char.IsHighSurrogate(text[_cut - 1])) _cut--;
            _parts.Add(text.Substring(0, _cut));
            text = text.Substring(_cut).TrimStart('\n');
        }
        if (text.Length > 0) _parts.Add(text);
        return _parts;
    }
}
