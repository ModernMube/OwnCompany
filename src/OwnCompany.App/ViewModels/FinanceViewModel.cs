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
    public string Line => Bill.State switch
    {
        BillState.Paid => $"Kifizetve: {Words.Day(Bill.PaidAt)}",
        BillState.Cancelled => "Törölve",
        _ => Bill.Due == null ? "Nincs határideje" : (IsLate ? "Lejárt: " : "Határidő: ") + Words.Day(Bill.Due)
    } + (Bill.Number == "" ? "" : $" · {Bill.Number}");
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
    [NotifyPropertyChangedFor(nameof(IsOpen), nameof(IsEmpty), nameof(Title), nameof(Facts), nameof(CanPay), nameof(CanReopen), nameof(HasDocument))]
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
    public string Facts => Opened == null ? "" : $"#{Opened.Id} · {new BillCard(Opened).Line.Split(" · ")[0]}\n" + (Opened.RegistryNo == null ? "Nem tartozik hozzá iktatott dokumentum" : $"Ebből a dokumentumból: {Opened.RegistryNo}");

    public List<Choice<string>> Shelves { get; } = new List<Choice<string>>
    {
        new Choice<string>("Fizetendő", "pay"), new Choice<string>("Várt bevétel", "come"), new Choice<string>("Kifizetett", "paid"), new Choice<string>("Törölt", "gone")
    };
    public List<Choice<BillDirection>> Directions { get; } = new List<Choice<BillDirection>> { new Choice<BillDirection>("Nekem kell fizetni", BillDirection.Payable), new Choice<BillDirection>("Nekem fizetnek", BillDirection.Receivable) };
    public List<Choice<BillKind>> Kinds { get; } = new List<Choice<BillKind>> { new Choice<BillKind>("Számla", BillKind.Invoice), new Choice<BillKind>("Adó, járulék", BillKind.Tax) };

    public async Task Update()
    {
        List<Bill> _fresh = await _client.Bills();
        if (_isLoaded && _fresh.SequenceEqual(_all)) return;
        _isLoaded = true;
        _all = _fresh;
        _fill();
        //What's being typed stays, unless that one is different by now
        Bill? _now = _all.FirstOrDefault(b => b.Id == Opened?.Id);
        if (Opened != null && _now != Opened) _open(_now);
    }

    private void _fill()
    {
        long? _id = Opened?.Id;
        List<BillCard> _cards = _all.Where(b => Shelf.Value switch
        {
            "pay" => b.State == BillState.Open && b.Direction == BillDirection.Payable,
            "come" => b.State == BillState.Open && b.Direction == BillDirection.Receivable,
            "paid" => b.State == BillState.Paid,
            _ => b.State == BillState.Cancelled
        }).Where(b => CultureInfo.InvariantCulture.CompareInfo.IndexOf($"{b.Partner} {b.Number} {b.Note}", Search.Trim(), CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0).Select(b => new BillCard(b)).ToList();
        _isRefilling = true;
        Bills = _cards;
        Selected = Bills.FirstOrDefault(c => c.Bill.Id == _id);
        _isRefilling = false;
        int _late = _cards.Count(c => c.IsLate);
        Statement = _cards.Count == 0 ? "Itt nincs semmi." : $"{_cards.Count} tétel" + (_late == 0 ? "." : $", ebből {_late} lejárt.");
        Totals = string.Join("\n", _cards.GroupBy(c => (c.Bill.Direction, c.Bill.Currency)).OrderBy(g => g.Key).Select(g => (Shelf.Value == "paid" ? g.Key.Direction == BillDirection.Payable ? "Kiadás: " : "Bevétel: " : "Összesen: ") + Words.Money(g.Sum(c => c.Bill.Amount ?? 0), g.Key.Currency)));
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
            if (!decimal.TryParse(_typed, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal _value)) return "Az összeget számjegyekkel írd, például 18420 vagy 12,50.";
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
