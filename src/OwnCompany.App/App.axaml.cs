using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using OwnCompany.App.ViewModels;
using OwnCompany.App.Views;
using OwnCompany.Core;

namespace OwnCompany.App;

/// <summary>Lives in the tray. Closing the window only hides it, the company works on in the worker anyway.</summary>
public partial class App : Application
{
    private MainWindow? _window;
    private MainViewModel? _main;
    private bool _isQuitting;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime _desktop)
        {
            string _folder = Environment.GetEnvironmentVariable("Company__DataPath") ?? CompanyPaths.DataFolder;
            _main = new MainViewModel(new CompanyClient(Path.Combine(_folder, CompanyPaths.SocketName)), new WorkerLauncher().Start);
            _main.Stopped += () => _quit(null, EventArgs.Empty);
            _window = new MainWindow { DataContext = _main };
            _window.Closing += (s, e) =>
            {
                if (_isQuitting || e.CloseReason != WindowCloseReason.WindowClosing) return;
                e.Cancel = true;
                _window.Hide();
            };
            _desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _desktop.MainWindow = _window;
            _main.StartRefreshing();
        }
        base.OnFrameworkInitializationCompleted();
    }

    private void _open(object? sender, EventArgs e)
    {
        _window?.Show();
        _window?.Activate();
    }

    private void _stopAll(object? sender, EventArgs e) => _main?.StopCompanyCommand.Execute(null);

    private void _quit(object? sender, EventArgs e)
    {
        _isQuitting = true;
        (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
    }
}
