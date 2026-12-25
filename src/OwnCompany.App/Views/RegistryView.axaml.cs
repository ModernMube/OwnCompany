using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using OwnCompany.App.ViewModels;

namespace OwnCompany.App.Views;

/// <summary>The book of letters: the list on the left, the opened letter on the right.</summary>
public partial class RegistryView : UserControl
{
    public RegistryView() { InitializeComponent(); }

    private async void _saveFile(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not RegistryViewModel { Opened: { } _letter } _registry) return;
        IStorageFile? _file = await TopLevel.GetTopLevel(this)!.StorageProvider.SaveFilePickerAsync(
            new FilePickerSaveOptions { SuggestedFileName = _letter.Entry.No.Replace('/', '-') + ".eml", DefaultExtension = "eml" });
        if (_file == null) return;
        try
        {
            byte[] _content = await _registry.File();
            using (Stream _stream = await _file.OpenWriteAsync()) await _stream.WriteAsync(_content);
            _registry.Message = "Elmentve: " + _file.Name;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException)
        {
            _registry.Message = "Nem sikerült menteni: " + ex.Message;
        }
    }
}
