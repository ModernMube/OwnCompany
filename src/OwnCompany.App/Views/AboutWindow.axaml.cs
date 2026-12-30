using Avalonia.Controls;
using Avalonia.Interactivity;
using OwnCompany.App.ViewModels;
using OwnCompany.Core;

namespace OwnCompany.App.Views;

/// <summary>Version, links and the team, with the names and faces the owner gave them.</summary>
public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        VersionText.Text = "Verzió: " + typeof(AboutWindow).Assembly.GetName().Version!.ToString(3);
        Team.ItemsSource = Staff.Everybody.Select(Person.Of).ToList();
    }

    private void _close(object? sender, RoutedEventArgs e) => Close();
}
