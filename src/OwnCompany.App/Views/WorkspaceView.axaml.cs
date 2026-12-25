using Avalonia.Controls;
using Avalonia.Interactivity;
using OwnCompany.App.ViewModels;

namespace OwnCompany.App.Views;

/// <summary>Everybody's desk side by side.</summary>
public partial class WorkspaceView : UserControl
{
    public WorkspaceView() { InitializeComponent(); }

    private void _openFile(object? sender, RoutedEventArgs e)
    {
        DeskView _desk = (DeskView)((Button)sender!).DataContext!;
        new AgentWindow(((WorkspaceViewModel)DataContext!).FileOf(_desk.Who)).ShowDialog((Window)TopLevel.GetTopLevel(this)!);
    }
}
