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
    [NotifyPropertyChangedFor(nameof(HasSelected), nameof(IsEmpty), nameof(IsResult), nameof(IsMailable), nameof(IsPlainResult), nameof(IsPlain))]
    [NotifyPropertyChangedFor(nameof(AcceptText), nameof(AnswerText), nameof(AnswerHint), nameof(IsCopy), nameof(IsFreshMail), nameof(HasButtons))]
    private WorkCard? _selected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDocument), nameof(IsMail), nameof(IsFreshMail), nameof(IsPlain))]
    [NotifyPropertyChangedFor(nameof(AcceptText), nameof(AnswerText), nameof(AnswerHint), nameof(LetterNote))]
    private DocumentCard? _document;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLetter), nameof(IsWriting), nameof(IsOnTheWay), nameof(LetterNote), nameof(LetterError), nameof(IsPlain))]
    [NotifyPropertyChangedFor(nameof(IsFreshMail), nameof(HasButtons), nameof(AcceptText), nameof(AnswerText), nameof(AnswerHint))]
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
    public string CodeFacts
    {
        get
        {
            if (Code == null) return "";
            if (Code.IsCheckOk == null) return "Ezen a változaton nem futott ellenőrzés.";
            return (Code.IsCheckOk.Value ? "Az ellenőrzés sikeres volt ezen a változaton: " : "Az ellenőrzés hibával zárult ezen a változaton: ") + Code.Check;
        }
    }

    public string TakeQuestion
    {
        get
        {
            string _text = $"A kód új ágként kerül a projektedbe, {Code?.Branch} néven. A fájljaid és az ág, amin most vagy, nem változnak.";
            return Code?.IsCheckOk == true ? _text : _text + "\n\n" + CodeFacts;
        }
    }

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
    public string LetterNote
    {
        get
        {
            List<string> _lines = new List<string>();
            if (!string.IsNullOrEmpty(Letter?.Missing)) _lines.Add("Hiányzik: " + Letter.Missing);
            if (IsWriting && Letter!.Held != null) _lines.Add($"{Words.Name(Staff.Szintia)} nem küldte el a megbízásodból, mert {Letter.Held}.");
            if (IsWriting && IsMail && Letter!.AnswerTo == Document!.Entry.No)
            {
                string _sender = Document.Entry.Address;
                if (To != "" && !To.Contains(_sender, StringComparison.OrdinalIgnoreCase)) _lines.Add("A címzett nem az, aki a levelet írta: " + _sender);
            }
            return string.Join("\n", _lines);
        }
    }

    public string SendQuestion
    {
        get
        {
            string _who = To.Trim() == "" ? "nincs címzett" : To.Trim();
            string _question = $"Elküldöm neki: {_who}. Ezt nem lehet visszavonni.";
            List<string> _gaps = Regex.Matches(Body, @"\[\p{L}[^\]\n]{0,80}\]").Select(m => m.Value).Distinct().ToList();
            if (_gaps.Count > 0) _question += "\n\nMaradt benne kitöltetlen rész: " + string.Join(", ", _gaps);
            return _question;
        }
    }

    /// <summary>A copy from the archive the owner changed. There are only three things to do with that.</summary>
    public bool IsCopy => Selected?.Item.SourceType == "copy";

    public string AcceptText
    {
        get
        {
            if (IsCopy) return "Maradjon ott";
            if (IsLetter) return "Lezárom küldés nélkül";
            if (HasCode) return "Lezárom átvétel nélkül";
            if (IsResult) return IsGuide ? "Jó lesz, használják" : "Rendben, lezárom";
            if (HasDocument) return "Elintéztem, lezárom";
            return Selected?.Item.SourceType == "mandate" ? "Láttam, lezárom" : "Lezárom válasz nélkül";
        }
    }

    public string AnswerText => IsResult || IsLetter ? "Visszaadom javításra" : HasDocument ? "Átadom a csapatnak" : "Válaszolok";

    public string AnswerHint
    {
        get
        {
            if (IsResult || IsLetter) return "Mit javítsanak rajta?";
            if (IsMail) return "Mit csináljanak vele, vagy mi legyen a válaszban?";
            return HasDocument ? "Mit csináljanak vele?" : "A válaszod";
        }
    }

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

    /// <summary>What gets saved to a file: the letter, or what the colleagues said last.</summary>
    public string FileText => IsLetter
        ? $"Címzett: {To}\nTárgy: {Subject}\n\n{Body}"
        : Notes.LastOrDefault(n => n.Note.Author != Staff.Owner)?.Text ?? "";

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

    /// <summary>A draft is shown as a letter, so it's left out of the talk above it.</summary>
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
            WorkNote? _last = _said.LastOrDefault();
            if (IsLetter && _last != null && _last.Author != Staff.Owner && _last.Text.StartsWith(Letter!.Body)) _said.Remove(_last);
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
