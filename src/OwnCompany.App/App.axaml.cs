using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using OwnCompany.App.ViewModels;
using OwnCompany.App.Views;
using OwnCompany.Core;

namespace OwnCompany.App;

/// <summary>Lives in the tray as long as the company works. Only stopping the company makes it quit.</summary>
public partial class App : Application
{
    private MainWindow? _window;
    private AboutWindow? _about;
    private MainViewModel? _main;
    private bool _isQuitting;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime _desktop)
        {
            string _folder = Environment.GetEnvironmentVariable("Company__DataPath") ?? CompanyPaths.DataFolder;
            _main = new MainViewModel(new CompanyClient(Path.Combine(_folder, CompanyPaths.SocketName)), new WorkerLauncher().Start);
            _main.Stopped += _quit;
            _window = new MainWindow { DataContext = _main };
            _window.Closing += (s, e) =>
            {
                if (_isQuitting || e.CloseReason != WindowCloseReason.WindowClosing) return;
                e.Cancel = true;
                _putAway();
            };
            _desktop.ShutdownRequested += (s, e) =>
            {
                if (_isQuitting || !OperatingSystem.IsMacOS() || MacQuit.IsLoggingOut()) return;
                e.Cancel = true;
                _about?.Close();
                _putAway();
            };
            if (this.TryGetFeature<IActivatableLifetime>() is { } _dock) _dock.Activated += (s, e) => { if (e.Kind == ActivationKind.Reopen) _open(s, e); };
            _desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _desktop.MainWindow = _window;
            _main.StartRefreshing();
        }
        base.OnFrameworkInitializationCompleted();
    }

    private void _open(object? sender, EventArgs e)
    {
        if (_window == null) return;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    /// <summary>Stands on its own, it can be opened while the main window is put away.</summary>
    private void _showAbout(object? sender, EventArgs e)
    {
        if (_about == null)
        {
            _about = new AboutWindow();
            _about.Closed += (s, a) => _about = null;
            _about.Show();
        }
        _about.Activate();
    }

    /// <summary>Some Linux desktops have no tray at all, there it goes down to the taskbar.</summary>
    private void _putAway()
    {
        if (_window == null) return;
        if (OperatingSystem.IsLinux()) _window.WindowState = WindowState.Minimized;
        else _window.Hide();
    }

    private void _close(object? sender, EventArgs e) => _putAway();

    private void _stopAll(object? sender, EventArgs e) => _main?.StopCompanyCommand.Execute(null);

    private void _quit()
    {
        _isQuitting = true;
        (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
    }
}
