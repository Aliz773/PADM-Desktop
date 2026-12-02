using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Padm.App.Services;
using Padm.App.ViewModels;
using Padm.Core.Services;
using Padm.Core.Utils;

namespace Padm.App;

public partial class App : Application
{
    private const string MutexName = @"Local\PADM.Windows.SingleInstance";
    private const string ActivateEventName = @"Local\PADM.Windows.Activate";

    private Mutex? _mutex;
    private EventWaitHandle? _activateEvent;
    private Thread? _activateThread;
    private bool _isExiting;
    private bool _cleanedUp;
    private bool _trayHintShown;

    public SettingsService SettingsService { get; private set; } = null!;
    public DownloadEngine Engine { get; private set; } = null!;
    public DownloadStore DownloadStore { get; private set; } = null!;
    public BrowserStore BrowserStore { get; private set; } = null!;
    public AdBlocker AdBlocker { get; private set; } = null!;
    public ThemeService Theme { get; private set; } = null!;
    public LocalizationService Localization { get; private set; } = null!;
    public TrayService Tray { get; private set; } = null!;
    public ShellService Shell { get; private set; } = null!;
    public StartupService AutoStart { get; private set; } = null!;
    public UpdateService Updates { get; private set; } = null!;
    public BrowserViewModel Browser { get; private set; } = null!;
    public MainViewModel MainModel { get; private set; } = null!;
    public MainWindow? ShellWindow { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        AppPaths.EnsureCreated();
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;

        _activateEvent = new EventWaitHandle(
            false, EventResetMode.AutoReset, ActivateEventName, out _);

        _mutex = new Mutex(true, MutexName, out var createdNew);
        if (!createdNew)
        {
            try
            {
                _activateEvent.Set();
            }
            catch
            {
                // The other instance may still be starting.
            }

            Shutdown();
            return;
        }

        try
        {
            Compose(e.Args);
        }
        catch (Exception ex)
        {
            LogException("startup", ex);
            MessageBox.Show(
                ex.Message,
                "PADM",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown();
        }
    }

    private void Compose(string[] args)
    {
        SettingsService = new SettingsService();
        Theme = new ThemeService(this);
        Localization = new LocalizationService(this);

        Theme.Apply(SettingsService.Current.Theme);
        Localization.Apply(SettingsService.Current.Language);

        DownloadStore = new DownloadStore();
        BrowserStore = new BrowserStore();
        AdBlocker = new AdBlocker(SettingsService.Current);
        Engine = new DownloadEngine(SettingsService.Current);
        Shell = new ShellService();
        AutoStart = new StartupService();
        Updates = new UpdateService();
        Tray = new TrayService();

        Browser = new BrowserViewModel(SettingsService, BrowserStore, AdBlocker, Shell);
        MainModel = new MainViewModel(
            SettingsService,
            Engine,
            DownloadStore,
            Shell,
            Tray,
            Updates,
            Theme,
            Localization,
            AutoStart,
            Browser);

        ShellWindow = new MainWindow
        {
            DataContext = MainModel
        };

        Localization.ApplyFlow(ShellWindow);
        Theme.AttachWindow(ShellWindow);
        ShellWindow.Closing += OnMainWindowClosing;
        ShellWindow.StateChanged += OnMainWindowStateChanged;

        Tray.OpenRequested += (_, _) => ShowMainWindow();
        Tray.PauseAllRequested += (_, _) => MainModel.PauseAllCommand.Execute(null);
        Tray.ResumeAllRequested += (_, _) => MainModel.ResumeAllCommand.Execute(null);
        Tray.ExitRequested += (_, _) => RequestExit();

        var startMinimized = args.Any(a =>
            a.Equals("--minimized", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("-minimized", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("/minimized", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("--tray", StringComparison.OrdinalIgnoreCase));

        if (startMinimized)
        {
            ShellWindow.ShowActivated = false;
        }
        else
        {
            ShellWindow.Show();
        }

        StartActivationListener();
    }

    private void StartActivationListener()
    {
        if (_activateEvent is null)
        {
            return;
        }

        _activateThread = new Thread(() =>
        {
            while (!_isExiting)
            {
                try
                {
                    if (!_activateEvent.WaitOne(TimeSpan.FromSeconds(1)))
                    {
                        continue;
                    }
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch
                {
                    return;
                }

                Dispatcher.BeginInvoke(new Action(ShowMainWindow));
            }
        })
        {
            IsBackground = true,
            Name = "PADM single-instance listener"
        };

        _activateThread.Start();
    }

    public void ShowMainWindow()
    {
        if (ShellWindow is null || _isExiting)
        {
            return;
        }

        if (!ShellWindow.IsVisible)
        {
            ShellWindow.Show();
        }

        if (ShellWindow.WindowState == WindowState.Minimized)
        {
            ShellWindow.WindowState = WindowState.Normal;
        }

        ShellWindow.Activate();

        try
        {
            ShellWindow.Topmost = true;
            ShellWindow.Topmost = false;
            ShellWindow.Focus();
        }
        catch
        {
            // ignored
        }
    }

    private void OnMainWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_isExiting)
        {
            return;
        }

        if (SettingsService.Current.CloseToTray)
        {
            e.Cancel = true;
            ShellWindow?.Hide();
            ShowTrayHint();
            return;
        }

        e.Cancel = true;
        RequestExit();
    }

    private void OnMainWindowStateChanged(object? sender, EventArgs e)
    {
        if (_isExiting || ShellWindow is null)
        {
            return;
        }

        if (ShellWindow.WindowState == WindowState.Minimized &&
            SettingsService.Current.MinimizeToTray)
        {
            ShellWindow.Hide();
            ShowTrayHint();
        }
    }

    private void ShowTrayHint()
    {
        if (_trayHintShown)
        {
            return;
        }

        _trayHintShown = true;
        Tray.ShowNotification(
            LocalizationService.Get("TrayMinimizedTitle", "PADM is still running"),
            LocalizationService.Get("TrayMinimizedBody", "Downloads continue in the background."));
    }

    public void RequestExit()
    {
        if (_isExiting)
        {
            return;
        }

        _isExiting = true;
        Cleanup();
        Shutdown();
    }

    private void Cleanup()
    {
        if (_cleanedUp)
        {
            return;
        }

        _cleanedUp = true;

        try
        {
            MainModel?.SaveNow();
            MainModel?.Dispose();
        }
        catch (Exception ex)
        {
            LogException("main-dispose", ex);
        }

        try
        {
            Browser?.Dispose();
        }
        catch (Exception ex)
        {
            LogException("browser-dispose", ex);
        }

        try
        {
            Engine?.Dispose();
        }
        catch (Exception ex)
        {
            LogException("engine-dispose", ex);
        }

        try
        {
            SettingsService?.Dispose();
        }
        catch (Exception ex)
        {
            LogException("settings-dispose", ex);
        }

        try
        {
            Theme?.Dispose();
        }
        catch
        {
            // ignored
        }

        try
        {
            Tray?.Dispose();
        }
        catch
        {
            // ignored
        }

        try
        {
            _activateEvent?.Set();
            _activateEvent?.Dispose();
        }
        catch
        {
            // ignored
        }

        _activateEvent = null;

        try
        {
            if (_mutex is not null)
            {
                _mutex.ReleaseMutex();
                _mutex.Dispose();
                _mutex = null;
            }
        }
        catch
        {
            // The mutex may be owned by another thread during shutdown.
        }
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        try
        {
            MainModel?.SaveNow();
            SettingsService?.SaveNow();
        }
        catch
        {
            // ignored
        }

        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Cleanup();
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogException("dispatcher", e.Exception);

        if (_isExiting)
        {
            return;
        }

        e.Handled = true;

        try
        {
            MessageBox.Show(
                e.Exception.Message,
                "PADM",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        catch
        {
            // ignored
        }
    }

    private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception)
        {
            LogException("domain", exception);
        }
    }

    private static void LogException(string scope, Exception exception)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.LogsFolder);
            var path = Path.Combine(
                AppPaths.LogsFolder,
                $"crash-{DateTime.Now:yyyyMMdd-HHmmss}.log");
            File.AppendAllText(
                path,
                $"[{DateTimeOffset.Now:O}] {scope}{Environment.NewLine}{exception}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // Logging must never throw.
        }
    }
}
