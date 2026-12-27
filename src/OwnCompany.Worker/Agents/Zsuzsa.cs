using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using OwnCompany.Core;
using OwnCompany.Worker.Files;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Worker.Agents;

/// <summary>
/// The accountant. The invoices come to her from Brigi's registry by themselves, the rest through Ádám. Whatever number she writes down
/// has to be there in the document or in the task, the program looks it up. She has no tool that could pay anything.
/// </summary>
public class Zsuzsa : Colleague
{
    public const string Source = "invoice";
    private const int _longestText = 14_000;

    public Zsuzsa(DeskTools tools) : base(StaffList.Of(Staff.Zsuzsa), tools) { }

    protected override Task Handle(WorkItem item, CancellationToken token) => item.SourceType == Source ? _record(item, token) : base.Handle(item, token);

    protected override void GiveUp(WorkItem item, string reason)
    {
        if (item.SourceType == Source) Tools.Work.ToOffice(item.Id, OfficeItemKind.Question, Staff.Zsuzsa, Texts.InvoiceUnclear);
        else base.GiveUp(item, reason);
    }

    /// <summary>She can only mark something as paid if the owner's words are behind it, a letter that says "paid" isn't enough.</summary>
    protected override Task<string> Do(WorkItem item, CancellationToken token)
    {
        string _request = Describe(item) + _attachments(item.RegistryNo);
        List<string> _papers = Tools.Registry.PapersOf(item);
        string _source = _request + string.Concat(_papers.Select(no => "\n" + Tools.Registry.Read(no)!.Text));
        List<AgentTool> _tools = new List<AgentTool>
        {
            new AgentTool("bills_list", "Lists what's in the books, with totals. Open ones first, by deadline.",
                new ToolField[]
                {
                    new ToolField("state", "open or paid. Leave out for open", false),
                    new ToolField("words", "A part of the partner's name or of the number", false)
                },
                input => _list(input.Optional("state") == "paid" ? BillState.Paid : BillState.Open, input.Optional("words") ?? "")),
            _save(_source, item.RegistryNo ?? (_papers.Count == 1 ? _papers[0] : null), new List<Bill>()),
        };
        if (_papers.Count == 0) _tools.Add(_paid());
        _tools.AddRange(Reading(item));
        return Tools.Runner.Run(Staff.Zsuzsa, item.Id, new List<ChatLine>(), _request, _tools.ToArray(), item.IsCareful, token);
    }

    /// <summary>One document from the registry. What comes out is in the books, her closing words don't matter.</summary>
    private async Task _record(WorkItem item, CancellationToken token)
    {
        List<WorkNote> _notes = Tools.Work.Notes(item.Id);
        List<string> _said = _notes.Where(n => n.Author == Staff.Owner).Select(n => n.Text).ToList();
        string _document = _read(item.RegistryNo!);
        List<Bill> _saved = new List<Bill>();
        string? _question = null;
        string? _nothing = null;
        List<AgentTool> _tools = new List<AgentTool>
        {
            _save(_document + "\n" + string.Join("\n", _said), item.RegistryNo, _saved),
            new AgentTool("ask_owner", "Asks the owner, if you can't tell something that matters. The document comes back to you with the answer.",
                new ToolField[] { new ToolField("question", "One short question in Hungarian. Say what the document is and what you know already") },
                input => { _question = input.Text("question"); return "The owner gets it. Finish now."; }),
            new AgentTool("nothing_to_record", "For a document that has no bill in it after all.",
                new ToolField[] { new ToolField("why", "In Hungarian, a few words") },
                input => { _nothing = input.Text("why"); return "Noted. Finish now."; }),
        };
        if (_said.Count > 0) _tools.Add(_paid());

        StringBuilder _request = new StringBuilder($"[now {Tools.Time.Show(DateTime.UtcNow)}]\nRecord what's in this document from the registry.\n{_document}");
        if (_notes.Count > 0) _request.AppendLine("\n\nWhat was said about it so far, the last line is the newest:");
        foreach (WorkNote _note in _notes) _request.AppendLine($"{(_note.Author == Staff.Owner ? "Owner" : "You")}: {_note.Text}");
        await Tools.Runner.Run(Staff.Zsuzsa, item.Id, new List<ChatLine>(), _request.ToString(), _tools.ToArray(), item.IsCareful, token);

        if (_question != null)
        {
            Tools.Work.ToOffice(item.Id, OfficeItemKind.Question, Staff.Zsuzsa, _question);
            return;
        }
        if (_saved.Count == 0 && _nothing == null && _said.Count == 0) throw new AgentFailedException("nothing was recorded");
        string _result = string.Join("\n", _saved.Select(b => string.Format(Texts.BillRecorded, Tools.Bills.Show(b))));
        if (_saved.Count == 0) _result = string.Format(Texts.NothingRecorded, _nothing ?? "-");
        if (Tools.Work.FinishSubtask(item, _result)) Tools.Audit.Write(Staff.Zsuzsa, "recorded", item.Id, string.Join(", ", _saved.Select(b => "#" + b.Id)));
        foreach (Bill _bill in _saved.Where(b => b.State == BillState.Open && b.Direction == BillDirection.Payable))
        {
            string _due = _bill.Due == null ? Texts.NoDue : $"{_bill.Due:yyyy.MM.dd.}";
            Tools.Chat.Send("bill:" + _bill.Id, string.Format(Texts.BillToPay, Tools.Staff.NameOf(Staff.Zsuzsa), Tools.Bills.Show(_bill), _due));
        }
    }

    private AgentTool _save(string source, string? registryNo, List<Bill> saved) => new AgentTool("bill_save",
        "Writes one bill or tax into the books. The program checks that the number, the amount and the dates are really there in what you got.",
        new ToolField[]
        {
            new ToolField("kind", "invoice, or tax for anything owed to the state"),
            new ToolField("direction", "payable if the owner has to pay it, receivable if it is paid to the owner"),
            new ToolField("partner", "The other side: who issued it, or who the owner billed. For a tax its name, like ÁFA 2026. november"),
            new ToolField("number", "Number of the invoice, exactly as written. Leave out if there is none", false),
            new ToolField("amount", "The gross total, digits only, a dot for decimals: 18420 or 12.50. Can only be left out for a tax", false),
            new ToolField("currency", "Three letters, HUF if left out", false),
            new ToolField("issued", "yyyy-MM-dd, if it's there", false),
            new ToolField("due", "Payment deadline, yyyy-MM-dd, only if the date itself is there. Never work it out", false),
            new ToolField("paid", "yes, if it says that it has been paid, or that it's taken from a card or an account automatically", false),
            new ToolField("note", "Anything else worth knowing, in Hungarian, one short sentence", false),
        },
        input =>
        {
            decimal? _amount = null;
            string? _digits = input.Optional("amount");
            if (_digits != null)
            {
                if (!decimal.TryParse(_digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal _value))
                    throw new ArgumentException("amount has to be digits, with a dot for decimals");
                _amount = _value;
            }
            string _number = input.Optional("number") ?? "";
            DateOnly? _issued = _date(input, "issued", source);
            DateOnly? _due = _date(input, "due", source);
            if (_amount != null && !AmountsIn(source).Contains(_amount.Value)) throw new ArgumentException($"the amount {_digits} isn't in there. Copy it, don't calculate");
            if (_number != "" && !BillBook.Flat(source).Contains(BillBook.Flat(_number))) throw new ArgumentException($"the number {_number} isn't in there, copy it exactly");
            string _way = input.Text("direction");
            if (_way is not ("payable" or "receivable")) throw new ArgumentException("direction has to be payable or receivable");
            string _what = input.Text("kind");
            if (_what is not ("invoice" or "tax")) throw new ArgumentException("kind has to be invoice or tax");

            BillEdit _edit = new BillEdit(
                _way == "payable" ? BillDirection.Payable : BillDirection.Receivable,
                _what == "tax" ? BillKind.Tax : BillKind.Invoice,
                input.Text("partner"), _number, _amount, input.Optional("currency") ?? "HUF", _issued, _due, input.Optional("note") ?? "");
            bool _isPaid = input.Optional("paid") == "yes";
            (Bill _bill, bool _isNew) = _allowed(() => Tools.Bills.Add(_edit, _isPaid ? BillState.Paid : BillState.Open, registryNo));
            saved.Add(_bill);
            if (_isNew) return $"Saved as #{_bill.Id}.";
            string _old = $"This one is in the books already as #{_bill.Id}, it is {_bill.State.ToString().ToLower()}. Nothing was added.";
            return _isPaid && _bill.State == BillState.Open ? _old + " Only the owner can say that it's been paid." : _old;
        });

    private AgentTool _paid() => new AgentTool("bill_paid", "Marks a bill as paid, only if the owner said it is.",
        new ToolField[] { new ToolField("id", "Its number in the books, digits only"), new ToolField("date", "When, yyyy-MM-dd. Leave out for today", false) },
        input =>
        {
            if (!long.TryParse(input.Text("id").TrimStart('#'), out long _id) || Tools.Bills.Get(_id) is not { } _bill) throw new ArgumentException("no such bill");
            if (_bill.State != BillState.Open) return $"It is {_bill.State.ToString().ToLower()} already.";
            Tools.Bills.Move(_id, BillState.Paid, _date(input, "date", null));
            return $"#{_id} is paid: {Tools.Bills.Show(_bill)}";
        });

    private string _list(BillState state, string words)
    {
        List<Bill> _all = Tools.Bills.All().Where(b => b.State == state && BillBook.Flat(b.Partner + b.Number).Contains(BillBook.Flat(words))).ToList();
        if (_all.Count == 0) return "Nothing like that in the books.";
        List<string> _lines = _all.Take(60).Select(_line).ToList();
        foreach (IGrouping<(BillDirection, string), Bill> _group in _all.GroupBy(b => (b.Direction, b.Currency)))
        {
            (BillDirection _way, string _currency) = _group.Key;
            string _sum = Texts.Money(_group.Sum(b => b.Amount ?? 0), _currency);
            _lines.Add($"Total {_way.ToString().ToLower()}: {_sum} in {_group.Count()} items");
        }
        return string.Join("\n", _lines);
    }

    private string _line(Bill bill)
    {
        string _text = $"#{bill.Id} {bill.Direction.ToString().ToLower()} {bill.Kind.ToString().ToLower()}, {Tools.Bills.Show(bill)}";
        _text += $", issued {_show(bill.Issued)}, due {_show(bill.Due)}";
        if (bill.PaidAt != null) _text += ", paid " + _show(bill.PaidAt);
        if (bill.RegistryNo != null) _text += ", " + bill.RegistryNo;
        if (bill.Note != "") _text += " - " + bill.Note;
        return _text;
    }

    private static string _show(DateOnly? day) => day == null ? "-" : day.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>The invoice itself is mostly a PDF on the letter.</summary>
    private string _read(string no) => Tools.Registry.Quote(no, _longestText) + _attachments(no);

    private string _attachments(string? no)
    {
        if (no == null || Tools.Registry.Read(no)?.Entry is not { Type: DocumentType.Mail, Path: { } _path } || !File.Exists(_path)) return "";
        StringBuilder _text = new StringBuilder();
        foreach ((string _name, string _content) in DocumentText.Attachments(_path))
        {
            string _part = _content == "" ? "[the program can't read this one]" : _content.Cut(_longestText, "\n[the rest is cut]");
            _text.Append($"\n\n<letter attachment=\"{Registry.Harmless(_name).Replace("\"", "")}\">\n{Registry.Harmless(_part)}\n</letter>");
        }
        return _text.ToString();
    }

    /// <summary>Every amount in a text, however it's written: 18 420, 18.420,00 or 1,234.50.</summary>
    public static HashSet<decimal> AmountsIn(string text)
    {
        HashSet<decimal> _all = new HashSet<decimal>();
        const string _grouped = @"(?<!\d)\d{1,3}(?:([ .,'\u00a0\u202f\u2009])\d{3})(?:\1\d{3})*(?!\d)(?:[.,]\d{1,2}(?!\d))?";
        foreach (Match _one in Regex.Matches(text, _grouped + @"|\d+(?:[.,]\d{1,2}(?!\d))?"))
        {
            Match _parts = Regex.Match(_one.Value, @"^(.*?)(?:[.,](\d{1,2}))?$");
            string _whole = string.Concat(_parts.Groups[1].Value.Where(char.IsDigit));
            string _cents = _parts.Groups[2].Success ? _parts.Groups[2].Value : "0";
            if (decimal.TryParse(_whole + "." + _cents, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal _value)) _all.Add(_value);
        }
        return _all;
    }

    /// <summary>With a source the date has to be written in it, in any of the usual ways.</summary>
    private static DateOnly? _date(ToolInput input, string field, string? source)
    {
        if (input.Optional(field) is not { } _text) return null;
        if (!DateOnly.TryParseExact(_text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly _day))
            throw new ArgumentException($"{field} has to be yyyy-MM-dd");
        if (source != null && !HasDate(source, _day))
            throw new ArgumentException($"the date {_text} isn't in there. Leave {field} out, and say in the note what it says");
        return _day;
    }

    /// <summary>Year first, day first or month first, the month as a number or as a Hungarian or English word.</summary>
    public static bool HasDate(string text, DateOnly day)
    {
        const string _gap = @"[\s./-]{1,3}";
        string _hungarian = CultureInfo.GetCultureInfo("hu-HU").DateTimeFormat.GetMonthName(day.Month);
        string _english = day.ToString("MMMM", CultureInfo.InvariantCulture);
        string _month = $"(?:0?{day.Month}|{_hungarian}|{_english}|{_english[..3]})";
        string _day = $"0?{day.Day}(?:st|nd|rd|th)?,?";
        string[] _ways =
        {
            $"{day.Year}{_gap}{_month}{_gap}{_day}",
            $"{_day}{_gap}{_month}{_gap}{day.Year}",
            $"{_month}{_gap}{_day}{_gap}{day.Year}",
            $"{day:yyyyMMdd}"
        };
        return Regex.IsMatch(text, $@"(?<!\d)(?:{string.Join('|', _ways)})(?!\d)", RegexOptions.IgnoreCase);
    }

    private static T _allowed<T>(Func<T> step)
    {
        try { return step(); }
        catch (BillRefusedException ex) { throw new ArgumentException(ex.Message); }
    }
}
