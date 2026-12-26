using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using OwnCompany.App.ViewModels;

namespace OwnCompany.App.Views;

/// <summary>The office: list on the left, the paper itself on the right.</summary>
public partial class OfficeView : UserControl
{
    public OfficeView() { InitializeComponent(); }

    /// <summary>A flyout doesn't close on its own, and the button's command still has to run first.</summary>
    private void _closeQuestion(object? sender, RoutedEventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        SendButton.Flyout!.Hide();
        TakeButton.Flyout!.Hide();
        RejectButton.Flyout!.Hide();
    });

    private async void _saveFile(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not OfficeViewModel _office || _office.Selected == null) return;

        string _name = string.Join("", _office.Selected.Title.Split(Path.GetInvalidFileNameChars())).TrimEnd('.');
        string _text = _office.FileText;
        IStorageFile? _file = await TopLevel.GetTopLevel(this)!.StorageProvider.SaveFilePickerAsync(
            new FilePickerSaveOptions { SuggestedFileName = _name + ".txt", DefaultExtension = "txt" });
        if (_file == null) return;

        try
        {
            using (StreamWriter _writer = new StreamWriter(await _file.OpenWriteAsync())) await _writer.WriteAsync(_text);
            _office.Message = "Elmentve: " + _file.Name;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _office.Message = "Nem sikerült menteni: " + ex.Message;
        }
    }
}
