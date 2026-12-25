using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OwnCompany.Core;

namespace OwnCompany.App.ViewModels;

/// <summary>A letter as it shows up in the book, or above the talk in the office.</summary>
public class LetterCard
{
    public RegistryEntry Entry { get; }
    public string Text { get; }

    public LetterCard(RegistryEntry entry, string text = "")
    {
        Entry = entry;
        Text = text;
    }

    public string Subject => Entry.Subject;
    public string Partner => Entry.Partner;
    public string Kind => Words.Letter(Entry.Kind);
    public string Line => $"{Kind} · {Words.When(Entry.At)}";
    public string Facts => $"{Entry.No}, {Words.When(Entry.At)}" + (Entry.DueAt == null ? "" : $"\nHatáridő: {Words.When(Entry.DueAt.Value)}") + (Entry.Attachments == "" ? "" : "\nMelléklet: " + Entry.Attachments);
    public string From => Entry.Partner == Entry.Address ? Entry.Address : $"{Entry.Partner} <{Entry.Address}>";
    public string Summary => Entry.Summary;
    public Uri Link => new Uri(Entry.Link);
}

/// <summary>Brigi's book: the letters that matter, with a search over all of them.</summary>
public partial class RegistryViewModel : ObservableObject
{
    private readonly CompanyClient _client;
    private List<RegistryEntry> _entries = new List<RegistryEntry>();

    [ObservableProperty] private List<LetterCard> _letters = new List<LetterCard>();
    [ObservableProperty] private string _statement = "";
    [ObservableProperty] private string _hint = "";
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private Choice<LetterKind?> _kind;
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private Choice<LetterKind>? _sortedAs;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMailbox))]
    private MailStatus? _mail;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOpened))]
    private LetterCard? _opened;

    [ObservableProperty] private LetterCard? _selected;

    public RegistryViewModel(CompanyClient client)
    {
        _client = client;
        _kind = Kinds[0];
    }

    public Person Keeper => Person.Of(Staff.Brigi);
    public bool HasOpened => Opened != null;
    public bool HasMailbox => Mail?.State == MailState.Connected;

    public List<Choice<LetterKind?>> Kinds { get; } = new List<Choice<LetterKind?>> { new Choice<LetterKind?>("Minden levél", null) }
        .Concat(Enum.GetValues<LetterKind>().Where(k => k is not (LetterKind.Info or LetterKind.Ad)).Select(k => new Choice<LetterKind?>(Words.Letter(k), k))).ToList();

    public List<Choice<LetterKind>> Sorts { get; } = Enum.GetValues<LetterKind>().Select(k => new Choice<LetterKind>(Words.Letter(k), k)).ToList();

    public async Task Update()
    {
        List<RegistryEntry> _fresh = await _client.Registry(Search, Kind?.Value);
        Statement = _fresh.Count == 0 ? "Nincs ilyen levél." : _fresh.Count == 200 ? "A legutóbbi 200 levél." : $"{_fresh.Count} levél.";
        Hint = HasMailbox ? Mail!.Checked == null ? "Most nézem át a postafiókodat." : $"{Mail.Address}, utoljára megnézve: {Words.When(Mail.Checked.Value)}"
            : "Nincs bekötve postafiók. A Beállításokban tudod megadni.";
        if (Mail?.Error is { } _error) Hint = _error;
        if (_fresh.SequenceEqual(_entries)) return;

        _entries = _fresh;
        long? _id = Selected?.Entry.Id;
        Letters = _fresh.Select(e => new LetterCard(e)).ToList();
        Selected = Letters.FirstOrDefault(l => l.Entry.Id == _id);
        if (_id != null && Selected != null) await _open(_id.Value);
    }

    /// <summary>Goes out without an answer to wait for, the letters show up with one of the next refreshes.</summary>
    [RelayCommand]
    private Task CheckMail() => _try(_client.CheckMail);

    async partial void OnSearchChanged(string value) => await _try(Update);
    async partial void OnKindChanged(Choice<LetterKind?> value) => await _try(Update);

    async partial void OnSelectedChanged(LetterCard? oldValue, LetterCard? newValue)
    {
        if (newValue == null) Opened = null;
        else if (newValue.Entry.Id != Opened?.Entry.Id) await _try(() => _open(newValue.Entry.Id));
    }

    async partial void OnSortedAsChanged(Choice<LetterKind>? value)
    {
        if (value == null || Opened == null || Opened.Entry.Kind == value.Value) return;
        await _try(async () =>
        {
            await _client.SetLetterKind(Opened.Entry.Id, value.Value);
            await Update();
        });
    }

    public Task<byte[]> File() => _client.LetterFile(Opened!.Entry.Id);

    private async Task _open(long id)
    {
        Letter? _letter = await _client.Letter(id);
        if (_letter == null || Selected?.Entry.Id != id) return;
        Opened = new LetterCard(_letter.Entry, _letter.Text);
        SortedAs = Sorts.FirstOrDefault(k => k.Value == _letter.Entry.Kind);
    }

    private async Task _try(Func<Task> step)
    {
        try
        {
            await step();
            Message = "";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Message = "Nem sikerült, a háttérprogram nem válaszol.";
        }
    }
}
