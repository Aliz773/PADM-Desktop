using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace Padm.App.Services;

/// <summary>
/// Applies the light/dark resource dictionary, Fluent theme mode, dark title bar
/// and (on Windows 11) the Mica backdrop to every app window.
/// </summary>
public sealed class ThemeService : IDisposable
{
    private const int DwmUseImmersiveDarkMode = 20;
    private const int DwmSystemBackdropType = 38;
    private const int DwmWindowCornerPreference = 33;
    private const int DwmBackdropMainWindow = 2;
    private const int DwmRoundCorners = 2;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;

    private readonly Application _app;
    private string _theme = "System";
    private bool _disposed;
    private bool _chromeInitialized;
    private bool _chromeDark;

    private const int SwHide = 0;
    private const int SwShow = 5;

    public ThemeService(Application app)
    {
        _app = app;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    public bool IsDark { get; private set; }

    public string Theme => _theme;

    public event EventHandler? ThemeChanged;

    public static bool IsWindows11 => Environment.OSVersion.Version.Build >= 22000;

    public void Apply(string? theme)
    {
        _theme = theme is "Dark" or "Light" ? theme : "System";
        IsDark = _theme == "Dark" || (_theme == "System" && IsSystemDark());

        var dictionary = new ResourceDictionary
        {
            Source = new Uri(IsDark ? "Themes/Brushes.Dark.xaml" : "Themes/Brushes.Light.xaml", UriKind.Relative)
        };

        var merged = _app.Resources.MergedDictionaries;
        for (var i = merged.Count - 1; i >= 0; i--)
        {
            var source = merged[i].Source?.OriginalString ?? string.Empty;
            if (source.Contains("Brushes.", StringComparison.OrdinalIgnoreCase))
            {
                merged.RemoveAt(i);
            }
        }

        merged.Insert(0, dictionary);

        try
        {
            _app.ThemeMode = IsDark ? ThemeMode.Dark : ThemeMode.Light;
        }
        catch
        {
            // Older Windows versions still get the custom resource dictionaries.
        }

        var chromeChanged = _chromeInitialized && _chromeDark != IsDark;

        foreach (Window window in _app.Windows)
        {
            try
            {
                window.ThemeMode = IsDark ? ThemeMode.Dark : ThemeMode.Light;
            }
            catch
            {
                // ignored
            }

            ApplyWindowChrome(window);
        }

        // DWM on Windows 10 keeps the old caption colour until the window is
        // re-shown, even after the immersive-dark attribute has changed.
        if (chromeChanged)
        {
            foreach (Window window in _app.Windows)
            {
                if (!window.IsVisible || window.WindowState == WindowState.Minimized)
                {
                    continue;
                }

                var handle = new WindowInteropHelper(window).Handle;
                if (handle == IntPtr.Zero)
                {
                    continue;
                }

                _ = ShowWindow(handle, SwHide);
                _ = ShowWindow(handle, SwShow);
                window.Activate();
            }
        }

        _chromeInitialized = true;
        _chromeDark = IsDark;

        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void AttachWindow(Window window)
    {
        try
        {
            window.ThemeMode = IsDark ? ThemeMode.Dark : ThemeMode.Light;
        }
        catch
        {
            // ignored
        }

        window.SourceInitialized += (_, _) => ApplyWindowChrome(window);
        if (new WindowInteropHelper(window).Handle != IntPtr.Zero)
        {
            ApplyWindowChrome(window);
        }
    }

    private void ApplyWindowChrome(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var dark = IsDark ? 1 : 0;
        _ = DwmSetWindowAttribute(handle, DwmUseImmersiveDarkMode, ref dark, sizeof(int));

        // Force the non-client area to repaint so a live theme switch updates
        // the native title bar immediately instead of on the next show.
        _ = SetWindowPos(
            handle,
            IntPtr.Zero,
            0,
            0,
            0,
            0,
            SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);

        if (IsWindows11)
        {
            var backdrop = DwmBackdropMainWindow;
            _ = DwmSetWindowAttribute(handle, DwmSystemBackdropType, ref backdrop, sizeof(int));
            var corners = DwmRoundCorners;
            _ = DwmSetWindowAttribute(handle, DwmWindowCornerPreference, ref corners, sizeof(int));

            window.Background = Brushes.Transparent;
            var source = HwndSource.FromHwnd(handle);
            if (source?.CompositionTarget is not null)
            {
                source.CompositionTarget.BackgroundColor = Colors.Transparent;
            }
        }
        else
        {
            window.Background = _app.TryFindResource("WindowBackgroundBrush") as Brush ?? Brushes.Black;
            var source = HwndSource.FromHwnd(handle);
            if (source?.CompositionTarget is not null &&
                window.Background is SolidColorBrush solid)
            {
                source.CompositionTarget.BackgroundColor = solid.Color;
            }
        }
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (_theme != "System" || _disposed)
        {
            return;
        }

        if (e.Category is not (UserPreferenceCategory.General or UserPreferenceCategory.VisualStyle or UserPreferenceCategory.Color))
        {
            return;
        }

        _app.Dispatcher.BeginInvoke(() => Apply(_theme));
    }

    public static bool IsSystemDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var value = key?.GetValue("AppsUseLightTheme");
            if (value is int light)
            {
                return light == 0;
            }
        }
        catch
        {
            // Fall through to the default.
        }

        return false;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
    }

    [DllImport("dwmapi.dll", SetLastError = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int command);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hwnd,
        IntPtr insertAfter,
        int x,
        int y,
        int width,
        int height,
        uint flags);
}
