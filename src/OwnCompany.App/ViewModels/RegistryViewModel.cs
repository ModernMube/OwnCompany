using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnCompany.Core;

namespace OwnCompany.App.ViewModels;

/// <summary>A document as it shows up in the book, or above the talk in the office.</summary>
public class DocumentCard
{
    public RegistryEntry Entry { get; }
    public string Text { get; }

    public DocumentCard(RegistryEntry entry, string text = "")
    {
        Entry = entry;
        Text = text != "" ? text : "Ennek a fájlnak a tartalmát a program nem tudja kiolvasni, a neve és a tárgya alapján kereshető.";
    }

    public bool IsMail => Entry.Type == DocumentType.Mail;
    public bool IsClosed => Entry.Status == DocumentStatus.Closed;
    public string No => Entry.Direction == DocumentDirection.In ? $"{Entry.No} · {Entry.Partner}" : Entry.No;
    public string Subject => Entry.Subject;
    public string Type => Words.Document(Entry.Type);
    public string Status => Words.Status(Entry.Status) + (Entry.Holder == null ? "" : " · " + (Entry.Holder == Staff.Owner ? "nálad van" : Words.Name(Entry.Holder)));
    public string Line => $"{Type} · {Words.When(Entry.At)}";
    public string Summary => Entry.Summary;
    public Uri? Link => Entry.Link == "" ? null : new Uri(Entry.Link);

    /// <summary>Only mails have an address, the rest was made here or handed in by somebody.</summary>
    public string From
    {
        get
        {
            bool _isOut = Entry.Direction == DocumentDirection.Out;
            if (Entry.Address == "") return _isOut ? "Készítette: " + Words.Name(Entry.Partner) : "Küldő: " + Entry.Partner;
            string _who = Entry.Partner == Entry.Address ? Entry.Address : $"{Entry.Partner} <{Entry.Address}>";
            return _isOut ? "Címzett: " + _who : _who;
        }
    }

    public string Facts
    {
        get
        {
            string _facts = $"{Entry.No}, {Type.ToLower()}, {Words.When(Entry.At)}\n{Status}";
            if (Entry.DueAt != null) _facts += "\nHatáridő: " + Words.When(Entry.DueAt.Value);
            if (Entry.Attachments != "") _facts += "\nMelléklet: " + Entry.Attachments;
            if (Entry.ArchivePath != null) _facts += "\nIrattárban: " + Entry.ArchivePath;
            else if (Entry.Path != null && !IsMail) _facts += "\nA napi mappában: " + Path.GetFileName(Entry.Path);
            return _facts;
        }
    }
}

/// <summary>Brigi's book: everything that came in or went out, with a search over all of it.</summary>
public partial class RegistryViewModel : ObservableObject
{
    private readonly CompanyClient _client;
    private List<RegistryEntry> _entries = new List<RegistryEntry>();
    private bool _isRefilling;
    private string _taskKey = Guid.NewGuid().ToString("N");

    [ObservableProperty] private List<DocumentCard> _documents = new List<DocumentCard>();
    [ObservableProperty] private string _statement = "";
    [ObservableProperty] private string _hint = "";
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private Choice<(DocumentDirection?, DocumentType?)> _type;
    [ObservableProperty] private Choice<DocumentStatus?> _status;
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private Choice<LetterKind>? _sortedAs;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GiveTaskCommand))]
    private string _task = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMailbox))]
    private MailStatus? _mail;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOpened), nameof(IsIncoming), nameof(CanClose), nameof(CanReopen), nameof(FileText))]
    private DocumentCard? _opened;

    [ObservableProperty] private DocumentCard? _selected;

    public RegistryViewModel(CompanyClient client)
    {
        _client = client;
        _type = Types[0];
        _status = Statuses[0];
        Picked.CollectionChanged += (s, e) =>
        {
            OnPropertyChanged(nameof(RemoveText));
            OnPropertyChanged(nameof(RemoveQuestion));
        };
    }

    /// <summary>Everything that's marked in the list, the opened one is among them.</summary>
    public ObservableCollection<DocumentCard> Picked { get; } = new ObservableCollection<DocumentCard>();

    public Person Keeper => Person.Of(Staff.Brigi);
    public bool HasOpened => Opened != null;
    public bool HasMailbox => Mail?.State == MailState.Connected;
    public bool IsIncoming => Opened?.Entry.Direction == DocumentDirection.In;
    public bool CanClose => Opened?.IsClosed == false;
    public bool CanReopen => IsIncoming && !CanClose;
    public string FileText => Opened?.Entry is { Path: null, ArchivePath: not null } ? "Előveszem az irattárból" : "Megmutatom a fájlt";

    public string RemoveText => Picked.Count > 1 ? $"{Picked.Count} irat törlése" : "Törlöm";
    public string RemoveQuestion => (Picked.Count > 1 ? $"A kijelölt {Picked.Count} irat végleg kikerül az iktatóból a fájljaival" : "Ez az irat végleg kikerül az iktatóból a fájljával")
        + " együtt, az irattárból is. Nem lehet visszahozni. Ami levélben jött, az a Gmailben megmarad.";

    public List<Choice<(DocumentDirection?, DocumentType?)>> Types { get; } = new List<Choice<(DocumentDirection?, DocumentType?)>>
    {
        new Choice<(DocumentDirection?, DocumentType?)>("Minden irat", (null, null)),
        new Choice<(DocumentDirection?, DocumentType?)>("Minden bejövő", (DocumentDirection.In, null)),
        new Choice<(DocumentDirection?, DocumentType?)>(Words.Document(DocumentType.Mail), (null, DocumentType.Mail)),
        new Choice<(DocumentDirection?, DocumentType?)>(Words.Document(DocumentType.File), (null, DocumentType.File)),
        new Choice<(DocumentDirection?, DocumentType?)>(Words.Document(DocumentType.Outgoing), (DocumentDirection.Out, null)),
    };

    public List<Choice<DocumentStatus?>> Statuses { get; } = new List<Choice<DocumentStatus?>> { new Choice<DocumentStatus?>("Minden státusz", null) }
        .Concat(Enum.GetValues<DocumentStatus>().Select(s => new Choice<DocumentStatus?>(Words.Status(s), s))).ToList();

    public List<Choice<LetterKind>> Sorts { get; } = Enum.GetValues<LetterKind>().Select(k => new Choice<LetterKind>(Words.Letter(k), k)).ToList();

    /// <summary>
    /// If the owner asked for something else in the meantime we drop the answer, that has its own update on the way. A late one may have
    /// left an older state on the right, so we look at that too.
    /// </summary>
    public async Task Update()
    {
        (DocumentDirection? _direction, DocumentType? _kind) = Type.Value;
        (string, object, object) _asked = (Search, Type, Status);
        List<RegistryEntry> _fresh = await _client.Registry(Search, null, _kind, Status.Value, _direction);
        if (_asked != (Search, Type, Status)) return;
        Statement = _fresh.Count == 0 ? "Nincs ilyen irat." : _fresh.Count == 200 ? "A legutóbbi 200 irat." : $"{_fresh.Count} irat.";
        Hint = _mailHint();
        if (!_fresh.SequenceEqual(_entries))
        {
            _entries = _fresh;
            long? _id = Selected?.Entry.Id;
            HashSet<long> _picked = Picked.Select(d => d.Entry.Id).ToHashSet();
            _isRefilling = true;
            Documents = _fresh.Select(e => new DocumentCard(e)).ToList();
            Selected = Documents.FirstOrDefault(l => l.Entry.Id == _id);
            if (Selected != null) foreach (DocumentCard _card in Documents.Where(d => _picked.Contains(d.Entry.Id) && !Picked.Contains(d))) Picked.Add(_card);
            _isRefilling = false;
            if (Selected == null) Opened = null;
        }
        if (Selected != null && Opened?.Entry != Selected.Entry) await _open(Selected.Entry.Id);
    }

    private string _mailHint()
    {
        if (Mail?.Error != null) return Mail.Error;
        if (!HasMailbox) return "Nincs bekötve postafiók. A Beállításokban tudod megadni.";
        return Mail!.Checked == null ? "Most nézem át a postafiókodat." : $"{Mail.Address}, utoljára megnézve: {Words.When(Mail.Checked.Value)}";
    }

    /// <summary>Goes out without an answer to wait for, the letters show up with one of the next refreshes.</summary>
    [RelayCommand]
    private Task CheckMail() => _try(_client.CheckMail);

    /// <summary>Files from the owner's disk. The original stays where it was, we work with a copy.</summary>
    public Task HandIn(IEnumerable<(string name, Func<Task<Stream>> open)> files) => _try(async () =>
    {
        List<string> _said = new List<string>();
        foreach ((string name, Func<Task<Stream>> open) in files)
        {
            using (Stream _stream = await open())
            {
                TakenFile _taken = await _client.HandIn(name, _stream);
                _said.Add(_taken.IsNew ? $"{name} iktatva, a száma {_taken.No}." : $"{name} már megvan, a száma {_taken.No}.");
            }
        }
        await Update();
        return string.Join("\n", _said);
    });

    /// <summary>The folder where the file is now, null if it can't be had.</summary>
    public async Task<string?> Fetch()
    {
        if (Opened == null) return null;
        FetchedCopy? _copy = null;
        await _try(async () =>
        {
            _copy = await _client.Fetch(Opened.Entry.Id);
            return _copy.Problem ?? "Itt van: " + _copy.Path;
        });
        return _copy?.Path;
    }

    [RelayCommand(CanExecute = nameof(CanGiveTask))]
    private Task GiveTask() => _change(async id =>
    {
        await _client.GiveTask(id, new DocumentTask(_taskKey, Task.Trim()));
        _taskKey = Guid.NewGuid().ToString("N");
        Task = "";
    });

    private bool CanGiveTask() => !string.IsNullOrWhiteSpace(Task);

    [RelayCommand]
    private Task Close() => _change(_client.CloseDocument);

    [RelayCommand]
    private Task Reopen() => _change(_client.ReopenDocument);

    /// <summary>One that can't go doesn't hold up the others.</summary>
    [RelayCommand]
    private Task Remove() => _try(async () =>
    {
        List<string> _said = new List<string>();
        int _gone = 0;
        foreach (DocumentCard _card in Picked.ToList())
        {
            string? _problem = await _client.RemoveDocument(_card.Entry.Id);
            if (_problem == null) _gone++;
            else _said.Add($"{_card.Entry.No}: {_problem}");
        }
        if (_gone > 0) _said.Insert(0, $"{_gone} irat törölve.");
        await Update();
        return string.Join("\n", _said);
    });

    async partial void OnSearchChanged(string value) => await _try(Update);
    async partial void OnTypeChanged(Choice<(DocumentDirection?, DocumentType?)> value) => await _try(Update);
    async partial void OnStatusChanged(Choice<DocumentStatus?> value) => await _try(Update);

    /// <summary>The list drops its selection for a moment when it's refilled, what's half typed on the right has to survive that.</summary>
    async partial void OnSelectedChanged(DocumentCard? oldValue, DocumentCard? newValue)
    {
        if (_isRefilling) return;
        if (newValue == null) Opened = null;
        else if (newValue.Entry.Id != Opened?.Entry.Id)
        {
            Task = "";
            await _try(() => _open(newValue.Entry.Id));
        }
    }

    async partial void OnSortedAsChanged(Choice<LetterKind>? value)
    {
        if (value == null || Opened == null || !Opened.IsMail || Opened.Entry.Kind == value.Value) return;
        await _change(id => _client.SetLetterKind(id, value.Value));
    }

    private Task _change(Func<long, Task> step) => _try(async () =>
    {
        if (Opened == null) return;
        await step(Opened.Entry.Id);
        await Update();
    });

    private async Task _open(long id)
    {
        Document? _document = await _client.Document(id);
        if (_document == null || Selected?.Entry.Id != id) return;
        Opened = new DocumentCard(_document.Entry, _document.Text);
        SortedAs = Sorts.FirstOrDefault(k => k.Value == _document.Entry.Kind);
    }

    private Task _try(Func<Task> step) => _try(async () =>
    {
        await step();
        return "";
    });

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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Message = "Nem tudtam megnyitni a fájlt: " + ex.Message;
        }
    }
}
