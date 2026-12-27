using System.Globalization;
using Microsoft.Data.Sqlite;
using OwnCompany.Core;

namespace OwnCompany.Worker.Storage;

/// <summary>Something's wrong with what they wanted to write in. The message is for the owner, so it's Hungarian.</summary>
public class BillRefusedException : Exception
{
    public BillRefusedException(string message) : base(message) { }
}

/// <summary>
/// Zsuzsa's books: what has to be paid, what should come in, and by when. The same bill can only get in once. It's a list and nothing
/// more, no money moves because of it.
/// </summary>
public class BillBook
{
    private const string _columns = "Id, Direction, Kind, Partner, Number, Amount, Currency, Issued, Due, State, PaidAt, RegistryNo, Note";
    private readonly CompanyDb _db;
    private readonly OwnerTime _time;

    public BillBook(CompanyDb db, OwnerTime time)
    {
        _db = db;
        _time = time;
    }

    public DateOnly Today => DateOnly.FromDateTime(_time.ToLocal(DateTime.UtcNow));

    /// <summary>The open ones by deadline, then the rest, latest first.</summary>
    public List<Bill> All() => _db.Query($"""
        SELECT {_columns} FROM Bills ORDER BY State<>'Open', CASE WHEN State='Open' THEN COALESCE(Due, '9999') END, Id DESC LIMIT 1000
        """, _read);

    public List<Bill> Open() => All().Where(b => b.State == BillState.Open).ToList();

    public Bill? Get(long id) => _db.InTransaction(s => _get(s, id));

    /// <summary>Gives back the old one if we have this already.</summary>
    public (Bill bill, bool isNew) Add(BillEdit edit, BillState state, string? registryNo)
    {
        BillEdit _bill = _tidy(edit);
        return _db.InTransaction(s =>
        {
            if (_same(s, _bill, 0) is { } _old) return (_old, false);
            List<(string name, object? value)> _values = _fields(_bill);
            _values.Add(("$state", state));
            _values.Add(("$paid", state == BillState.Paid ? _text(_bill.Issued ?? Today) : null));
            _values.Add(("$no", registryNo));
            _values.Add(("$now", DateTime.UtcNow));
            long _id = s.Query("""
                INSERT INTO Bills(Direction, Kind, Partner, Number, Amount, Currency, Issued, Due, State, PaidAt, RegistryNo, Note, Created)
                VALUES($direction, $kind, $partner, $number, $amount, $currency, $issued, $due, $state, $paid, $no, $note, $now) RETURNING Id
                """, r => r.GetInt64(0), _values.ToArray()).Single();
            Bill _new = _get(s, _id)!;
            _remind(s, _new);
            return (_new, true);
        });
    }

    public bool Change(long id, BillEdit edit)
    {
        BillEdit _bill = _tidy(edit);
        return _db.InTransaction(s =>
        {
            if (_same(s, _bill, id) is { } _old) throw new BillRefusedException(string.Format(Texts.BillTwice, _old.Partner));
            int _count = s.Exec("""
                UPDATE Bills SET Direction=$direction, Kind=$kind, Partner=$partner, Number=$number, Amount=$amount, Currency=$currency,
                    Issued=$issued, Due=$due, Note=$note WHERE Id=$id
                """, _fields(_bill).Append(("$id", id)).ToArray());
            if (_count == 0) return false;
            _remind(s, _get(s, id)!);
            return true;
        });
    }

    /// <summary>Paid, not needed, or open again.</summary>
    public bool Move(long id, BillState state, DateOnly? paidAt) => _db.InTransaction(s =>
    {
        string? _paid = state == BillState.Paid ? _text(paidAt ?? Today) : null;
        int _count = s.Exec("UPDATE Bills SET State=$state, PaidAt=$paid WHERE Id=$id AND State<>$state", ("$state", state), ("$paid", _paid), ("$id", id));
        if (_count == 0) return false;
        _remind(s, _get(s, id)!);
        return true;
    });

    public string Show(Bill bill)
    {
        string _number = bill.Number == "" ? "" : $" ({bill.Number})";
        return $"{bill.Partner}{_number}, {Texts.Money(bill.Amount, bill.Currency)}";
    }

    /// <summary>
    /// The number tells them apart, together with the partner or the amount: names aren't always written the same way. Without a number
    /// it's the same if everything else is.
    /// </summary>
    private static Bill? _same(DbSession s, BillEdit bill, long except)
    {
        string _number = Flat(bill.Number);
        List<Bill> _others = s.Query($"SELECT {_columns} FROM Bills WHERE Id<>$id AND State<>'Cancelled' AND Direction=$direction", _read,
            ("$id", except), ("$direction", bill.Direction));
        foreach (Bill _one in _others.Where(b => Flat(b.Number) == _number))
        {
            bool _isPartner = Flat(_one.Partner) == Flat(bill.Partner);
            bool _isAmount = _one.Amount == bill.Amount && _one.Currency == bill.Currency;
            if (_number != "" && (_isPartner || _isAmount)) return _one;
            if (!_isPartner || !_isAmount) continue;
            if (_one.Kind == bill.Kind && _one.Due == bill.Due && _one.Issued == bill.Issued && _one.Note == bill.Note) return _one;
        }
        return null;
    }

    /// <summary>Letters and digits only, "SZ-2026/12" and "sz 2026 12" are the same.</summary>
    public static string Flat(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToUpperInvariant();

    private static BillEdit _tidy(BillEdit bill)
    {
        BillEdit _bill = bill with
        {
            Partner = _line(bill.Partner, 120),
            Number = _line(bill.Number, 60),
            Currency = _line(bill.Currency, 9).ToUpperInvariant(),
            Note = _line(bill.Note, 400),
        };
        if (_bill.Currency is "" or "FT") _bill = _bill with { Currency = "HUF" };
        if (_bill.Partner == "") throw new BillRefusedException(Texts.BillNeedsPartner);
        if (_bill.Amount is < 0 or > 1_000_000_000_000) throw new BillRefusedException(Texts.BillNeedsAmount);
        if (_bill.Amount == null && _bill.Kind != BillKind.Tax) throw new BillRefusedException(Texts.BillNeedsAmount);
        if (_bill.Currency.Length != 3 || !_bill.Currency.All(char.IsAsciiLetter)) throw new BillRefusedException(Texts.BillBadCurrency);
        return _bill;
    }

    private static string _line(string text, int longest)
        => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Cut(longest, "");

    /// <summary>
    /// Three days before, or on the day if that's past, and once more the day after. Of what should come in we only say if it hasn't.
    /// </summary>
    private void _remind(DbSession s, Bill bill)
    {
        WorkStore.DropReminders(s, $"bill:{bill.Id}:%");
        if (bill.State != BillState.Open || bill.Due == null) return;
        if (bill.Direction == BillDirection.Payable)
        {
            DateTime _before = _morning(bill.Due.Value.AddDays(-3));
            _set(_before > DateTime.UtcNow ? _before : _morning(bill.Due.Value), Texts.BillDue);
        }
        _set(_morning(bill.Due.Value.AddDays(1)), bill.Direction == BillDirection.Payable ? Texts.BillOverdue : Texts.BillNotIn);

        void _set(DateTime when, string text)
        {
            if (when <= DateTime.UtcNow) return;
            WorkStore.SetReminder(s, $"bill:{bill.Id}:{when:yyyyMMddHHmm}", string.Format(text, Show(bill), $"{bill.Due:yyyy.MM.dd.}"), when);
        }
    }

    private DateTime _morning(DateOnly day) => _time.FromLocal(day.ToDateTime(new TimeOnly(9, 0)));

    private static List<(string name, object? value)> _fields(BillEdit bill) => new List<(string name, object? value)>
    {
        ("$direction", bill.Direction), ("$kind", bill.Kind), ("$partner", bill.Partner), ("$number", bill.Number),
        ("$amount", bill.Amount?.ToString(CultureInfo.InvariantCulture)), ("$currency", bill.Currency),
        ("$issued", _text(bill.Issued)), ("$due", _text(bill.Due)), ("$note", bill.Note)
    };

    private static string? _text(DateOnly? day) => day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static DateOnly? _day(SqliteDataReader r, int column)
        => r.IsDBNull(column) ? null : DateOnly.ParseExact(r.GetString(column), "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static Bill? _get(DbSession s, long id) => s.Query($"SELECT {_columns} FROM Bills WHERE Id=$id", _read, ("$id", id)).FirstOrDefault();

    private static Bill _read(SqliteDataReader r) => new Bill(
        r.GetInt64(0),
        Enum.Parse<BillDirection>(r.GetString(1)),
        Enum.Parse<BillKind>(r.GetString(2)),
        r.GetString(3),
        r.GetString(4),
        r.IsDBNull(5) ? null : decimal.Parse(r.GetString(5), CultureInfo.InvariantCulture),
        r.GetString(6),
        _day(r, 7),
        _day(r, 8),
        Enum.Parse<BillState>(r.GetString(9)),
        _day(r, 10),
        r.IsDBNull(11) ? null : r.GetString(11),
        r.GetString(12));
}
