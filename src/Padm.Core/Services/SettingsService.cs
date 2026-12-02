using System.ComponentModel;
using Padm.Core.Models;
using Padm.Core.Utils;

namespace Padm.Core.Services;

public sealed class SettingsService : IDisposable
{
    private readonly Timer _saveTimer;
    private readonly object _gate = new();
    private bool _disposed;

    public SettingsService()
    {
        AppPaths.EnsureCreated();
        Current = JsonFile.Load(AppPaths.SettingsFile, CreateDefault);
        Normalize();
        Current.PropertyChanged += OnPropertyChanged;
        _saveTimer = new Timer(_ => SaveNow(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public AppSettings Current { get; }

    public static AppSettings CreateDefault() => new()
    {
        DownloadFolder = AppPaths.DefaultDownloadFolder,
        MaxConcurrent = 3,
        DefaultThreads = 8,
        Theme = "System",
        Language = "system"
    };

    public void Save() => _saveTimer.Change(400, Timeout.Infinite);

    public void SaveNow()
    {
        if (_disposed)
        {
            return;
        }

        lock (_gate)
        {
            try
            {
                JsonFile.Save(AppPaths.SettingsFile, Current);
            }
            catch
            {
                // Settings must never crash the app.
            }
        }
    }

    private void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppSettings.DownloadFolder))
        {
            EnsureDownloadFolder();
        }

        Save();
    }

    private void Normalize()
    {
        if (string.IsNullOrWhiteSpace(Current.DownloadFolder))
        {
            Current.DownloadFolder = AppPaths.DefaultDownloadFolder;
        }

        Current.MaxConcurrent = Math.Clamp(Current.MaxConcurrent, 1, 8);
        Current.DefaultThreads = Math.Clamp(Current.DefaultThreads, 1, 16);
        Current.GlobalSpeedLimitKbps = Math.Max(0, Current.GlobalSpeedLimitKbps);

        if (Current.Theme is not ("System" or "Dark" or "Light"))
        {
            Current.Theme = "System";
        }

        if (Current.Language is not ("system" or "fa" or "en"))
        {
            Current.Language = "system";
        }

        if (Current.SearchEngine is not ("Google" or "Bing" or "DuckDuckGo"))
        {
            Current.SearchEngine = "Google";
        }

        Current.SiteShields = new Dictionary<string, bool>(
            Current.SiteShields ?? new Dictionary<string, bool>(),
            StringComparer.OrdinalIgnoreCase);

        EnsureDownloadFolder();
    }

    private void EnsureDownloadFolder()
    {
        try
        {
            Directory.CreateDirectory(Current.DownloadFolder);
        }
        catch
        {
            Current.DownloadFolder = AppPaths.DefaultDownloadFolder;
            try
            {
                Directory.CreateDirectory(Current.DownloadFolder);
            }
            catch
            {
                // ignored
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _saveTimer.Dispose();
        SaveNow();
        Current.PropertyChanged -= OnPropertyChanged;
    }
}
