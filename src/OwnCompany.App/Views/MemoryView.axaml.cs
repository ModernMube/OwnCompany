using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using OwnCompany.App.ViewModels;

namespace OwnCompany.App.Views;

/// <summary>The memory: what's in it on the left, one of them on the right.</summary>
public partial class MemoryView : UserControl
{
    public MemoryView() { InitializeComponent(); }

    /// <summary>Same as in the office, the command goes first.</summary>
    private void _closeFlyout(object? sender, RoutedEventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        ForgetButton.Flyout!.Hide();
        LearnButton.Flyout!.Hide();
    });

    private async void _pickCode(object? sender, RoutedEventArgs e)
    {
        _closeFlyout(sender, e);
        FolderPickerOpenOptions _options = new FolderPickerOpenOptions { Title = "Melyik projektből tanuljon Bálint?" };
        IReadOnlyList<IStorageFolder> _folders = await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFolderPickerAsync(_options);
        if (_folders.Count == 0 || _folders[0].TryGetLocalPath() is not { } _path || DataContext is not MemoryViewModel _memory) return;
        await _memory.LearnCode(_path);
    }
}
