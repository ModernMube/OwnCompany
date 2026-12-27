using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnCompany.Core;

namespace OwnCompany.App.ViewModels;

/// <summary>One line of Zsuzsa's books in the list.</summary>
public class BillCard
{
    public Bill Bill { get; }

    public BillCard(Bill bill) { Bill = bill; }

    public string Partner => Bill.Partner;
    public string Amount => (Bill.Direction == BillDirection.Receivable ? "+" : "") + Words.Money(Bill.Amount, Bill.Currency);
    public bool IsLate => Bill.State == BillState.Open && Bill.Due < DateOnly.FromDateTime(DateTime.Today);
    public string Line => Bill.Number == "" ? State : $"{State} · {Bill.Number}";

    /// <summary>Paid when, or till when it can wait.</summary>
    public string State
    {
        get
        {
            if (Bill.State == BillState.Paid) return "Kifizetve: " + Words.Day(Bill.PaidAt);
            if (Bill.State == BillState.Cancelled) return "Törölve";
            if (Bill.Due == null) return "Nincs határideje";
            return (IsLate ? "Lejárt: " : "Határidő: ") + Words.Day(Bill.Due);
        }
    }
}

/// <summary>What has to be paid and what should come in. The owner can correct everything here, and says when something's been paid.</summary>
public partial class FinanceViewModel : ObservableObject
{
    private readonly CompanyClient _client;
    private List<Bill> _all = new List<Bill>();
    private bool _isRefilling;
    private bool _isLoaded;

    [ObservableProperty] private List<BillCard> _bills = new List<BillCard>();
    [ObservableProperty] private string _statement = "";
    [ObservableProperty] private string _totals = "";
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private Choice<string> _shelf;
    [ObservableProperty] private BillCard? _selected;

    /// <summary>The one on the right. Null while a new one is being written, or when nothing is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen), nameof(IsEmpty), nameof(Title), nameof(Facts))]
    [NotifyPropertyChangedFor(nameof(CanPay), nameof(CanReopen), nameof(HasDocument))]
    private Bill? _opened;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen), nameof(IsEmpty), nameof(Title), nameof(Facts))]
    private bool _isNew;

    [ObservableProperty] private Choice<BillDirection> _direction;
    [ObservableProperty] private Choice<BillKind> _kind;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _partner = "";

    [ObservableProperty] private string _number = "";
    [ObservableProperty] private string _amount = "";
    [ObservableProperty] private string _currency = "HUF";
    [ObservableProperty] private DateTime? _issued;
    [ObservableProperty] private DateTime? _due;
    [ObservableProperty] private string _note = "";

    /// <summary>Somebody wants to see the document, the registry is another room.</summary>
    public event Action<string>? DocumentWanted;

    public FinanceViewModel(CompanyClient client)
    {
        _client = client;
        _shelf = Shelves[0];
        _direction = Directions[0];
        _kind = Kinds[0];
    }

    public Person Keeper => Person.Of(Staff.Zsuzsa);
    public bool IsOpen => Opened != null || IsNew;
    public bool IsEmpty => !IsOpen;
    public bool CanPay => Opened?.State == BillState.Open;
    public bool CanReopen => Opened != null && !CanPay;
    public bool HasDocument => Opened?.RegistryNo != null;
    public string Title => IsNew ? "Új tétel" : Opened?.Partner ?? "";
    public string Facts
    {
        get
        {
            if (Opened == null) return "";
            string _from = Opened.RegistryNo == null ? "Nem tartozik hozzá iktatott dokumentum" : "Ebből a dokumentumból: " + Opened.RegistryNo;
            return $"#{Opened.Id} · {new BillCard(Opened).State}\n{_from}";
        }
    }

    public List<Choice<string>> Shelves { get; } = new List<Choice<string>>
    {
        new Choice<string>("Fizetendő", "pay"),
        new Choice<string>("Várt bevétel", "come"),
        new Choice<string>("Kifizetett", "paid"),
        new Choice<string>("Törölt", "gone")
    };
    public List<Choice<BillDirection>> Directions { get; } = new List<Choice<BillDirection>>
    {
        new Choice<BillDirection>("Nekem kell fizetni", BillDirection.Payable),
        new Choice<BillDirection>("Nekem fizetnek", BillDirection.Receivable)
    };
    public List<Choice<BillKind>> Kinds { get; } = new List<Choice<BillKind>>
    {
        new Choice<BillKind>("Számla", BillKind.Invoice),
        new Choice<BillKind>("Adó, járulék", BillKind.Tax)
    };

    /// <summary>What's being typed stays, unless that bill is different by now.</summary>
    public async Task Update()
    {
        List<Bill> _fresh = await _client.Bills();
        if (_isLoaded && _fresh.SequenceEqual(_all)) return;
        _isLoaded = true;
        _all = _fresh;
        _fill();
        Bill? _now = _all.FirstOrDefault(b => b.Id == Opened?.Id);
        if (Opened != null && _now != Opened) _open(_now);
    }

    private void _fill()
    {
        long? _id = Opened?.Id;
        List<BillCard> _cards = _all.Where(b => _isOnShelf(b) && _isFound(b)).Select(b => new BillCard(b)).ToList();
        _isRefilling = true;
        Bills = _cards;
        Selected = Bills.FirstOrDefault(c => c.Bill.Id == _id);
        _isRefilling = false;
        int _late = _cards.Count(c => c.IsLate);
        if (_cards.Count == 0) Statement = "Itt nincs semmi.";
        else Statement = _late == 0 ? $"{_cards.Count} tétel." : $"{_cards.Count} tétel, ebből {_late} lejárt.";
        Totals = _sums(_cards);
    }

    private bool _isOnShelf(Bill bill) => Shelf.Value switch
    {
        "pay" => bill.State == BillState.Open && bill.Direction == BillDirection.Payable,
        "come" => bill.State == BillState.Open && bill.Direction == BillDirection.Receivable,
        "paid" => bill.State == BillState.Paid,
        _ => bill.State == BillState.Cancelled
    };

    private bool _isFound(Bill bill)
    {
        string _where = $"{bill.Partner} {bill.Number} {bill.Note}";
        return CultureInfo.InvariantCulture.CompareInfo.IndexOf(_where, Search.Trim(), CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
    }

    /// <summary>One line per currency. Only the paid ones have both directions mixed.</summary>
    private string _sums(List<BillCard> cards)
    {
        List<string> _lines = new List<string>();
        foreach (IGrouping<(BillDirection, string), BillCard> _group in cards.GroupBy(c => (c.Bill.Direction, c.Bill.Currency)).OrderBy(g => g.Key))
        {
            (BillDirection _way, string _money) = _group.Key;
            string _name = "Összesen: ";
            if (Shelf.Value == "paid") _name = _way == BillDirection.Payable ? "Kiadás: " : "Bevétel: ";
            _lines.Add(_name + Words.Money(_group.Sum(c => c.Bill.Amount ?? 0), _money));
        }
        return string.Join("\n", _lines);
    }

    private void _open(Bill? bill)
    {
        IsNew = false;
        Opened = bill;
        if (bill == null) return;
        Direction = Directions.First(d => d.Value == bill.Direction);
        Kind = Kinds.First(k => k.Value == bill.Kind);
        Partner = bill.Partner;
        Number = bill.Number;
        Amount = bill.Amount?.ToString("0.##", CultureInfo.GetCultureInfo("hu-HU")) ?? "";
        Currency = bill.Currency;
        Issued = bill.Issued?.ToDateTime(TimeOnly.MinValue);
        Due = bill.Due?.ToDateTime(TimeOnly.MinValue);
        Note = bill.Note;
    }

    [RelayCommand]
    private void StartNew()
    {
        Selected = null;
        _open(new Bill(0, BillDirection.Payable, BillKind.Invoice, "", "", null, "HUF", null, null, BillState.Open, null, null, ""));
        Opened = null;
        IsNew = true;
        Message = "";
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private Task Save() => _try(async () =>
    {
        decimal? _sum = null;
        string _typed = string.Concat(Amount.Where(c => !char.IsWhiteSpace(c))).Replace(',', '.');
        if (_typed != "")
        {
            if (!decimal.TryParse(_typed, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal _value))
                return "Az összeget számjegyekkel írd, például 18420 vagy 12,50.";
            _sum = _value;
        }
        BillEdit _edit = new BillEdit(Direction.Value, Kind.Value, Partner.Trim(), Number.Trim(), _sum, Currency.Trim(), _day(Issued), _day(Due), Note.Trim());
        List<long> _before = _all.Select(b => b.Id).ToList();
        if (await _client.SaveBill(Opened?.Id, _edit) is { } _problem) return _problem;
        bool _wasNew = IsNew;
        await Update();
        if (_wasNew) _open(_all.FirstOrDefault(b => !_before.Contains(b.Id)));
        _fill();
        return "Elmentve.";
    });

    private bool CanSave() => !string.IsNullOrWhiteSpace(Partner);

    [RelayCommand]
    private Task Pay() => _move(BillState.Paid);

    [RelayCommand]
    private Task Reopen() => _move(BillState.Open);

    [RelayCommand]
    private Task Cancel() => _move(BillState.Cancelled);

    [RelayCommand]
    private void ShowDocument() { if (Opened?.RegistryNo is { } _no) DocumentWanted?.Invoke(_no); }

    private Task _move(BillState state) => _try(async () =>
    {
        if (Opened != null) await _client.MoveBill(Opened.Id, new BillMove(state));
        await Update();
        return "";
    });

    private static DateOnly? _day(DateTime? date) => date == null ? null : DateOnly.FromDateTime(date.Value);

    partial void OnSearchChanged(string value) => _fill();
    partial void OnShelfChanged(Choice<string> value) => _fill();

    partial void OnSelectedChanged(BillCard? value)
    {
        if (_isRefilling || value == null || value.Bill.Id == Opened?.Id) return;
        Message = "";
        _open(value.Bill);
    }

    private async Task _try(Func<Task<string>> step)
    {
        try
        {
            Message = await step();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Message = "Nem sikerült, a háttérprogram nem válaszol.";
        }
    }
}
