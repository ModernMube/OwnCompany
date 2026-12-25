using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnCompany.Core;

namespace OwnCompany.App.ViewModels;

/// <summary>The owner's office: what's waiting, and what to do about it.</summary>
public partial class OfficeViewModel : ObservableObject
{
    private readonly CompanyClient _client;
    private readonly Func<Task> _refresh;

    [ObservableProperty] private List<WorkCard> _waiting = new List<WorkCard>();
    [ObservableProperty] private string _statement = "";
    [ObservableProperty] private List<NoteLine> _notes = new List<NoteLine>();
    [ObservableProperty] private string _task = "";
    [ObservableProperty] private string _message = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelected), nameof(IsEmpty), nameof(IsResult), nameof(IsPlain), nameof(AcceptText), nameof(AnswerText), nameof(AnswerHint))]
    private WorkCard? _selected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLetter), nameof(IsFreshLetter), nameof(IsPlain), nameof(AcceptText), nameof(AnswerHint))]
    private LetterCard? _letter;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendAnswerCommand))]
    private string _answer = "";

    public OfficeViewModel(CompanyClient client, Func<Task> refresh)
    {
        _client = client;
        _refresh = refresh;
    }

    public bool HasSelected => Selected != null;
    public bool IsEmpty => Selected == null;
    public Person Hostess => Person.Of(Staff.Szintia);
    public bool IsResult => Selected?.Item.OfficeKind == OfficeItemKind.Result;
    public bool HasLetter => Letter != null;

    /// <summary>A letter nobody has drafted an answer to yet.</summary>
    public bool IsFreshLetter => HasLetter && !IsResult;
    public bool IsPlain => !IsResult && !HasLetter;
    public string AcceptText => IsResult ? "Rendben, lezárom" : HasLetter ? "Elintéztem, lezárom" : "Lezárom válasz nélkül";
    public string AnswerText => IsResult ? "Visszaadom javításra" : "Válaszolok";
    public string AnswerHint => IsResult ? "Mit javítsanak rajta?" : HasLetter ? "Mi legyen a válaszban? Üresen is hagyhatod" : "A válaszod";

    /// <summary>Takes over the fresh list. Selection and half-typed answers survive.</summary>
    public async Task Update(List<WorkItem> all, bool isAnybodyNew)
    {
        List<WorkItem> _items = all.Where(w => w.Status == WorkStatus.InOffice).ToList();
        if (isAnybodyNew) OnPropertyChanged(nameof(Hostess));
        else if (Statement != "" && _items.SequenceEqual(Waiting.Select(c => c.Item))) return;

        long? _id = Selected?.Item.Id;
        Waiting = _items.Select(w => new WorkCard(w)).ToList();
        Statement = _items.Count == 0 ? "Semmi nem vár rád." : $"{_items.Count} dolog vár rád.";
        Selected = Waiting.FirstOrDefault(c => c.Item.Id == _id) ?? Waiting.FirstOrDefault();
        if (Selected?.Item.Id != _id) Answer = "";
        await _load();
    }

    public string FileText => string.Join("\n\n", Notes.Where(n => n.Note.Author != Staff.Owner).Select(n => n.Text).TakeLast(1));

    async partial void OnSelectedChanged(WorkCard? oldValue, WorkCard? newValue)
    {
        if (newValue == null || oldValue?.Item.Id == newValue.Item.Id) return;
        Answer = "";
        Message = "";
        Letter = null;
        await _load();
    }

    [RelayCommand]
    private Task Accept() => _act(id => _client.Accept(id));

    [RelayCommand(CanExecute = nameof(CanAnswer))]
    private Task SendAnswer() => _act(id => _client.Answer(id, Answer.Trim()));

    /// <summary>The letter goes to the colleagues, the draft comes back to this same task.</summary>
    [RelayCommand]
    private Task AskDraft() => _act(id => _client.Answer(id, ("Írjátok meg a válasz vázlatát erre a levélre. " + Answer.Trim()).Trim()));

    private bool CanAnswer() => !string.IsNullOrWhiteSpace(Answer);

    [RelayCommand]
    private Task Reject() => _act(id => _client.Cancel(id));

    private async Task _act(Func<long, Task<bool>> action)
    {
        if (Selected == null) return;
        try
        {
            if (await action(Selected.Item.Id)) Answer = "";
            Message = "";
            await _refresh();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Message = "Nem sikerült, a háttérprogram nem válaszol. A szöveged megmaradt.";
        }
    }

    private async Task _load()
    {
        long? _id = Selected?.Item.Id;
        try
        {
            WorkDetails? _details = _id == null ? null : await _client.Details(_id.Value);
            if (_id != Selected?.Item.Id) return;
            Notes = _details?.Notes.Select(n => new NoteLine(n)).ToList() ?? new List<NoteLine>();
            Letter = _details?.Letter is { } _found ? new LetterCard(_found.Entry, _found.Text) : null;
            Task = Letter == null ? _details?.Item.Details ?? "" : "";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Message = "Nem tudtam betölteni a részleteket.";
        }
    }
}
