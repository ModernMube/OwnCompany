using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnCompany.Core;

namespace OwnCompany.App.ViewModels;

/// <summary>One colleague's file: who they are, how they work, and what the owner can change about it.</summary>
public partial class AgentViewModel : ObservableObject
{
    private static readonly CultureInfo _hungarian = CultureInfo.GetCultureInfo("hu-HU");
    private readonly CompanyClient _client;
    private readonly Func<Task> _refresh;
    private readonly StaffStatus _who;
    private byte[]? _newFace;
    private bool _isFaceDropped;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoaded), nameof(Week), nameof(Finished), nameof(Rules), nameof(Models), nameof(Efforts), nameof(HasOwnPrompt))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private StaffProfile? _profile;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOwnFace))]
    private Person _look;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOwnPrompt))]
    private string _prompt = "";

    [ObservableProperty] private string _name = "";
    [ObservableProperty] private Choice<string>? _model;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EffortHint))]
    private Choice<string>? _effort;

    [ObservableProperty] private string _message = "";

    public AgentViewModel(CompanyClient client, StaffStatus who, Func<Task> refresh)
    {
        _client = client;
        _who = who;
        _refresh = refresh;
        _look = Person.Of(who.Id);
    }

    public event Action? Closed;

    public bool IsLoaded => Profile != null;
    public string Role => _who.Role;
    public bool IsAway => !_who.IsActive;
    public string State => IsAway ? "Még nem kezdett el dolgozni. Amit itt beállítasz, akkor lép életbe, amikor munkába áll."
        : _who.CurrentTitle != null ? "Most ezen dolgozik: " + _who.CurrentTitle : "Most szabad.";
    public string Queued => _count(_who.Queued);
    public string Today => _count(_who.TokensToday);
    public string Week => _count(Profile?.TokensThisWeek ?? 0);
    public string Finished => _count(Profile?.Finished ?? 0);
    public string Rules => Profile?.Rules ?? "";
    public List<Choice<string>> Models => Profile?.Models.Select(m => new Choice<string>(Words.Model(m), m)).ToList() ?? new List<Choice<string>>();
    public List<Choice<string>> Efforts => Profile?.Efforts.Select(e => new Choice<string>(Words.Effort(e), e)).ToList() ?? new List<Choice<string>>();
    public string EffortHint => Effort?.Value is "xhigh" or "max"
        ? "Ezen a szinten egy rövid feladat is percekig tarthat, és sokszorosan fogyaszthatja a Claude-keretedet."
        : "Magasabb efforttal alaposabban gondolkodik, de lassabb, és gyorsabban fogy a Claude-kereted.";
    public bool HasOwnPrompt => Profile != null && Prompt.Trim() != Profile.OriginalPrompt;
    public bool HasOwnFace => _newFace != null || !_isFaceDropped && _who.FaceVersion != 0;

    public async Task Load()
    {
        try
        {
            StaffProfile _found = await _client.Profile(_who.Id);
            Profile = _found;
            Name = _found.Name;
            Prompt = _found.Prompt;
            Model = Models.First(m => m.Value == _found.Model);
            Effort = Efforts.First(e => e.Value == _found.Effort);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Message = "Nem tudtam betölteni az adatait, a háttérprogram nem válaszol.";
        }
    }

    /// <summary>Only shows it for now, Save sends it.</summary>
    public void TakePhoto(Stream file)
    {
        byte[]? _portrait = Photo.Portrait(file);
        if (_portrait == null) { Message = "Ezt a képet nem tudom megnyitni. JPG, PNG vagy WebP kell."; return; }
        _newFace = _portrait;
        Message = "";
        Look = new Person(_who.Id, _portrait);
    }

    [RelayCommand]
    private void DropPhoto()
    {
        _newFace = null;
        _isFaceDropped = true;
        Look = new Person(_who.Id);
    }

    [RelayCommand]
    private void ResetPrompt() => Prompt = Profile!.OriginalPrompt;

    [RelayCommand(CanExecute = nameof(IsLoaded))]
    private async Task Save()
    {
        try
        {
            Message = await _client.EditProfile(_who.Id, new StaffEdit(Name, Prompt, Model!.Value, Effort!.Value, _newFace, _isFaceDropped)) ?? "";
            if (Message != "") return;
            await _refresh();
            Closed?.Invoke();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Message = "Nem sikerült menteni, a háttérprogram nem válaszol.";
        }
    }

    private static string _count(long number) => number.ToString("N0", _hungarian);
}
