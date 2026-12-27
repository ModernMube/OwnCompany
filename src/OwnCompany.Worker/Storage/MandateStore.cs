using OwnCompany.Core;
using OwnCompany.Worker.Mail;

namespace OwnCompany.Worker.Storage;

/// <summary>The mandate can't be given like this, and the message tells the owner why.</summary>
public class MandateRefusedException : Exception
{
    public MandateRefusedException(string message) : base(message) { }
}

/// <summary>
/// The owner's mandates for Szintia. There's only one at a time, and no agent has a tool to give or widen it. Whether a letter fits is
/// decided here by plain rules, a model has no say in that. The database checks again before a letter leaves, see the triggers in CompanyDb.
/// </summary>
public class MandateStore
{
    public const int LongestDays = 30;
    public const int MostLetters = 20;
    private const string _isAlive = "RevokedAt IS NULL AND ExpiresAt > $now";
    private readonly CompanyDb _db;
    private readonly OwnerTime _time;

    public MandateStore(CompanyDb db, OwnerTime time)
    {
        _db = db;
        _time = time;
    }

    /// <summary>The one in force, null if Szintia can't send anything.</summary>
    public Mandate? Current => _db.InTransaction(_current);

    /// <summary>
    /// Takes the place of the one before. With sentAt (when the owner wrote it on Telegram) a later revoke wins, whichever we got to first.
    /// </summary>
    public Mandate Give(MandateEdit edit, DateTime? sentAt = null)
    {
        if (edit.Days is < 1 or > LongestDays) throw new MandateRefusedException(string.Format(Texts.MandateDays, LongestDays));
        if (edit.DailyLimit is < 1 or > MostLetters) throw new MandateRefusedException(string.Format(Texts.MandateLimit, MostLetters));
        string _partners = "";
        if (edit.Partners.Trim() != "")
        {
            List<MimeKit.MailboxAddress>? _all = LetterText.Recipients(edit.Partners.ReplaceLineEndings(",").Trim(' ', ',', ';'));
            if (_all == null) throw new MandateRefusedException(Texts.MandateBadPartner);
            _partners = string.Join(", ", _all.Select(a => a.Address.ToLowerInvariant()).Distinct());
        }
        return _db.InTransaction(s =>
        {
            if (sentAt != null && s.Count("SELECT COUNT(*) FROM MandateStops WHERE At > $sent", ("$sent", sentAt)) > 0)
                throw new MandateRefusedException(Texts.MandateStopped);
            DateTime _now = DateTime.UtcNow;
            _end(s, _now);
            s.Exec("INSERT INTO Mandates(Scope, Partners, DailyLimit, GivenAt, ExpiresAt) VALUES($scope, $partners, $limit, $now, $end)",
                ("$scope", edit.Scope), ("$partners", _partners), ("$limit", edit.DailyLimit), ("$now", _now),
                ("$end", (sentAt ?? _now).AddDays(edit.Days)));
            return _current(s) ?? throw new MandateRefusedException(Texts.MandateOver);
        });
    }

    /// <summary>Ends it on the spot. What's approved by it but not on its way yet stays here too. False if there was none.</summary>
    public bool Revoke(DateTime? sentAt = null) => _db.InTransaction(s =>
    {
        bool _was = _current(s) != null;
        s.Exec("INSERT INTO MandateStops(At) VALUES($at)", ("$at", sentAt ?? DateTime.UtcNow));
        _end(s, DateTime.UtcNow);
        return _was;
    });

    /// <summary>
    /// Can this draft go without the owner? Gives the mandate it goes by, or why it has to wait. Both are null if there's no mandate at all.
    /// asked is the letter it answers. Once the owner has had it in hand, they want to see what became of it.
    /// </summary>
    internal (long? mandate, string? reason) Judge(DbSession s, WorkItem item, LetterEdit letter, string missing, RegistryEntry? asked, bool wasOnDesk)
    {
        if (_current(s) is not { } _mandate) return (null, null);
        List<MimeKit.MailboxAddress>? _to = LetterText.Recipients(letter.To);
        if (_to?.Count != 1) return (null, Texts.HeldRecipient);
        string _address = _to[0].Address.ToLowerInvariant();

        if (wasOnDesk || item.SourceType == "mandate") return (null, Texts.HeldSeen);
        if (_mandate.Scope == MandateScope.Replies && asked == null) return (null, Texts.HeldNotReply);
        if (asked != null && !asked.Address.Equals(_address, StringComparison.OrdinalIgnoreCase)) return (null, Texts.HeldOtherAddress);
        bool _isPartner = _mandate.Partners.Count == 0 ? _isKnown(s, _address) : _mandate.Partners.Contains(_address);
        if (!_isPartner) return (null, Texts.HeldPartner);
        long _before = s.Count("SELECT COUNT(*) FROM Letters WHERE State<>'Draft' AND (WorkItemId=$id OR AnswerTo=$no)", ("$id", item.Id), ("$no", asked?.No));
        if (_before > 0) return (null, Texts.HeldAnswered);
        if (missing != "" || letter.Subject == "" || letter.Body == "" || LetterText.Gaps(letter.Body).Count > 0) return (null, Texts.HeldGaps);
        if (SecretText.IsIn(letter.Subject + "\n" + letter.Body)) return (null, Texts.HeldSecret);
        if (_mandate.SentToday >= _mandate.DailyLimit) return (null, Texts.HeldLimit);
        return (_mandate.Id, null);
    }

    /// <summary>Only what the owner sent themself counts, a mandate can't make new friends.</summary>
    private static bool _isKnown(DbSession s, string address)
        => s.Count("""
            SELECT COUNT(*) FROM Letters l JOIN Registry r ON r.Id=l.RegistryId
            WHERE l.State='Sent' AND l.MandateId IS NULL AND instr(', ' || r.Address || ',', ', ' || $address || ',') > 0
            """, ("$address", address)) > 0;

    private Mandate? _current(DbSession s)
    {
        DateTime _midnight = _time.FromLocal(_time.ToLocal(DateTime.UtcNow).Date);
        int _sent = (int)s.Count("SELECT COUNT(*) FROM Letters WHERE MandateId IS NOT NULL AND ApprovedAt >= $midnight", ("$midnight", _midnight));
        return s.Query($"SELECT Id, Scope, Partners, DailyLimit, GivenAt, ExpiresAt FROM Mandates WHERE {_isAlive}", r => new Mandate(
            r.GetInt64(0),
            Enum.Parse<MandateScope>(r.GetString(1)),
            r.GetString(2).Split(", ", StringSplitOptions.RemoveEmptyEntries).ToList(),
            r.GetInt32(3),
            Core.Db.ReadUtc(r, 4),
            Core.Db.ReadUtc(r, 5),
            _sent), ("$now", DateTime.UtcNow)).FirstOrDefault();
    }

    private static void _end(DbSession s, DateTime now) => s.Exec("UPDATE Mandates SET RevokedAt=$now WHERE RevokedAt IS NULL", ("$now", now));
}
