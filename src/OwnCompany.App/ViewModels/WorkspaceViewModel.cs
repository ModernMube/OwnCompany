using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnCompany.Core;

namespace OwnCompany.App.ViewModels;

/// <summary>A colleague's card on the top. Clicking it opens their file.</summary>
public class DeskView
{
    public StaffStatus Who { get; }
    public bool IsPicked { get; }

    public DeskView(StaffStatus who, bool isPicked)
    {
        Who = who;
        IsPicked = isPicked;
    }

    public string Name => Who.Name;
    public string Role => Who.Role;
    public Person Person => Person.Of(Who.Id);
    public bool IsBusy => Who.CurrentWorkId != null;
    public bool IsAway => !Who.IsActive;
    public string State => IsAway ? "Hamarosan" : IsBusy ? "Dolgozik" : "Szabad";
    public string Load => IsAway ? "Még nem kezdett el dolgozni"
        : (Who.CurrentTitle ?? "Most nincs dolga")
            + (Who.Queued > 0 ? $"\n{Who.Queued} feladat sorban" : "")
            + (Who.TokensToday > 0 ? $"\nMa {Who.TokensToday.ToString("N0", CultureInfo.GetCultureInfo("hu-HU"))} token" : "");
}

/// <summary>Tasks standing at the same point.</summary>
public record Lane(string Name, List<WorkCard> Cards);

/// <summary>A choice in a filter box, null means everything.</summary>
public record Choice<T>(string Name, T Value)
{
    public override string ToString() => Name;
}

/// <summary>Who is doing what, with filters, and the details of the picked task.</summary>
public partial class WorkspaceViewModel : ObservableObject
{
    private readonly CompanyClient _client;
    private readonly Func<Task> _refresh;
    private List<WorkItem> _all = new List<WorkItem>();
    private List<StaffStatus> _staff = new List<StaffStatus>();

    [ObservableProperty] private List<DeskView> _desks = new List<DeskView>();
    [ObservableProperty] private List<Lane> _lanes = new List<Lane>();
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private Choice<string?> _colleague;
    [ObservableProperty] private Choice<WorkStatus?> _status;
    [ObservableProperty] private Choice<string?> _source;
    [ObservableProperty] private DateTime? _from;
    [ObservableProperty] private DateTime? _to;
    [ObservableProperty] private bool _withFinished;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelected), nameof(CanEdit), nameof(CanChange), nameof(IsTimed), nameof(CanCancel), nameof(Facts))]
    private WorkCard? _selected;

    [ObservableProperty] private List<NoteLine> _notes = new List<NoteLine>();
    [ObservableProperty] private List<WorkCard> _subtasks = new List<WorkCard>();
    [ObservableProperty] private string _attached = "";
    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _details = "";
    [ObservableProperty] private string _due = "";
    [ObservableProperty] private string _change = "";
    [ObservableProperty] private string _start = "";
    [ObservableProperty] private bool _isUrgent;
    [ObservableProperty] private string _message = "";

    public WorkspaceViewModel(CompanyClient client, Func<Task> refresh)
    {
        _client = client;
        _refresh = refresh;
        _colleague = Colleagues[0];
        _status = Statuses[0];
        _source = Sources[0];
    }

    [ObservableProperty] private List<Choice<string?>> _colleagues = _everybody();

    private static List<Choice<string?>> _everybody()
    {
        List<Choice<string?>> _list = new List<Choice<string?>> { new Choice<string?>("Mindenki", null) };
        foreach (string _id in Staff.Everybody) _list.Add(new Choice<string?>(Words.Name(_id), _id));
        return _list;
    }

    public List<Choice<WorkStatus?>> Statuses { get; } = new List<Choice<WorkStatus?>> { new Choice<WorkStatus?>("Minden állapot", null) }
        .Concat(Enum.GetValues<WorkStatus>().Select(s => new Choice<WorkStatus?>(Words.Status(s), s))).ToList();

    public List<Choice<string?>> Sources { get; } = new List<Choice<string?>> { new Choice<string?>("Minden forrás", null) }
        .Concat(new[] { "telegram", "office", "gmail", "schedule", "reminder", "agent" }.Select(s => new Choice<string?>(Words.Source(s), s))).ToList();

    public bool HasSelected => Selected != null;
    public bool CanEdit => Selected?.Item.Status is WorkStatus.New or WorkStatus.Assigned or WorkStatus.Scheduled or WorkStatus.InOffice;

    /// <summary>While somebody is on it, what's different now goes to Ádám.</summary>
    public bool CanChange
    {
        get
        {
            if (Selected == null || Selected.Item.Status != WorkStatus.InProgress) return false;
            if (Selected.Item.Assignee == Staff.Adam) return true;
            return Selected.Item.ParentId != null && Selected.Item.Assignee != Staff.Szintia;
        }
    }

    public bool IsTimed => Selected?.Item.StartAt != null && Selected.Item.Status == WorkStatus.Scheduled;
    public bool CanCancel => Selected != null && !Selected.IsFinished;
    public string Facts => Selected == null ? ""
        : $"{Words.Name(Selected.Item.Assignee)}, {Selected.Status.ToLower()}\nForrás: {Words.Source(Selected.Item.SourceType)}, {Words.When(Selected.Item.Created)}";

    public async Task Update(List<WorkItem> all, List<StaffStatus> staff, bool isAnybodyNew)
    {
        if (!isAnybodyNew && all.SequenceEqual(_all) && staff.SequenceEqual(_staff)) return;
        _all = all;
        _staff = staff;
        if (isAnybodyNew) _renameFilter();
        _arrange();

        WorkItem? _fresh = _all.FirstOrDefault(w => w.Id == Selected?.Item.Id);
        if (_fresh != null && (isAnybodyNew || _fresh != Selected!.Item)) await _show(new WorkCard(_fresh), false);
    }

    [RelayCommand]
    private Task Select(WorkCard card) => _show(card, true);

    public AgentViewModel FileOf(StaffStatus who) => new AgentViewModel(_client, who, _refresh);

    private void _renameFilter()
    {
        string? _picked = Colleague?.Value;
        Colleagues = _everybody();
        Colleague = Colleagues.First(c => c.Value == _picked);
    }

    [RelayCommand]
    private void CloseDetails() => Selected = null;

    [RelayCommand]
    private void ClearFilters()
    {
        Search = "";
        Colleague = Colleagues[0];
        Status = Statuses[0];
        Source = Sources[0];
        From = null;
        To = null;
    }

    [RelayCommand]
    private async Task Save()
    {
        if (!_parse(Due, out DateTime? _dueAt) || !_parse(Start, out DateTime? _startAt))
        {
            Message = $"A dátumot így írd: {DateTime.Now.ToString(Words.DateFormat)}";
            return;
        }
        if (Title.Trim() == "") { Message = "A feladatnak kell egy cím."; return; }
        await _act(id => _client.Edit(id, new WorkEdit(Title.Trim(), Details, _dueAt, _startAt, IsUrgent)), "Elmentve.");
    }

    [RelayCommand]
    private async Task SendChange()
    {
        if (Change.Trim() == "") { Message = "Írd le, mi változott."; return; }
        await _act(async id =>
        {
            bool _isDone = await _client.Change(id, Change.Trim());
            if (_isDone) Change = "";
            return _isDone;
        }, "Ádám megkapta, és leállítja, akinek a munkája feleslegessé vált.");
    }

    [RelayCommand]
    private Task Cancel() => _act(id => _client.Cancel(id), "Elvetve.");

    partial void OnSearchChanged(string value) => _arrange();
    partial void OnColleagueChanged(Choice<string?> value) => _arrange();
    partial void OnStatusChanged(Choice<WorkStatus?> value) => _arrange();
    partial void OnSourceChanged(Choice<string?> value) => _arrange();
    partial void OnFromChanged(DateTime? value) => _arrange();
    partial void OnToChanged(DateTime? value) => _arrange();
    async partial void OnWithFinishedChanged(bool value) => await _refresh();

    private void _arrange()
    {
        List<WorkCard> _cards = _all.Select(w => new WorkCard(w) { IsOnBoard = true }).Where(_matches).ToList();
        List<Lane> _fresh = new List<Lane>
        {
            _lane("Sorban", _cards, WorkStatus.New, WorkStatus.Assigned),
            _lane("Folyamatban", _cards, WorkStatus.InProgress),
            _lane("Az Irodában", _cards, WorkStatus.InOffice),
            _lane("Időzítve", _cards, WorkStatus.Scheduled)
        };
        if (WithFinished) _fresh.Add(_lane("Lezárva", _cards, WorkStatus.Closed, WorkStatus.Rejected));
        Lanes = _fresh;
        Desks = _staff.Select(s => new DeskView(s, s.Id == Colleague?.Value)).ToList();
    }

    private static Lane _lane(string name, List<WorkCard> cards, params WorkStatus[] statuses)
    {
        IEnumerable<WorkCard> _here = cards.Where(c => statuses.Contains(c.Item.Status));
        return new Lane(name, (statuses[0] == WorkStatus.Scheduled ? _here.OrderBy(c => c.Date) : _here.OrderBy(c => c.Item.Id)).ToList());
    }

    private bool _matches(WorkCard card)
    {
        if (Search != "" && !(card.Title + " " + card.Item.Details + " " + card.Number).Contains(Search, StringComparison.CurrentCultureIgnoreCase)) return false;
        if (Colleague?.Value != null && card.Item.Assignee != Colleague.Value) return false;
        if (Status?.Value != null && card.Item.Status != Status.Value) return false;
        if (Source?.Value != null && card.Item.SourceType != Source.Value) return false;
        DateTime _day = card.Date.ToLocalTime().Date;
        return (From == null || _day >= From.Value.Date) && (To == null || _day <= To.Value.Date);
    }

    /// <summary>With fill=false the fields keep what the owner is typing.</summary>
    private async Task _show(WorkCard card, bool fill)
    {
        Selected = card;
        if (fill)
        {
            Title = card.Title;
            Details = card.Item.Details;
            Due = card.Item.DueAt?.ToLocalTime().ToString(Words.DateFormat) ?? "";
            Start = card.Item.StartAt?.ToLocalTime().ToString(Words.DateFormat) ?? "";
            IsUrgent = card.Item.IsUrgent;
            Change = "";
            Attached = "";
            Message = "";
        }
        try
        {
            WorkDetails? _found = await _client.Details(card.Item.Id);
            if (_found == null || Selected != card) return;
            Notes = _found.Notes.Select(n => new NoteLine(n)).ToList();
            Attached = _found.Attached is { Count: > 0 } _files ? "Csatolva: " + string.Join(", ", _files) : "";
            Subtasks = _found.Subtasks.Select(w => new WorkCard(w)).ToList();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Message = "Nem tudtam betölteni a részleteket.";
        }
    }

    private async Task _act(Func<long, Task<bool>> action, string done)
    {
        if (Selected == null) return;
        try
        {
            Message = await action(Selected.Item.Id) ? done : "Közben megváltozott a feladat, ezt most nem lehet.";
            await _refresh();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Message = "Nem sikerült, a háttérprogram nem válaszol.";
        }
    }

    private static bool _parse(string text, out DateTime? utc)
    {
        utc = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!DateTime.TryParseExact(text.Trim(), Words.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out DateTime _time)) return false;
        utc = _time.ToUniversalTime();
        return true;
    }
}
