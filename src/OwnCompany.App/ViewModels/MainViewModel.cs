using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnCompany.Core;

namespace OwnCompany.App.ViewModels;

/// <summary>Something the owner picked for the new task. It's only read when the task is handed over.</summary>
public record PickedFile(string Name, Func<Task<Stream>> Open);

/// <summary>Holds the two rooms together and keeps them fresh.</summary>
public partial class MainViewModel : ObservableObject
{
    private readonly CompanyClient _client;
    private readonly Action? _startWorker;
    private string _requestKey = Guid.NewGuid().ToString("N");
    private bool _isStopping;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInWorkspace))]
    private bool _isInOffice = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInWorkspace))]
    private bool _isInRegistry;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInWorkspace))]
    private bool _isInMemory;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInWorkspace))]
    private bool _isInFinance;

    [ObservableProperty] private bool _isOffline;
    [ObservableProperty] private bool _isWriting;
    [ObservableProperty] private string _warning = "";
    [ObservableProperty] private string _quotaWarning = "";
    [ObservableProperty] private string _mandateLine = "";
    [ObservableProperty] private bool _isNewUrgent;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasQuota), nameof(FiveHourUsed), nameof(WeeklyUsed), nameof(FiveHourText), nameof(WeeklyText), nameof(QuotaHint))]
    private QuotaStatus? _quota;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWorking))]
    private bool _isSettingUp;

    [ObservableProperty] private string _newDetails = "";
    [ObservableProperty] private string _newMessage = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendRequestCommand))]
    private string _newTitle = "";

    public bool IsInWorkspace => !IsInOffice && !IsInRegistry && !IsInMemory && !IsInFinance;
    public bool IsWorking => !IsSettingUp;
    public bool HasQuota => Quota?.FiveHour != null && Quota.Weekly != null;
    public double FiveHourUsed => (Quota?.FiveHour?.Used ?? 0) * 100;
    public double WeeklyUsed => (Quota?.Weekly?.Used ?? 0) * 100;
    public string FiveHourText => $"5 óra {FiveHourUsed:0}%";
    public string WeeklyText => $"Hét {WeeklyUsed:0}%";
    public string QuotaHint => "Ennyi fogyott el a Claude-előfizetésed keretéből."
        + (Quota?.FiveHour?.ResetsAt is { } _short ? $"\nAz 5 órás újratöltődik: {Words.When(_short)}" : "")
        + (Quota?.Weekly?.ResetsAt is { } _long ? $"\nA heti újratöltődik: {Words.When(_long)}" : "");
    public ObservableCollection<PickedFile> NewFiles { get; } = new ObservableCollection<PickedFile>();
    public string ManagerLine => $"{Words.Name(Staff.Adam)} kapja meg, és kiosztja a megfelelő munkatársnak.";
    public SetupViewModel Setup { get; }
    public OfficeViewModel Office { get; }
    public WorkspaceViewModel Workspace { get; }
    public RegistryViewModel Registry { get; }
    public MemoryViewModel Memory { get; }
    public FinanceViewModel Finance { get; }

    public event Action? Stopped;

    /// <summary>startWorker is called when nobody answers.</summary>
    public MainViewModel(CompanyClient client, Action? startWorker = null)
    {
        _client = client;
        _startWorker = startWorker;
        Setup = new SetupViewModel(client, Refresh);
        Setup.Closed += () => IsSettingUp = false;
        Office = new OfficeViewModel(client, Refresh);
        Workspace = new WorkspaceViewModel(client, Refresh);
        Registry = new RegistryViewModel(client);
        Memory = new MemoryViewModel(client);
        Finance = new FinanceViewModel(client);
        Finance.DocumentWanted += no =>
        {
            Registry.Search = no;
            IsInRegistry = true;
        };
    }

    partial void OnIsInOfficeChanged(bool value) { if (value) IsInRegistry = IsInMemory = IsInFinance = false; }

    async partial void OnIsInRegistryChanged(bool value)
    {
        if (!value) return;
        IsInOffice = IsInMemory = IsInFinance = false;
        await Refresh();
    }

    async partial void OnIsInMemoryChanged(bool value)
    {
        if (!value) return;
        IsInOffice = IsInRegistry = IsInFinance = false;
        await Refresh();
    }

    async partial void OnIsInFinanceChanged(bool value)
    {
        if (!value) return;
        IsInOffice = IsInRegistry = IsInMemory = false;
        await Refresh();
    }

    public void StartRefreshing()
    {
        DispatcherTimer _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += async (s, e) => await Refresh();
        _timer.Start();
        _ = Refresh();
    }

    /// <summary>If the app was updated under a running worker, that one is stopped here, and the next round starts the new one.</summary>
    public async Task Refresh()
    {
        if (IsBusy || _isStopping) return;
        IsBusy = true;
        try
        {
            SetupStatus _setup = await _client.Setup(IsSettingUp);
            Setup.Status = _setup;
            if (!_setup.IsDone) IsSettingUp = true;
            Warning = _warningOf(_setup);
            MandateLine = _setup.Mandate == null ? "" : Words.Mandate(_setup.Mandate);
            if (await _client.IsWorkerOld())
            {
                await _client.StopWorker();
                return;
            }
            Quota = await _client.Quota();
            QuotaWarning = "";
            if (Quota.TightUntil is { } _refill)
                QuotaWarning = $"Fogytán a Claude-kereted. {Words.Name(Staff.Adam)} most csak a sürgős feladatokat indítja el, a többit ekkorra tette: {Words.When(_refill)}.";
            List<WorkItem> _work = await _client.Work(Workspace.WithFinished);
            List<StaffStatus> _staff = await _client.Staff();
            bool _isNew = await _meet(_staff);
            await Office.Update(_work, _isNew);
            await Workspace.Update(_work, _staff, _isNew);
            Registry.Mail = _setup.Mail;
            if (IsInRegistry) await Registry.Update();
            if (IsInMemory) await Memory.Update();
            if (IsInFinance) await Finance.Update();
            IsOffline = false;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            IsOffline = true;
            if (!_isStopping) _startWorker?.Invoke();
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>A refresh is under way.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>True if somebody got a new name or face since the last time.</summary>
    private async Task<bool> _meet(List<StaffStatus> staff)
    {
        List<StaffStatus> _changed = staff.Where(Person.HasChanged).ToList();
        foreach (StaffStatus _who in _changed) Person.Meet(_who, _who.FaceVersion == 0 ? null : await _client.Face(_who.Id));
        if (_changed.Count > 0) OnPropertyChanged(nameof(ManagerLine));
        return _changed.Count > 0;
    }

    /// <summary>Stops the worker, then the app has to go too. Left open, it would start the worker again.</summary>
    [RelayCommand]
    private async Task StopCompany()
    {
        _isStopping = true;
        try { await _client.StopWorker(); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }
        Stopped?.Invoke();
    }

    [RelayCommand]
    private Task OpenSetup()
    {
        IsSettingUp = true;
        return Refresh();
    }

    private static string _warningOf(SetupStatus setup)
    {
        if (setup.Claude.State != ClaudeState.Ready) return "Claude nincs bejelentkezve, ezért a munkatársaid most nem tudnak dolgozni.";
        if (setup.Claude.SignInEnds is { } _ends && _ends < DateTime.UtcNow.AddDays(2))
            return $"A Claude-bejelentkezésed lejár: {Words.When(_ends)}. Jelentkezz be újra előtte.";
        return setup.Telegram.Error ?? setup.Mail?.Error ?? "";
    }

    [RelayCommand]
    private void StartWriting() => IsWriting = true;

    [RelayCommand]
    private void StopWriting() => IsWriting = false;

    [RelayCommand]
    private void DropFile(PickedFile file) => NewFiles.Remove(file);

    /// <summary>
    /// The files go first, so that they are there when Ádám starts. The key only changes after a success, so pressing it again after an
    /// error can't double the task, and a file that got through already keeps its number.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendRequest()
    {
        try
        {
            List<PickedFile> _files = NewFiles.ToList();
            List<string> _documents = new List<string>();
            foreach (PickedFile _file in _files)
            {
                NewMessage = $"Átadom ezt a fájlt: {_file.Name}";
                using (Stream _stream = await _file.Open()) _documents.Add((await _client.HandIn(_file.Name, _stream, true)).No);
            }
            await _client.Request(new OwnerRequest(_requestKey, NewTitle.Trim(), NewDetails.Trim(), IsNewUrgent, _documents));
            foreach (PickedFile _file in _files) NewFiles.Remove(_file);
            _requestKey = Guid.NewGuid().ToString("N");
            NewTitle = "";
            NewDetails = "";
            IsNewUrgent = false;
            NewMessage = "";
            IsWriting = false;
            await Refresh();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            NewMessage = "Nem sikerült átadni, a háttérprogram nem válaszol.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            NewMessage = "Nem tudtam megnyitni a fájlt: " + ex.Message;
        }
    }

    private bool CanSend() => !string.IsNullOrWhiteSpace(NewTitle);
}
