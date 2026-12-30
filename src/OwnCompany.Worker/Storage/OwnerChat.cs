using OwnCompany.Core;

namespace OwnCompany.Worker.Storage;

/// <summary>One line of the talk between the owner and Szintia.</summary>
public record ChatLine(bool FromOwner, string Text);

/// <summary>Waits to be handed to the VPS.</summary>
public record QueuedText(string Key, string Text, DateTime At);

/// <summary>The Telegram conversation as the main machine sees it, plus the texts still to be handed to the VPS.</summary>
public class OwnerChat
{
    private readonly CompanyDb _db;

    public OwnerChat(CompanyDb db) { _db = db; }

    /// <summary>The last few lines in order, always starting with the owner.</summary>
    public List<ChatLine> Recent(int count)
        => _db.Query("SELECT FromOwner, Text FROM (SELECT * FROM ChatLog ORDER BY Id DESC LIMIT $count) ORDER BY Id",
                r => new ChatLine(r.GetBoolean(0), r.GetString(1)), ("$count", count))
            .SkipWhile(l => !l.FromOwner).ToList();

    /// <summary>Queues a text for Telegram. Same key twice counts as one.</summary>
    public void Send(string key, string text)
        => _db.Exec("INSERT OR IGNORE INTO Outbox(Key, Text, CreatedAt) VALUES($key, $text, $now)",
            ("$key", key), ("$text", text), ("$now", DateTime.UtcNow));

    /// <summary>Same, but it's part of the talk too, so Szintia knows later that she said it.</summary>
    public void Say(string key, string text)
        => _db.InTransaction(s =>
        {
            int _count = s.Exec("INSERT OR IGNORE INTO Outbox(Key, Text, CreatedAt) VALUES($key, $text, $now)", ("$key", key), ("$text", text), ("$now", DateTime.UtcNow));
            return _count > 0 && s.Exec("INSERT INTO ChatLog(FromOwner, Text, At) VALUES(0, $text, $now)", ("$text", text), ("$now", DateTime.UtcNow)) > 0;
        });

    public List<QueuedText> Unsent()
        => _db.Query("SELECT Key, Text, CreatedAt FROM Outbox WHERE HandedOverAt IS NULL ORDER BY CreatedAt, rowid",
            r => new QueuedText(r.GetString(0), r.GetString(1), Core.Db.ReadUtc(r, 2)));

    public void MarkHandedOver(string key)
        => _db.Exec("UPDATE Outbox SET HandedOverAt=$now WHERE Key=$key", ("$now", DateTime.UtcNow), ("$key", key));
}
