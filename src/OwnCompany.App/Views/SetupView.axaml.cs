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
        FilePickerFileType _json = new FilePickerFileType("JSON") { Patterns = new[] { "*.json" }, AppleUniformTypeIdentifiers = new[] { "public.json" } };
        FilePickerOpenOptions _options = new FilePickerOpenOptions { FileTypeFilter = new[] { _json } };
        IReadOnlyList<IStorageFile> _files = await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFilePickerAsync(_options);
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

    private async void _pickProject(object? sender, RoutedEventArgs e)
    {
        FolderPickerOpenOptions _options = new FolderPickerOpenOptions { Title = "Melyik projekten dolgozhat Bálint?" };
        IReadOnlyList<IStorageFolder> _folders = await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFolderPickerAsync(_options);
        if (_folders.Count > 0 && _folders[0].TryGetLocalPath() is { } _path && DataContext is SetupViewModel _setup) _setup.OpenProject(_path);
    }

    private void _giveMandate(object? sender, RoutedEventArgs e)
    {
        MandateButton.Flyout?.Hide();
        (DataContext as SetupViewModel)?.GiveMandateCommand.Execute(null);
    }

    private async void _signIn(object? sender, RoutedEventArgs e)
    {
        if (DataContext is SetupViewModel _setup && await _setup.StartGmail() is { } _page) await TopLevel.GetTopLevel(this)!.Launcher.LaunchUriAsync(_page);
    }
}
