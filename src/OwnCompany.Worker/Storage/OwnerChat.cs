using OwnCompany.Core;

namespace OwnCompany.Worker.Storage;

/// <summary>One line of the talk between the owner and Szintia.</summary>
public record ChatLine(bool FromOwner, string Text);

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

    public List<OutgoingText> Unsent()
        => _db.Query("SELECT Key, Text FROM Outbox WHERE HandedOverAt IS NULL ORDER BY CreatedAt, rowid",
            r => new OutgoingText(r.GetString(0), r.GetString(1)));

    public void MarkHandedOver(string key)
        => _db.Exec("UPDATE Outbox SET HandedOverAt=$now WHERE Key=$key", ("$now", DateTime.UtcNow), ("$key", key));
}
