using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnCompany.Core;

namespace OwnCompany.App.ViewModels;

/// <summary>The owner's office: what's waiting, and what to do about it.</summary>
public partial class OfficeViewModel : ObservableObject
{
    private readonly CompanyClient _client;
    private readonly Func<Task> _refresh;
    private bool _isRefilling;
    private long _shown;

    [ObservableProperty] private List<WorkCard> _waiting = new List<WorkCard>();
    [ObservableProperty] private string _statement = "";
    [ObservableProperty] private List<NoteLine> _notes = new List<NoteLine>();
    [ObservableProperty] private string _task = "";
    [ObservableProperty] private string _message = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelected), nameof(IsEmpty), nameof(IsResult), nameof(IsMailable), nameof(IsPlainResult), nameof(IsPlain), nameof(AcceptText), nameof(AnswerText), nameof(AnswerHint), nameof(IsCopy), nameof(IsFreshMail), nameof(HasButtons))]
    private WorkCard? _selected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDocument), nameof(IsMail), nameof(IsFreshMail), nameof(IsPlain), nameof(AcceptText), nameof(AnswerText), nameof(AnswerHint), nameof(LetterNote))]
    private DocumentCard? _document;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLetter), nameof(IsWriting), nameof(IsOnTheWay), nameof(LetterNote), nameof(LetterError), nameof(IsPlain), nameof(IsFreshMail), nameof(HasButtons), nameof(AcceptText), nameof(AnswerText), nameof(AnswerHint))]
    private OutgoingLetter? _letter;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCode), nameof(IsMailable), nameof(IsPlainResult), nameof(CodeTitle), nameof(CodeFacts), nameof(TakeQuestion), nameof(AcceptText))]
    private CodeWork? _code;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LetterNote), nameof(SendQuestion))]
    private string _to = "";

    [ObservableProperty] private string _subject = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SendQuestion))]
    private string _body = "";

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
    public bool IsGuide => Selected?.Item.SourceType == "guide";
    public bool IsMailable => IsResult && !IsGuide && !HasCode;
    public bool IsPlainResult => IsResult && !HasCode;

    public bool HasCode => Code != null;
    public string CodeTitle => $"Kód: {Code?.Project}, {Code?.Files.Count} fájl változott";
    public string CodeFacts => Code == null ? "" : Code.IsCheckOk switch
    {
        true => $"Az ellenőrzés sikeres volt ezen a változaton: {Code.Check}",
        false => $"Az ellenőrzés hibával zárult ezen a változaton: {Code.Check}",
        _ => "Ezen a változaton nem futott ellenőrzés."
    };
    public string TakeQuestion => $"A kód új ágként kerül a projektedbe, {Code?.Branch} néven. A fájljaid és az ág, amin most vagy, nem változnak."
        + (Code?.IsCheckOk == true ? "" : "\n\n" + CodeFacts);
    public bool HasDocument => Document != null;
    public bool IsMail => Document?.IsMail == true;

    /// <summary>A letter nobody has drafted an answer to yet.</summary>
    public bool IsFreshMail => IsMail && !IsResult && !IsLetter;
    public bool IsPlain => !IsResult && !IsFreshMail && !IsLetter;

    public bool IsLetter => Letter != null;
    public bool IsOnTheWay => Letter?.State is LetterState.Approved or LetterState.Sending;
    public bool IsWriting => IsLetter && !IsOnTheWay;
    public bool HasButtons => HasSelected && !IsOnTheWay;
    public string LetterError => Letter?.State == LetterState.Failed ? Letter.Error ?? "" : "";

    /// <summary>What the owner should notice before sending it.</summary>
    public string LetterNote => string.Join("\n", new[]
    {
        string.IsNullOrEmpty(Letter?.Missing) ? "" : "Hiányzik: " + Letter.Missing,
        IsWriting && Letter!.Held != null ? $"{Words.Name(Staff.Szintia)} nem küldte el a megbízásodból, mert {Letter.Held}." : "",
        IsWriting && Letter!.AnswerTo != null && Document?.IsMail == true && Document.Entry.No == Letter.AnswerTo && To != "" && !To.Contains(Document.Entry.Address, StringComparison.OrdinalIgnoreCase)
            ? $"A címzett nem az, aki a levelet írta: {Document.Entry.Address}" : "",
    }.Where(l => l != ""));

    public string SendQuestion
    {
        get
        {
            List<string> _gaps = Regex.Matches(Body, @"\[\p{L}[^\]\n]{0,80}\]").Select(m => m.Value).Distinct().ToList();
            return $"Elküldöm neki: {(To.Trim() == "" ? "nincs címzett" : To.Trim())}. Ezt nem lehet visszavonni." + (_gaps.Count == 0 ? "" : $"\n\nMaradt benne kitöltetlen rész: {string.Join(", ", _gaps)}");
        }
    }

    /// <summary>A copy from the archive the owner changed. There are only three things to do with that.</summary>
    public bool IsCopy => Selected?.Item.SourceType == "copy";
    public string AcceptText => IsCopy ? "Maradjon ott" : IsLetter ? "Lezárom küldés nélkül" : HasCode ? "Lezárom átvétel nélkül" : IsResult && IsGuide ? "Jó lesz, használják" : IsResult ? "Rendben, lezárom" : HasDocument ? "Elintéztem, lezárom" : Selected?.Item.SourceType == "mandate" ? "Láttam, lezárom" : "Lezárom válasz nélkül";
    public string AnswerText => IsResult || IsLetter ? "Visszaadom javításra" : HasDocument ? "Átadom a csapatnak" : "Válaszolok";
    public string AnswerHint => IsResult || IsLetter ? "Mit javítsanak rajta?" : IsMail ? "Mit csináljanak vele, vagy mi legyen a válaszban?" : HasDocument ? "Mit csináljanak vele?" : "A válaszod";

    /// <summary>Takes over the fresh list. Selection and half-typed answers survive.</summary>
    public async Task Update(List<WorkItem> all, bool isAnybodyNew)
    {
        List<WorkItem> _items = all.Where(w => w.Status == WorkStatus.InOffice).ToList();
        if (isAnybodyNew) OnPropertyChanged(nameof(Hostess));
        else if (Statement != "" && !IsOnTheWay && _items.SequenceEqual(Waiting.Select(c => c.Item))) return;

        long? _id = Selected?.Item.Id;
        _isRefilling = true;
        Waiting = _items.Select(w => new WorkCard(w)).ToList();
        _isRefilling = false;
        Statement = _items.Count == 0 ? "Semmi nem vár rád." : $"{_items.Count} dolog vár rád.";
        Selected = Waiting.FirstOrDefault(c => c.Item.Id == _id) ?? Waiting.FirstOrDefault();
        if (Selected?.Item.Id != _id) Answer = "";
        await _load();
    }

    public string FileText => IsLetter ? $"Címzett: {To}\nTárgy: {Subject}\n\n{Body}" : string.Join("\n\n", Notes.Where(n => n.Note.Author != Staff.Owner).Select(n => n.Text).TakeLast(1));

    /// <summary>The list drops its selection for a moment when it's refilled, what's half typed has to survive that.</summary>
    async partial void OnSelectedChanged(WorkCard? value)
    {
        if (_isRefilling || value == null || value.Item.Id == _shown) return;
        _shown = value.Item.Id;
        Task _keeping = _keepLetter();
        Answer = "";
        Message = "";
        Document = null;
        Letter = null;
        Code = null;
        await _keeping;
        await _load();
    }

    [RelayCommand]
    private Task Accept() => _act(id => _client.Accept(id));

    [RelayCommand(CanExecute = nameof(CanAnswer))]
    private Task SendAnswer() => _act(async id =>
    {
        await _keepLetter();
        return await _client.Answer(id, Answer.Trim());
    });

    /// <summary>The owner's own letter: an empty sheet for a reply, or the finished text to be mailed.</summary>
    [RelayCommand]
    private Task StartLetter() => _act(_client.StartLetter);

    /// <summary>The approval. What's on the screen goes along, so nothing else can be sent than what the owner sees.</summary>
    [RelayCommand]
    private async Task SendLetter()
    {
        string? _problem = null;
        await _act(async id =>
        {
            _problem = await _client.SendLetter(id, _edited);
            return _problem == null;
        });
        if (_problem != null) Message = _problem;
        else await _load();
    }

    /// <summary>Bálint's branch goes into the owner's repository, and that's the end of the task.</summary>
    [RelayCommand]
    private async Task TakeCode()
    {
        string? _problem = null;
        await _act(async id =>
        {
            _problem = await _client.TakeCode(id);
            return _problem == null;
        });
        if (_problem != null) Message = _problem;
    }

    private LetterEdit _edited => new LetterEdit(To, Subject, Body);

    /// <summary>Half-written letters are kept by the worker, the owner can go and look at something else.</summary>
    private async Task _keepLetter()
    {
        if (!IsWriting || _edited == new LetterEdit(Letter!.To, Letter.Subject, Letter.Body)) return;
        try
        {
            await _client.SaveLetter(Letter.WorkItemId, _edited);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Message = "Nem tudtam elmenteni a levelet, a háttérprogram nem válaszol.";
        }
    }

    /// <summary>What's being typed stays, unless the worker has another version than the one it was typed into.</summary>
    private void _takeLetter(OutgoingLetter? letter)
    {
        bool _isNew = letter != null && (Letter == null || (letter.To, letter.Subject, letter.Body) != (Letter.To, Letter.Subject, Letter.Body));
        if (_isNew)
        {
            To = letter!.To;
            Subject = letter.Subject;
            Body = letter.Body;
        }
        Letter = letter;
    }

    /// <summary>The letter goes to the colleagues, the draft comes back to this same task.</summary>
    [RelayCommand]
    private Task AskDraft() => _act(id => _client.Answer(id, ("Írjátok meg a válasz vázlatát erre a levélre. " + Answer.Trim()).Trim()));

    [RelayCommand]
    private Task KeepCopy() => _act(id => _client.SettleCopy(id, true));

    [RelayCommand]
    private Task DeleteCopy() => _act(id => _client.SettleCopy(id, false));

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
            _takeLetter(_details?.Letter);
            Code = _details?.Code;
            List<WorkNote> _said = _details?.Notes ?? new List<WorkNote>();
            //The draft is in the letter below, no need to read it twice
            if (IsLetter && _said.LastOrDefault() is { } _draft && _draft.Author != Staff.Owner && _draft.Text.StartsWith(Letter!.Body)) _said = _said.SkipLast(1).ToList();
            Notes = _said.Select(n => new NoteLine(n)).ToList();
            Document = _details?.Document is { } _found ? new DocumentCard(_found.Entry, _found.Text) : null;
            Task = Document == null && !IsGuide ? _details?.Item.Details ?? "" : "";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Message = "Nem tudtam betölteni a részleteket.";
        }
    }
}
