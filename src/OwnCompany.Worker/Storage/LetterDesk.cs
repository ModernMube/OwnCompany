using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using OwnCompany.Core;
using OwnCompany.Worker.Mail;

namespace OwnCompany.Worker.Storage;

/// <summary>A letter the owner said yes to, with all that's needed to send it. MandateId is set if they said it in advance, by a mandate.</summary>
public record ApprovedLetter(long Id, long WorkItemId, string Account, string To, string Subject, string Body, string? AnswerTo, string Hash,
    DateTime ApprovedAt, byte[]? Raw, long? MandateId = null);

/// <summary>
/// Letters waiting to go out. The colleagues can only put drafts here. Approve is the owner's button in the office and nothing else
/// calls it. The other way through is the owner's mandate, that's for the MandateStore to judge. What gets through is sealed: from there on
/// the text can't change, triggers in the database see to that.
/// </summary>
public class LetterDesk
{
    private const string _columns = "l.WorkItemId, l.Recipient, l.Subject, l.Body, l.Missing, l.AnswerTo, l.State, r.No, l.Error, l.Held";
    private const string _isOnDesk = "EXISTS (SELECT 1 FROM WorkItems w WHERE w.Id=$id AND w.Status='InOffice' AND w.OfficeKind='ApprovalRequest')";
    private readonly CompanyDb _db;
    private readonly Registry _registry;
    private readonly MandateStore _mandates;

    public LetterDesk(CompanyDb db, Registry registry, MandateStore mandates)
    {
        _db = db;
        _registry = registry;
        _mandates = mandates;
    }

    /// <summary>The one still to be sent. A task that was opened again can have older ones too, those are history.</summary>
    public OutgoingLetter? Get(long workId) => _db.Query($"""
        SELECT {_columns} FROM Letters l LEFT JOIN Registry r ON r.Id=l.RegistryId WHERE l.WorkItemId=$id AND l.State<>'Sent'
        """, _read, ("$id", workId)).FirstOrDefault();

    /// <summary>
    /// Ádám's draft, straight to the owner's desk. Without an address it answers the letter given in answerTo, or stays as it was the
    /// last time around. Throws if he came up with an address that we've never seen. If the owner's mandate covers it and there's an account
    /// to send from, it's approved right here, unless Ádám says that the owner has to see it first.
    /// </summary>
    public bool Post(WorkItem item, string text, string? to, string? subject, string? answerTo, string? account = null, bool isForOwner = false)
    {
        Check(item, to, answerTo);
        OutgoingLetter? _last = Get(item.Id);
        Document? _asked = _letter(answerTo ?? item.RegistryNo);
        string? _back = _asked == null ? null : _answerAddress(_asked.Entry);
        bool _isToThem = to == null || to.Equals(_back, StringComparison.OrdinalIgnoreCase) || to.Equals(_asked?.Entry.Address, StringComparison.OrdinalIgnoreCase);
        if (!_isToThem) _asked = null;

        (string _body, string _missing) = LetterText.Split(text);
        string _subject = _asked == null ? subject ?? item.Title : LetterText.AnswerSubject(_asked.Entry.Subject);
        LetterEdit _draft = new LetterEdit(to ?? _back ?? "", _subject, _body);
        string? _answered = _asked?.Entry.No;
        if (to == null && answerTo == null && _last != null)
        {
            _draft = new LetterEdit(_last.To, _last.Subject, _body);
            _answered = _last.AnswerTo;
        }
        return _db.InTransaction(s =>
        {
            if (!WorkStore.IsBeingDone(s, item.Id)) return false;
            long? _mandate = null;
            string? _held = null;
            if (account != null) (_mandate, _held) = _mandates.Judge(s, item, _draft, _missing, _asked?.Entry, _last != null);
            if (_mandate != null && isForOwner) (_mandate, _held) = (null, Texts.HeldByAdam);
            _put(s, item.Id, _draft.To, _draft.Subject, _body, _missing, _answered, _held);
            WorkStore.ToOfficeIn(s, item.Id, OfficeItemKind.ApprovalRequest, Staff.Adam, text, _mandate != null);
            if (_mandate == null) return true;
            return _approve(s, item.Id, new LetterEdit(_draft.To.Trim(), _draft.Subject.ReplaceLineEndings(" ").Trim(), _body), account!, _mandate);
        });
    }

    /// <summary>
    /// An address has to come from the owner's words, now or in the memory, or from the registry, a model could make one up. Throws if it
    /// doesn't.
    /// </summary>
    public void Check(WorkItem item, string? to, string? answerTo)
    {
        if (answerTo != null && _letter(answerTo) == null) throw new ArgumentException($"{answerTo} is not an incoming mail in the registry");
        if (to == null) return;
        List<MimeKit.MailboxAddress>? _given = LetterText.Recipients(to);
        if (_given == null) throw new ArgumentException("'to' has to be an email address");

        List<string> _words = new List<string> { item.Title, item.Details };
        _words.AddRange(_db.InTransaction(s => WorkStore.NotesIn(s, item.Id)).Where(n => n.Author == Staff.Owner).Select(n => n.Text));
        _words.AddRange(_db.Query("SELECT Text FROM Memory WHERE ArchivedAt IS NULL AND (ExpiresAt IS NULL OR ExpiresAt > $now)", r => r.GetString(0),
            ("$now", DateTime.UtcNow)));
        HashSet<string> _said = _words.SelectMany(LetterText.AddressesIn).ToHashSet();
        foreach (string _address in _given.Select(r => r.Address.ToLowerInvariant()))
        {
            if (_said.Contains(_address) || _db.Count("SELECT COUNT(*) FROM Registry WHERE Address=$address", ("$address", _address)) > 0) continue;
            throw new ArgumentException($"nobody gave the address {_address}. Leave 'to' out, the owner will fill it in");
        }
    }

    /// <summary>The owner writes it, or wants to mail a finished text. The task stays on the desk, only as a letter from now on.</summary>
    public bool Start(long workId)
    {
        WorkItem? _item = _db.InTransaction(s => WorkStore.GetIn(s, workId));
        if (_item == null || _item.Status != WorkStatus.InOffice || _item.OfficeKind == OfficeItemKind.ApprovalRequest) return false;
        if (_item.SourceType is "copy" or Agents.StyleBook.Source) return false;
        OutgoingLetter? _last = Get(workId);
        Document? _asked = _letter(_item.RegistryNo);
        string _to = _last?.To ?? (_asked == null ? "" : _answerAddress(_asked.Entry));
        string _subject = _last?.Subject ?? (_asked == null ? _item.Title : LetterText.AnswerSubject(_asked.Entry.Subject));
        string? _answered = _last == null ? _asked?.Entry.No : _last.AnswerTo;
        return _db.InTransaction(s =>
        {
            if (s.Exec("UPDATE WorkItems SET OfficeKind='ApprovalRequest' WHERE Id=$id AND Status='InOffice'", ("$id", workId)) == 0) return false;
            string? _text = null;
            if (_item.OfficeKind == OfficeItemKind.Result) _text = WorkStore.NotesIn(s, workId).LastOrDefault(n => n.Author != Staff.Owner)?.Text;
            (string _body, string _missing) = LetterText.Split(_text ?? "");
            _put(s, workId, _to, _subject, _body, _missing, _answered);
            return true;
        });
    }

    /// <summary>Keeps what the owner changed on it so far.</summary>
    public bool Save(long workId, LetterEdit edit)
        => _db.Exec($"UPDATE Letters SET Recipient=$to, Subject=$subject, Body=$body WHERE WorkItemId=$id AND State IN ('Draft', 'Failed') AND {_isOnDesk}",
            ("$id", workId), ("$to", edit.To), ("$subject", edit.Subject), ("$body", edit.Body)) > 0;

    /// <summary>
    /// The owner's yes to exactly this text. It gets its registry number here, the gate sends nothing without one. False if it isn't
    /// waiting for approval any more, so a second click does nothing.
    /// </summary>
    public bool Approve(long workId, LetterEdit edit, string account) => _db.InTransaction(s => _approve(s, workId, edit, account, null));

    private bool _approve(DbSession s, long workId, LetterEdit edit, string account, long? mandate)
    {
        int _count = s.Exec($"""
            UPDATE Letters SET Recipient=$to, Subject=$subject, Body=$body, Account=$account, Hash=$hash, Raw=NULL, Error=NULL, Held=NULL,
                MandateId=$mandate, ApprovedAt=$now, State='Approved'
            WHERE WorkItemId=$id AND State IN ('Draft', 'Failed') AND {_isOnDesk}
            """, ("$id", workId), ("$to", edit.To), ("$subject", edit.Subject), ("$body", edit.Body), ("$account", account),
            ("$hash", HashOf(account, edit)), ("$mandate", mandate), ("$now", DateTime.UtcNow));
        if (_count == 0) return false;
        (long _id, long? _number, string? _answerTo) = s.Query("SELECT Id, RegistryId, AnswerTo FROM Letters WHERE WorkItemId=$id AND State='Approved'",
            r => (r.GetInt64(0), r.IsDBNull(1) ? (long?)null : r.GetInt64(1), r.IsDBNull(2) ? null : r.GetString(2)), ("$id", workId)).Single();
        long _registryId = _registry.NumberLetter(s, _number, _id, workId, edit, _answerTo);
        s.Exec("UPDATE Letters SET RegistryId=$registry WHERE Id=$id", ("$registry", _registryId), ("$id", _id));
        return true;
    }

    public static string HashOf(string account, LetterEdit letter)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\0', account, letter.To, letter.Subject, letter.Body))));

    /// <summary>Letters in this state, the oldest approval first.</summary>
    public List<ApprovedLetter> In(LetterState state)
        => _db.Query("""
            SELECT Id, WorkItemId, Account, Recipient, Subject, Body, AnswerTo, Hash, ApprovedAt, Raw, MandateId FROM Letters
            WHERE State=$state AND RegistryId IS NOT NULL ORDER BY ApprovedAt
            """, r => new ApprovedLetter(
                r.GetInt64(0),
                r.GetInt64(1),
                r.GetString(2),
                r.GetString(3),
                r.GetString(4),
                r.GetString(5),
                r.IsDBNull(6) ? null : r.GetString(6),
                r.GetString(7),
                Core.Db.ReadUtc(r, 8),
                r.IsDBNull(9) ? null : r.GetFieldValue<byte[]>(9),
                r.IsDBNull(10) ? null : r.GetInt64(10)), ("$state", state));

    /// <summary>False if the mandate it was approved by has ended since. The owner's own yes doesn't run out.</summary>
    public bool IsAllowed(ApprovedLetter letter) => letter.MandateId == null || _mandates.Current?.Id == letter.MandateId;

    /// <summary>Written down before it's handed over, so after a crash we know that it may have gone out.</summary>
    public bool SetSending(long id, byte[] raw)
        => _db.Exec("UPDATE Letters SET State='Sending', Raw=$raw WHERE Id=$id AND State='Approved'", ("$raw", raw), ("$id", id)) > 0;

    /// <summary>
    /// It's out. The task is done, and so is the letter it answered. If it went by a mandate, the owner gets it on the desk to look at.
    /// </summary>
    public void SetSent(ApprovedLetter letter, string mailId) => _db.InTransaction(s =>
    {
        s.Exec("UPDATE Letters SET State='Sent', MailId=$mail WHERE Id=$id AND State='Sending'", ("$mail", mailId), ("$id", letter.Id));
        s.Exec("UPDATE Registry SET Status='Closed', At=$now, ClosedAt=$now WHERE Id=(SELECT RegistryId FROM Letters WHERE Id=$id)",
            ("$now", DateTime.UtcNow), ("$id", letter.Id));
        WorkStore.CloseSent(s, letter.WorkItemId, letter.AnswerTo);

        string _word = string.Format(Texts.LetterSent, letter.Subject, letter.To);
        if (letter.MandateId != null) _word = string.Format(Texts.MandateSent, letter.Subject, letter.To, _showSent(s, letter).Id);
        WorkStore.Tell(s, "sent:" + letter.Id, _word);
        return true;
    });

    private static WorkItem _showSent(DbSession s, ApprovedLetter letter)
    {
        string _no = s.Query("SELECT r.No FROM Registry r JOIN Letters l ON l.RegistryId=r.Id WHERE l.Id=$id", r => r.GetString(0), ("$id", letter.Id)).Single();
        string _facts = string.Format(Texts.MandateSentFacts, _no);
        if (letter.AnswerTo != null) _facts += "\n" + string.Format(Texts.AnswerTo, letter.AnswerTo);
        NewWork _notice = new NewWork(string.Format(Texts.MandateSentTitle, letter.Subject), _facts, "mandate", letter.Id.ToString()) { Assignee = Staff.Adam };
        return WorkStore.Show(s, _notice, Staff.Szintia, string.Format(Texts.MandateSentText, letter.To, letter.Subject, letter.Body));
    }

    /// <summary>Back to the owner. It never goes out again without a new approval.</summary>
    public void SetFailed(ApprovedLetter letter, string error) => _db.InTransaction(s =>
    {
        s.Exec("UPDATE Letters SET State='Failed', Error=$error WHERE Id=$id AND State IN ('Approved', 'Sending')", ("$error", error), ("$id", letter.Id));
        string _word = string.Format(Texts.LetterNotSent, letter.Subject, letter.WorkItemId, error);
        WorkStore.Tell(s, $"unsent:{letter.Id}:{letter.ApprovedAt:yyyyMMddHHmmss}", _word);
        return true;
    });

    public bool IsKnown(string mailId) => _db.Count("SELECT COUNT(*) FROM Letters WHERE MailId=$id", ("$id", mailId)) > 0;

    /// <summary>Gmail's id of the letter to answer, if it came to this account.</summary>
    public string? MailIdOf(string? no, string account)
        => _db.Query("SELECT MailId FROM Registry WHERE No=$no AND Type='Mail' AND Account=$account", r => r.GetString(0),
            ("$no", no), ("$account", account)).FirstOrDefault();

    private Document? _letter(string? no)
    {
        Document? _found = no == null ? null : _registry.Read(no);
        return _found?.Entry.Type == DocumentType.Mail ? _found : null;
    }

    private static string _answerAddress(RegistryEntry letter)
    {
        if (!File.Exists(letter.Path)) return letter.Address;
        return LetterText.AnswerAddress(File.ReadAllBytes(letter.Path)) ?? letter.Address;
    }

    private static void _put(DbSession s, long workId, string to, string subject, string body, string missing, string? answerTo, string? held = null)
    {
        s.Exec("""
            INSERT INTO Letters(WorkItemId, Recipient, Subject, Body, Missing, AnswerTo, Held, State) VALUES($id, $to, $subject, $body, $missing, $answer, $held, 'Draft')
            ON CONFLICT(WorkItemId) WHERE State<>'Sent' DO UPDATE SET Recipient=excluded.Recipient, Subject=excluded.Subject, Body=excluded.Body, Missing=excluded.Missing,
                AnswerTo=excluded.AnswerTo, Held=excluded.Held, State='Draft', Error=NULL
            """, ("$id", workId), ("$to", to), ("$subject", subject), ("$body", body), ("$missing", missing), ("$answer", answerTo), ("$held", held));
        WorkStore.RemindOfApproval(s, workId);
    }

    private static OutgoingLetter _read(SqliteDataReader r) => new OutgoingLetter(
        r.GetInt64(0),
        r.GetString(1),
        r.GetString(2),
        r.GetString(3),
        r.GetString(4),
        r.IsDBNull(5) ? null : r.GetString(5),
        Enum.Parse<LetterState>(r.GetString(6)),
        r.IsDBNull(7) ? null : r.GetString(7),
        r.IsDBNull(8) ? null : r.GetString(8),
        r.IsDBNull(9) ? null : r.GetString(9));
}
