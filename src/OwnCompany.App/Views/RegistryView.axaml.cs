using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using OwnCompany.App.ViewModels;

namespace OwnCompany.App.Views;

/// <summary>The book of documents: the list on the left, the opened one on the right.</summary>
public partial class RegistryView : UserControl
{
    public RegistryView() { InitializeComponent(); }

    /// <summary>The command goes first, same as in the memory.</summary>
    private void _closeFlyout(object? sender, RoutedEventArgs e) => Dispatcher.UIThread.Post(() => RemoveButton.Flyout!.Hide());

    private async void _handIn(object? sender, RoutedEventArgs e)
    {
        IReadOnlyList<IStorageFile> _files = await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = true });
        if (_files.Count == 0 || DataContext is not RegistryViewModel _registry) return;
        await _registry.HandIn(_files.Select(f => (f.Name, (Func<Task<Stream>>)f.OpenReadAsync)));
    }

    private async void _showFile(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not RegistryViewModel _registry || await _registry.Fetch() is not { } _path) return;
        await TopLevel.GetTopLevel(this)!.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(Path.GetDirectoryName(_path)!));
    }
}
