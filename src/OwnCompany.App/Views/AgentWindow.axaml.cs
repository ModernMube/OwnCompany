using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using OwnCompany.App.ViewModels;

namespace OwnCompany.App.Views;

/// <summary>Opens when the owner clicks a colleague's card.</summary>
public partial class AgentWindow : Window
{
    public AgentWindow() { InitializeComponent(); }

    public AgentWindow(AgentViewModel agent) : this()
    {
        DataContext = agent;
        agent.Closed += Close;
        Opened += async (s, e) => await agent.Load();
    }

    private void _close(object? sender, RoutedEventArgs e) => Close();

    private async void _pickPhoto(object? sender, RoutedEventArgs e)
    {
        AgentViewModel _agent = (AgentViewModel)DataContext!;
        FilePickerFileType _pictures = new FilePickerFileType("Képek")
        {
            Patterns = new[] { "*.jpg", "*.jpeg", "*.png", "*.webp" },
            AppleUniformTypeIdentifiers = new[] { "public.jpeg", "public.png", "org.webmproject.webp" }
        };
        FilePickerOpenOptions _options = new FilePickerOpenOptions { Title = "Fotó cseréje", FileTypeFilter = new[] { _pictures } };
        IReadOnlyList<IStorageFile> _files = await StorageProvider.OpenFilePickerAsync(_options);
        if (_files.Count == 0) return;

        try
        {
            using (Stream _file = await _files[0].OpenReadAsync()) _agent.TakePhoto(_file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _agent.Message = "Nem tudom megnyitni a fájlt: " + ex.Message;
        }
    }
}
