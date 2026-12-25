using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using OwnCompany.App.ViewModels;

namespace OwnCompany.App.Views;

/// <summary>The first screen anybody sees.</summary>
public partial class SetupView : UserControl
{
    public SetupView() { InitializeComponent(); }

    /// <summary>Google's file goes straight to the worker, which puts it away. The owner can delete the download after.</summary>
    private async void _pickClient(object? sender, RoutedEventArgs e)
    {
        IReadOnlyList<IStorageFile> _files = await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFilePickerAsync(
            new FilePickerOpenOptions { FileTypeFilter = new[] { new FilePickerFileType("JSON") { Patterns = new[] { "*.json" }, AppleUniformTypeIdentifiers = new[] { "public.json" } } } });
        if (_files.Count == 0 || DataContext is not SetupViewModel _setup) return;
        try
        {
            using (StreamReader _reader = new StreamReader(await _files[0].OpenReadAsync())) await _setup.TakeGoogleClient(await _reader.ReadToEndAsync());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _setup.Message = "Nem tudtam megnyitni a fájlt: " + ex.Message;
        }
    }

    private async void _signIn(object? sender, RoutedEventArgs e)
    {
        if (DataContext is SetupViewModel _setup && await _setup.StartGmail() is { } _page) await TopLevel.GetTopLevel(this)!.Launcher.LaunchUriAsync(_page);
    }
}
