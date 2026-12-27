using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnCompany.Core;

namespace OwnCompany.App.ViewModels;

/// <summary>Walks the owner through the start: Claude first, then the Telegram bot.</summary>
public partial class SetupViewModel : ObservableObject
{
    private readonly CompanyClient _client;
    private readonly Func<Task> _refresh;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Statement), nameof(IsClaudeMissing), nameof(CanSignIn), nameof(IsSigningIn), nameof(IsClaudeReady), nameof(ClaudeLine), nameof(ClaudeError),
        nameof(IsBotMissing), nameof(IsPairing), nameof(IsBotReady), nameof(TelegramLine), nameof(TelegramError), nameof(PairLink), nameof(PairCode), nameof(FinishText),
        nameof(HasMail), nameof(IsClientMissing), nameof(CanOpenGmail), nameof(IsOpeningGmail), nameof(IsGmailReady), nameof(GmailError), nameof(GmailLine), nameof(GmailPage),
        nameof(NeedsCalendar), nameof(NeedsSending), nameof(NeedsSignIn), nameof(HasCalendar), nameof(CalendarError))]
    [NotifyPropertyChangedFor(nameof(HasNas), nameof(IsNasReady), nameof(IsEnteringNas), nameof(NasLine), nameof(NasError), nameof(Projects), nameof(HasProjects))]
    [NotifyPropertyChangedFor(nameof(CanGiveMandate), nameof(HasMandate), nameof(MandateLine))]
    [NotifyCanExecuteChangedFor(nameof(FinishCommand))]
    private SetupStatus? _status;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBotMissing), nameof(IsPairing), nameof(IsBotReady))]
    private bool _isChangingBot;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectBotCommand))]
    private string _token = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNasReady), nameof(IsEnteringNas))]
    private bool _isChangingNas;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectNasCommand))]
    private string _nasAddress = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectNasCommand))]
    private string _nasShare = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectNasCommand))]
    private string _nasUser = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectNasCommand))]
    private string _nasPassword = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsProjectOpen))]
    [NotifyCanExecuteChangedFor(nameof(SaveProjectCommand))]
    private string _projectPath = "";

    [ObservableProperty] private string _projectCheck = "";
    [ObservableProperty] private string _projectError = "";
    [ObservableProperty] private string _message = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MandateQuestion))]
    private int _mandateScope;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MandateQuestion))]
    private string _mandatePartners = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MandateQuestion))]
    private int _mandateDays = 7;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MandateQuestion))]
    private int _mandateLimit = 5;

    [ObservableProperty] private string _mandateError = "";

    public SetupViewModel(CompanyClient client, Func<Task> refresh)
    {
        _client = client;
        _refresh = refresh;
    }

    private ClaudeState? _claude => Status?.Claude.State;
    private TelegramState? _telegram => Status?.Telegram.State;

    public string Statement
    {
        get
        {
            if (!IsClaudeReady) return "Először Claude-ot kötjük be.";
            if (_telegram == TelegramState.Missing) return "Most jön a Telegram.";
            return _telegram == TelegramState.WaitingForOwner ? "Írj rá a botodra." : "Minden készen áll.";
        }
    }

    public bool IsClaudeMissing => _claude == ClaudeState.Missing;
    public bool CanSignIn => _claude is ClaudeState.SignedOut or ClaudeState.NoSubscription;
    public bool IsSigningIn => _claude == ClaudeState.SigningIn;
    public bool IsClaudeReady => _claude == ClaudeState.Ready;
    public string ClaudeError => _claude == ClaudeState.NoSubscription
        ? "Ehhez a fiókhoz nem tartozik fizetős előfizetés. Jelentkezz be azzal, amelyikhez igen."
        : Status?.Claude.Error ?? "";

    public string ClaudeLine
    {
        get
        {
            string _plan = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(Status?.Claude.Plan ?? "");
            string _ends = Status?.Claude.SignInEnds is { } _date ? $" A bejelentkezés eddig él: {Words.When(_date)}." : "";
            return $"Bejelentkezve, {_plan} előfizetéssel.{_ends}";
        }
    }

    public bool IsBotMissing => _telegram == TelegramState.Missing || IsChangingBot;
    public bool IsPairing => _telegram == TelegramState.WaitingForOwner && !IsChangingBot;
    public bool IsBotReady => _telegram is TelegramState.Connected or TelegramState.OnVps && !IsChangingBot;
    public string TelegramError => Status?.Telegram.Error ?? "";
    public string TelegramLine => _telegram == TelegramState.OnVps
        ? "A bot a VPS-en fut."
        : $"Összekötve: @{Status?.Telegram.BotName}. Csak a te üzeneteidre válaszol.";
    public string PairCode => Status?.Telegram.PairCode ?? "";
    public Uri? PairLink => PairCode == "" ? null : new Uri($"https://t.me/{Status!.Telegram.BotName}?start={PairCode}");
    public string FinishText => IsBotReady ? "Kezdhetjük" : "Kezdjük Telegram nélkül";

    private MailState? _mail => Status?.Mail?.State;

    public bool HasMail => IsClaudeReady && _mail != null;
    public bool IsClientMissing => _mail == MailState.Missing;
    public bool CanOpenGmail => _mail == MailState.SignedOut;
    public bool IsOpeningGmail => _mail == MailState.SigningIn;
    public bool IsGmailReady => _mail == MailState.Connected;
    public string GmailError => Status?.Mail?.Error ?? "";
    public string GmailLine => $"Összekötve: {Status?.Mail?.Address}. " + (Status?.Mail?.CanSend == true
        ? "A program olvassa a leveleidet, és azt küldi el, amit az Irodában jóváhagysz, vagy amire megbízást adtál. Törölni és módosítani nem tud."
        : "A program csak olvasni tudja a leveleidet, küldeni és törölni nem.");
    public Uri? GmailPage => Status?.Mail?.SignInUrl is { } _url ? new Uri(_url) : null;

    public bool HasCalendar => IsGmailReady && Status?.Calendar?.IsOn == true;
    public bool NeedsCalendar => IsGmailReady && Status?.Calendar?.IsOn == false;
    public bool NeedsSending => IsGmailReady && Status?.Mail?.CanSend == false;
    public bool NeedsSignIn => NeedsCalendar || NeedsSending;
    public string CalendarError => Status?.Calendar?.Error ?? "";

    public bool HasMandate => Status?.Mandate != null;
    public bool CanGiveMandate => IsGmailReady && Status?.Mail?.CanSend == true && !HasMandate;
    public string MandateLine => Status?.Mandate == null ? "" : Words.Mandate(Status.Mandate);
    public int[] MandateDayChoices => new[] { 1, 3, 7, 14, 30 };
    public int[] MandateLimitChoices => new[] { 1, 3, 5, 10, 20 };

    /// <summary>What the owner is about to say yes to.</summary>
    public string MandateQuestion
    {
        get
        {
            string _what = MandateScope == 0 ? "válaszlevelet" : "új levelet és választ is";
            string _whom = MandatePartners.Trim() == "" ? "bárkinek, akinek innen már írtál" : "ezekre a címekre: " + MandatePartners.Trim();
            return $"{Words.Name(Staff.Szintia)} {MandateDays} napig jóváhagyás nélkül küldhet {_what} {_whom}. "
                + $"Naponta legfeljebb {MandateLimit} mehet ki. Az elküldött levelet nem lehet visszavonni.";
        }
    }

    [RelayCommand]
    private Task GiveMandate() => _do(async () =>
    {
        MandateEdit _edit = new MandateEdit((MandateScope)MandateScope, MandatePartners, MandateLimit, MandateDays);
        MandateError = await _client.GiveMandate(_edit) ?? "";
    });

    [RelayCommand]
    private Task RevokeMandate() => _do(_client.RevokeMandate);

    private NasStatus? _nas => Status?.Nas;

    public bool HasNas => IsClaudeReady && _nas != null;
    public bool IsNasReady => _nas?.Address != null && !IsChangingNas;
    public bool IsEnteringNas => !IsNasReady;
    public string NasError => _nas?.Error ?? "";
    public string NasLine => $"Összekötve: {_nas?.Address}, {_nas?.Share} megosztás, {_nas?.User} felhasználó."
        + (_nas?.Seen == null ? "" : $" Utoljára elérve: {Words.When(_nas.Seen.Value)}.");

    /// <summary>The folders Bálint may work on, null only if an older worker answers.</summary>
    public List<CodeProject> Projects => Status?.Projects ?? new List<CodeProject>();
    public bool HasProjects => IsClaudeReady && Status?.Projects != null;
    public bool IsProjectOpen => ProjectPath != "";

    /// <summary>A new folder, or one from the list to change its command.</summary>
    public void OpenProject(string path)
    {
        ProjectPath = path;
        ProjectCheck = Projects.FirstOrDefault(p => p.Path == path)?.Check ?? "";
        ProjectError = "";
    }

    [RelayCommand]
    private void ChangeProject(CodeProject project) => OpenProject(project.Path);

    [RelayCommand]
    private void LeaveProject() => OpenProject("");

    [RelayCommand(CanExecute = nameof(IsProjectOpen))]
    private Task SaveProject() => _do(async () =>
    {
        ProjectError = await _client.SetProject(ProjectPath, ProjectCheck) ?? "";
        if (ProjectError == "") ProjectPath = "";
    });

    [RelayCommand]
    private Task ForgetProject(CodeProject project) => _do(() => _client.ForgetProject(project.Name));

    /// <summary>The password only goes to the worker, and only stays here if it has to be corrected.</summary>
    [RelayCommand(CanExecute = nameof(CanConnectNas))]
    private async Task ConnectNas()
    {
        await _do(async () =>
        {
            await _client.ConnectNas(new NasLogin(NasAddress, NasShare, NasUser, NasPassword));
            Status = await _client.Setup(false);
        });
        if (Message != "" || NasError != "") return;
        NasPassword = "";
        IsChangingNas = false;
    }

    private bool CanConnectNas() => new[] { NasAddress, NasShare, NasUser, NasPassword }.All(t => !string.IsNullOrWhiteSpace(t));

    [RelayCommand]
    private void ChangeNas()
    {
        IsChangingNas = !IsChangingNas;
        NasAddress = _nas?.Address ?? "";
        NasShare = _nas?.Share ?? "";
        NasUser = _nas?.User ?? "";
        NasPassword = "";
    }

    [RelayCommand]
    private Task ForgetNas() => _do(_client.ForgetNas);

    public Task TakeGoogleClient(string json) => _do(() => _client.SetGoogleClient(json));

    /// <summary>The page to open in the browser, null if we didn't get that far.</summary>
    public async Task<Uri?> StartGmail()
    {
        string _url = "";
        await _do(async () => _url = await _client.SignInToGmail());
        return _url == "" ? null : new Uri(_url);
    }

    [RelayCommand]
    private Task ForgetGmail() => _do(_client.ForgetGmail);

    [RelayCommand]
    private Task SignIn() => _do(() => _client.SignInToClaude());

    [RelayCommand(CanExecute = nameof(CanConnect))]
    private Task ConnectBot() => _do(async () =>
    {
        await _client.ConnectBot(Token);
        Token = "";
        IsChangingBot = false;
    });

    private bool CanConnect() => !string.IsNullOrWhiteSpace(Token);

    [RelayCommand]
    private void ChangeBot() => IsChangingBot = !IsChangingBot;

    [RelayCommand(CanExecute = nameof(IsClaudeReady))]
    private Task Finish() => _do(async () =>
    {
        await _client.FinishSetup();
        Closed?.Invoke();
    });

    public event Action? Closed;

    private async Task _do(Func<Task> step)
    {
        try
        {
            await step();
            Message = "";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Message = "Nem sikerült, a háttérprogram nem válaszol. Próbáld újra.";
        }
        await _refresh();
    }
}
