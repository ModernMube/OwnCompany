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

    /// <summary>The button in a row is about that file, the one below about all of them.</summary>
    private async void _download(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not OfficeViewModel _office) return;
        IReadOnlyList<IStorageFolder> _picked = await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions { Title = "Hová kerüljön?" });
        if (_picked.Count == 1 && _picked[0].TryGetLocalPath() is { } _folder) await _office.Download(_folder, (sender as Button)?.Tag as string);
    }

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
