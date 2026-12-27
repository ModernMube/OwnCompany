using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnCompany.Core;

namespace OwnCompany.App.ViewModels;

/// <summary>One memory in the list.</summary>
public class MemoryCard
{
    public MemoryEntry Entry { get; }

    public MemoryCard(MemoryEntry entry) { Entry = entry; }

    public string Head => $"#{Entry.Id} · {Words.Level(Entry.Level)} · {Words.Scope(Entry.Scope)}";
    public string Text => Entry.Kind == MemoryKind.Guide ? $"{Words.Name(Entry.Scope)} stílus-útmutatója" : Entry.Text;
    public string Line => Ends == "" ? Words.Memory(Entry.Kind) : Ends;

    /// <summary>When it went, or when it will. Empty if it's here for good.</summary>
    public string Ends
    {
        get
        {
            if (Entry.ArchivedAt != null) return "Archiválva: " + Words.When(Entry.ArchivedAt.Value);
            if (Entry.ExpiresAt != null) return "Elfelejtjük, ha nem kell: " + Words.When(Entry.ExpiresAt.Value);
            return "";
        }
    }
}

/// <summary>What the company remembers. The owner can see all of it here, and this is the only place where rules and guides can be edited.</summary>
public partial class MemoryViewModel : ObservableObject
{
    /// <summary>In the Hungarian one ü and u are different letters, but not everybody types the accents.</summary>
    private static readonly CompareInfo _letters = CultureInfo.InvariantCulture.CompareInfo;
    private readonly CompanyClient _client;
    private List<MemoryEntry> _all = new List<MemoryEntry>();
    private bool _isRefilling;
    private bool _isLoaded;

    [ObservableProperty] private List<MemoryCard> _entries = new List<MemoryCard>();
    [ObservableProperty] private string _statement = "";
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private Choice<string> _shelf;
    [ObservableProperty] private Choice<string> _whose;
    [ObservableProperty] private MemoryCard? _selected;

    /// <summary>The one on the right. Null while a new one is being written, or when nothing is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen), nameof(IsEmpty), nameof(IsEditable), nameof(IsArchived), nameof(CanKeep), nameof(IsGuide), nameof(HasKind))]
    [NotifyPropertyChangedFor(nameof(Title), nameof(Facts), nameof(Older), nameof(ForgetText), nameof(ForgetQuestion), nameof(LevelHint))]
    private MemoryEntry? _opened;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen), nameof(IsEmpty), nameof(IsEditable), nameof(HasKind), nameof(Title), nameof(Facts), nameof(LevelHint))]
    private bool _isNew;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasKind), nameof(LevelHint))]
    private Choice<MemoryLevel> _level;

    [ObservableProperty] private Choice<string> _scope;
    [ObservableProperty] private Choice<MemoryKind> _kind;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _text = "";

    public MemoryViewModel(CompanyClient client)
    {
        _client = client;
        _shelf = Shelves[0];
        _whose = Everybody[0];
        _level = Levels[1];
        _scope = Scopes[0];
        _kind = Kinds[0];
    }

    public Person Keeper => Person.Of(Staff.Szintia);
    public bool IsOpen => Opened != null || IsNew;
    public bool IsEmpty => !IsOpen;
    public bool IsArchived => Opened?.ArchivedAt != null;
    public bool IsEditable => IsNew || Opened is { ArchivedAt: null };
    public bool IsGuide => Opened?.Kind == MemoryKind.Guide;
    public bool HasKind => !IsGuide && _levelNow != MemoryLevel.Core;
    public bool CanKeep => Opened is { Level: MemoryLevel.ShortTerm, ArchivedAt: null };

    public string Title
    {
        get
        {
            if (IsNew) return "Új bejegyzés";
            if (Opened == null) return "";
            return IsGuide ? new MemoryCard(Opened).Text : $"{Words.Level(Opened.Level)} bejegyzés";
        }
    }

    public string Facts
    {
        get
        {
            if (Opened == null) return "";
            string _author = Opened.Author == Staff.Owner ? "te írtad" : "írta: " + Words.Name(Opened.Author);
            string _facts = $"#{Opened.Id}, {Words.When(Opened.Created)}, {_author}";
            if (Opened.Level == MemoryLevel.ShortTerm) _facts += $"\n30 nap alatt {Opened.Uses} feladatnál kellett";
            return (_facts + "\n" + new MemoryCard(Opened).Ends).TrimEnd();
        }
    }

    public string LevelHint => IsGuide ? "Minden levélnél és kódnál megkapja, ezért maradjon rövid." : _levelNow switch
    {
        MemoryLevel.Core => "Minden feladatnál elolvassák, ezért maradjon rövid. Csak te módosíthatod, és a régi változatok megmaradnak.",
        MemoryLevel.LongTerm => "Addig marad, amíg te nem törlöd. A munkatársaid akkor kapják meg, ha a feladatukhoz tartozik.",
        _ => "Két hét után elfelejtjük, ha közben nem kellett semmihez."
    };
    public string ForgetText => Opened?.Level == MemoryLevel.Core ? "Visszavonom" : "Elfelejtjük";
    public string ForgetQuestion => Opened?.Level == MemoryLevel.Core
        ? "A szabály nem érvényes többé. Az archívumban megmarad."
        : "30 napig még visszahozhatod az archívumból, utána végleg törlődik.";

    /// <summary>What this rule said before, the latest first.</summary>
    public List<MemoryCard> Older
    {
        get
        {
            List<MemoryCard> _older = new List<MemoryCard>();
            long? _next = Opened?.Replaces;
            while (_all.FirstOrDefault(m => m.Id == _next) is { } _one)
            {
                _older.Add(new MemoryCard(_one));
                _next = _one.Replaces;
            }
            return _older;
        }
    }

    private MemoryLevel _levelNow => Opened?.Level ?? Level.Value;

    public List<Choice<string>> Shelves { get; } = new List<Choice<string>>
    {
        new Choice<string>("Minden szint", ""),
        new Choice<string>(Words.Level(MemoryLevel.Core), nameof(MemoryLevel.Core)),
        new Choice<string>(Words.Level(MemoryLevel.LongTerm), nameof(MemoryLevel.LongTerm)),
        new Choice<string>(Words.Level(MemoryLevel.ShortTerm), nameof(MemoryLevel.ShortTerm)),
        new Choice<string>("Archívum", "archive")
    };
    public List<Choice<MemoryLevel>> Levels { get; } = Enum.GetValues<MemoryLevel>().Select(l => new Choice<MemoryLevel>(Words.Level(l), l)).ToList();
    public List<Choice<MemoryKind>> Kinds { get; } = new List<Choice<MemoryKind>>
    {
        new Choice<MemoryKind>(Words.Memory(MemoryKind.Fact), MemoryKind.Fact),
        new Choice<MemoryKind>(Words.Memory(MemoryKind.Preference), MemoryKind.Preference),
        new Choice<MemoryKind>(Words.Memory(MemoryKind.Correction), MemoryKind.Correction)
    };
    public List<Choice<string>> Scopes { get; } = _people("Mindenki", MemoryEntry.Global);
    public List<Choice<string>> Everybody { get; } = _people("Bárkié", "");

    private static List<Choice<string>> _people(string first, string value)
    {
        List<Choice<string>> _list = new List<Choice<string>> { new Choice<string>(first, value) };
        foreach (string _id in Staff.Everybody) _list.Add(new Choice<string>(Words.Name(_id), _id));
        return _list;
    }

    /// <summary>What's being typed stays, unless that entry is another one by now.</summary>
    public async Task Update()
    {
        List<MemoryEntry> _fresh = await _client.Memory();
        if (_isLoaded && _fresh.SequenceEqual(_all)) return;
        _isLoaded = true;
        _all = _fresh;
        _fill();
        MemoryEntry? _now = _all.FirstOrDefault(m => m.Id == Opened?.Id);
        if (Opened == null || Equals(_now, Opened)) return;
        if (_now != null && _now.Text == Opened.Text && _now.ArchivedAt == Opened.ArchivedAt) Opened = _now;
        else _open(_now);
    }

    private void _fill()
    {
        long? _id = Opened?.Id;
        List<MemoryCard> _cards = _all.Where(_isOnShelf).Select(m => new MemoryCard(m)).Where(_isFound).ToList();
        _isRefilling = true;
        Entries = _cards;
        Selected = Entries.FirstOrDefault(c => c.Entry.Id == _id);
        _isRefilling = false;
        Statement = _cards.Count == 0 ? "Itt nincs semmi." : $"{_cards.Count} bejegyzés.";
    }

    private bool _isOnShelf(MemoryEntry entry)
    {
        if (Whose.Value != "" && entry.Scope != Whose.Value) return false;
        if (Shelf.Value == "archive") return entry.ArchivedAt != null;
        return entry.ArchivedAt == null && (Shelf.Value == "" || entry.Level.ToString() == Shelf.Value);
    }

    private bool _isFound(MemoryCard card)
        => _letters.IndexOf(card.Text + card.Entry.Text, Search.Trim(), CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    private void _open(MemoryEntry? entry)
    {
        IsNew = false;
        Opened = entry;
        if (entry == null) return;
        Text = entry.Text;
        Scope = Scopes.First(s => s.Value == entry.Scope);
        Kind = Kinds.FirstOrDefault(k => k.Value == entry.Kind) ?? Kinds[0];
    }

    [RelayCommand]
    private void StartNew()
    {
        Selected = null;
        Opened = null;
        IsNew = true;
        Text = "";
        Message = "";
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private Task Save() => _try(async () =>
    {
        MemoryKind _what = Kind.Value;
        if (_levelNow == MemoryLevel.Core) _what = MemoryKind.Rule;
        if (IsGuide) _what = MemoryKind.Guide;
        string _saved = Text.Trim();
        if (await _client.Remember(Opened?.Id, new MemoryEdit(_levelNow, Scope.Value, _what, _saved)) is { } _problem) return _problem;
        await Update();
        _open(_all.LastOrDefault(m => m.ArchivedAt == null && m.Text == _saved && m.Scope == Scope.Value));
        _fill();
        return "Elmentve.";
    });

    private bool CanSave() => !string.IsNullOrWhiteSpace(Text);

    [RelayCommand]
    private Task Keep() => _change(_client.KeepMemory);

    [RelayCommand]
    private Task Forget() => _change(_client.Forget);

    [RelayCommand]
    private Task Restore() => _change(_client.RestoreMemory);

    [RelayCommand]
    private Task LearnLetters() => _learn(_client.LearnFromMail);

    public Task LearnCode(string folder) => _learn(() => _client.LearnFromCode(folder));

    private Task _learn(Func<Task<string?>> start)
        => _try(async () => await start() ?? "Készül az útmutató. Ha megvan, az Irodában átnézheted, és csak akkor használják, ha elfogadod.");

    private Task _change(Func<long, Task<string?>> step) => _try(async () =>
    {
        if (Opened == null) return "";
        string? _problem = await step(Opened.Id);
        await Update();
        return _problem ?? "";
    });

    partial void OnSearchChanged(string value) => _fill();
    partial void OnShelfChanged(Choice<string> value) => _fill();
    partial void OnWhoseChanged(Choice<string> value) => _fill();

    partial void OnSelectedChanged(MemoryCard? value)
    {
        if (_isRefilling || value == null || value.Entry.Id == Opened?.Id) return;
        Message = "";
        _open(value.Entry);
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
