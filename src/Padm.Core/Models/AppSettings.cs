using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Padm.Core.Models;

public sealed class AppSettings : ObservableObject
{
    private string _downloadFolder = string.Empty;
    private int _maxConcurrent = 3;
    private int _defaultThreads = 8;
    private int _globalSpeedLimitKbps;
    private string _theme = "System";
    private string _language = "system";
    private bool _notifications = true;
    private bool _minimizeToTray;
    private bool _closeToTray;
    private bool _startWithWindows;
    private bool _adBlockEnabled = true;
    private string _searchEngine = "Google";
    private bool _askWhereToSave;
    private bool _resumeOnStartup;
    private bool _restoreTabs = true;

    public string DownloadFolder
    {
        get => _downloadFolder;
        set => SetProperty(ref _downloadFolder, value);
    }

    public int MaxConcurrent
    {
        get => _maxConcurrent;
        set => SetProperty(ref _maxConcurrent, Math.Clamp(value, 1, 8));
    }

    public int DefaultThreads
    {
        get => _defaultThreads;
        set => SetProperty(ref _defaultThreads, Math.Clamp(value, 1, 16));
    }

    public int GlobalSpeedLimitKbps
    {
        get => _globalSpeedLimitKbps;
        set => SetProperty(ref _globalSpeedLimitKbps, Math.Max(0, value));
    }

    public string Theme
    {
        get => _theme;
        set => SetProperty(ref _theme, value);
    }

    public string Language
    {
        get => _language;
        set => SetProperty(ref _language, value);
    }

    public bool Notifications
    {
        get => _notifications;
        set => SetProperty(ref _notifications, value);
    }

    public bool MinimizeToTray
    {
        get => _minimizeToTray;
        set => SetProperty(ref _minimizeToTray, value);
    }

    public bool CloseToTray
    {
        get => _closeToTray;
        set => SetProperty(ref _closeToTray, value);
    }

    public bool StartWithWindows
    {
        get => _startWithWindows;
        set => SetProperty(ref _startWithWindows, value);
    }

    public bool AdBlockEnabled
    {
        get => _adBlockEnabled;
        set => SetProperty(ref _adBlockEnabled, value);
    }

    public string SearchEngine
    {
        get => _searchEngine;
        set => SetProperty(ref _searchEngine, value);
    }

    public bool AskWhereToSave
    {
        get => _askWhereToSave;
        set => SetProperty(ref _askWhereToSave, value);
    }

    public bool ResumeOnStartup
    {
        get => _resumeOnStartup;
        set => SetProperty(ref _resumeOnStartup, value);
    }

    public bool RestoreTabs
    {
        get => _restoreTabs;
        set => SetProperty(ref _restoreTabs, value);
    }

    /// <summary>Per-site ad-blocking preference. True means shields are enabled.</summary>
    public Dictionary<string, bool> SiteShields { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonIgnore]
    public long GlobalSpeedLimitBytesPerSec => GlobalSpeedLimitKbps > 0 ? GlobalSpeedLimitKbps * 1024L : 0;
}
