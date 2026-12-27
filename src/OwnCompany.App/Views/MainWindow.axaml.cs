using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using OwnCompany.App.ViewModels;

namespace OwnCompany.App.Views;

/// <summary>The one window of the app.</summary>
public partial class MainWindow : Window
{
    public MainWindow() { InitializeComponent(); }

    private async void _attach(object? sender, RoutedEventArgs e)
    {
        IReadOnlyList<IStorageFile> _picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { AllowMultiple = true });
        if (DataContext is not MainViewModel _main) return;
        foreach (IStorageFile _file in _picked) _main.NewFiles.Add(new PickedFile(_file.Name, _file.OpenReadAsync));
    }
}
