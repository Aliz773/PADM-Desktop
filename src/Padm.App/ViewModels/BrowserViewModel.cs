using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Padm.App.Services;
using Padm.Core.Models;
using Padm.Core.Services;
using Padm.Core.Utils;

namespace Padm.App.ViewModels;

public enum BrowserLibraryTab
{
    Bookmarks,
    History
}

public sealed partial class BrowserViewModel : ObservableObject, IDisposable
{
    private readonly SettingsService _settingsService;
    private readonly BrowserStore _store;
    private readonly AdBlocker _blocker;
    private readonly BrowserData _data;
    private readonly DispatcherTimer _saveTimer;
    private readonly DispatcherTimer _statusTimer;

    private BrowserTabViewModel? _selectedTab;
    private bool _isLibraryOpen;
    private BrowserLibraryTab _libraryTab = BrowserLibraryTab.Bookmarks;
    private string _statusMessage = string.Empty;
    private bool _isStatusVisible;
    private bool _isWebViewUnavailable;
    private string _webViewError = string.Empty;
    private bool _disposed;

    public BrowserViewModel(SettingsService settingsService, BrowserStore store, AdBlocker blocker, ShellService shell)
    {
        _settingsService = settingsService;
        _store = store;
        _blocker = blocker;
        Shell = shell;

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        _saveTimer.Tick += (_, _) => SaveNow();

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.6) };
        _statusTimer.Tick += (_, _) =>
        {
            _statusTimer.Stop();
            IsStatusVisible = false;
        };

        _data = _store.Load();

        var bookmarks = _data.Bookmarks
            .Where(b => !string.IsNullOrWhiteSpace(b.Url))
            .GroupBy(b => b.Url, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(b => b.CreatedAt).First())
            .OrderByDescending(b => b.CreatedAt)
            .ToList();
        Bookmarks = new ObservableCollection<BookmarkEntry>(bookmarks);

        var history = _data.History
            .Where(h => !string.IsNullOrWhiteSpace(h.Url))
            .GroupBy(h => h.Url, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(h => h.VisitedAt).First())
            .OrderByDescending(h => h.VisitedAt)
            .Take(800)
            .ToList();
        History = new ObservableCollection<HistoryEntry>(history);

        Bookmarks.CollectionChanged += OnBookmarksChanged;
        History.CollectionChanged += OnHistoryChanged;

        if (_settingsService.Current.RestoreTabs && _data.Tabs.Count > 0)
        {
            foreach (var state in _data.Tabs.Take(20))
            {
                AddTab(state.Url, state.Title, select: false);
            }

            var index = Math.Clamp(_data.ActiveTabIndex, 0, Tabs.Count - 1);
            SelectedTab = Tabs[index];
        }
        else
        {
            AddTab(null, null, select: true);
        }
    }

    public ShellService Shell { get; }

    public ObservableCollection<BrowserTabViewModel> Tabs { get; } = new();

    public ObservableCollection<BookmarkEntry> Bookmarks { get; }

    public ObservableCollection<HistoryEntry> History { get; }

    public event EventHandler<AddDownloadRequest>? DownloadRequested;
    public event EventHandler? ClearBrowsingDataRequested;
    public event EventHandler? FocusAddressRequested;
    public event EventHandler? OpenDownloadsRequested;

    public BrowserTabViewModel? SelectedTab
    {
        get => _selectedTab;
        set
        {
            if (!SetProperty(ref _selectedTab, value))
            {
                return;
            }

            OnPropertyChanged(nameof(SelectedHost));
            OnPropertyChanged(nameof(IsCurrentBookmarked));
            OnPropertyChanged(nameof(IsStartPage));
            UpdateSelectedBookmarkState();
            ScheduleSave();
        }
    }

    public string SelectedHost => SelectedTab?.Host ?? string.Empty;

    public bool IsCurrentBookmarked =>
        SelectedTab is not null && !SelectedTab.IsStartPage &&
        Bookmarks.Any(b => string.Equals(b.Url, SelectedTab.Url, StringComparison.OrdinalIgnoreCase));

    public bool IsStartPage => SelectedTab?.IsStartPage ?? true;

    public bool IsGlobalAdBlockEnabled => _blocker.IsEnabled;

    public bool IsLibraryOpen
    {
        get => _isLibraryOpen;
        set => SetProperty(ref _isLibraryOpen, value);
    }

    public BrowserLibraryTab LibraryTab
    {
        get => _libraryTab;
        set
        {
            if (SetProperty(ref _libraryTab, value))
            {
                OnPropertyChanged(nameof(IsBookmarksTab));
                OnPropertyChanged(nameof(IsHistoryTab));
            }
        }
    }

    public bool IsBookmarksTab => LibraryTab == BrowserLibraryTab.Bookmarks;

    public bool IsHistoryTab => LibraryTab == BrowserLibraryTab.History;

    public bool HasBookmarks => Bookmarks.Count > 0;

    public bool HasHistory => History.Count > 0;

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public bool IsStatusVisible
    {
        get => _isStatusVisible;
        private set => SetProperty(ref _isStatusVisible, value);
    }

    public bool IsWebViewUnavailable
    {
        get => _isWebViewUnavailable;
        set => SetProperty(ref _isWebViewUnavailable, value);
    }

    public string WebViewError
    {
        get => _webViewError;
        set => SetProperty(ref _webViewError, value);
    }

    public void AddTab(string? url, string? title, bool select)
    {
        var tab = new BrowserTabViewModel
        {
            Url = url ?? string.Empty,
            AddressText = url ?? string.Empty,
            Title = string.IsNullOrWhiteSpace(title) ? string.Empty : title,
            ShieldsEnabled = true
        };

        if (!string.IsNullOrWhiteSpace(url))
        {
            tab.IsSecure = url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            tab.SetShieldsSilently(_blocker.IsSiteEnabled(UrlHelper.HostOf(url)));
        }

        tab.PropertyChanged += OnTabPropertyChanged;
        tab.ShieldsChanged += OnTabShieldsChanged;

        Tabs.Add(tab);
        if (select)
        {
            SelectedTab = tab;
        }

        ScheduleSave();
    }

    [RelayCommand]
    private void NewTab() => AddTab(null, null, select: true);

    [RelayCommand]
    private void CloseTab(BrowserTabViewModel? tab)
    {
        tab ??= SelectedTab;
        if (tab is null)
        {
            return;
        }

        var index = Tabs.IndexOf(tab);
        tab.PropertyChanged -= OnTabPropertyChanged;
        tab.ShieldsChanged -= OnTabShieldsChanged;
        Tabs.Remove(tab);

        if (Tabs.Count == 0)
        {
            AddTab(null, null, select: true);
            return;
        }

        if (ReferenceEquals(SelectedTab, tab) || SelectedTab is null)
        {
            SelectedTab = Tabs[Math.Clamp(index, 0, Tabs.Count - 1)];
        }

        ScheduleSave();
    }

    [RelayCommand]
    private void Navigate()
    {
        if (SelectedTab is null)
        {
            return;
        }

        var address = UrlHelper.NormalizeAddress(SelectedTab.AddressText, _settingsService.Current.SearchEngine);
        SelectedTab.AddressText = address;
        SelectedTab.Navigate(address);
    }

    [RelayCommand]
    private void Back() => SelectedTab?.RequestBack();

    [RelayCommand]
    private void Forward() => SelectedTab?.RequestForward();

    [RelayCommand]
    private void Reload() => SelectedTab?.RequestReload();

    [RelayCommand]
    private void Home() => SelectedTab?.RequestHome();

    [RelayCommand]
    private void ToggleBookmark()
    {
        var tab = SelectedTab;
        if (tab is null || !UrlHelper.IsHttp(tab.Url))
        {
            return;
        }

        var existing = Bookmarks.FirstOrDefault(
            b => string.Equals(b.Url, tab.Url, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            Bookmarks.Remove(existing);
            tab.IsBookmarked = false;
            ShowStatus(LocalizationService.Get("BookmarkRemoved", "Bookmark removed"));
        }
        else
        {
            var bookmark = new BookmarkEntry
            {
                Url = tab.Url,
                Title = string.IsNullOrWhiteSpace(tab.Title) ? tab.Url : tab.Title
            };
            Bookmarks.Insert(0, bookmark);
            tab.IsBookmarked = true;
            ShowStatus(LocalizationService.Get("BookmarkAdded", "Bookmark added"));
        }

        OnPropertyChanged(nameof(IsCurrentBookmarked));
        ScheduleSave();
    }

    [RelayCommand]
    private void ShowBookmarks()
    {
        LibraryTab = BrowserLibraryTab.Bookmarks;
        IsLibraryOpen = true;
    }

    [RelayCommand]
    private void ShowHistory()
    {
        LibraryTab = BrowserLibraryTab.History;
        IsLibraryOpen = true;
    }

    [RelayCommand]
    private void CloseLibrary() => IsLibraryOpen = false;

    [RelayCommand]
    private void OpenBookmark(BookmarkEntry? bookmark)
    {
        if (bookmark is null)
        {
            return;
        }

        AddTab(bookmark.Url, bookmark.Title, select: true);
        IsLibraryOpen = false;
    }

    [RelayCommand]
    private void RemoveBookmark(BookmarkEntry? bookmark)
    {
        if (bookmark is null)
        {
            return;
        }

        Bookmarks.Remove(bookmark);
        UpdateSelectedBookmarkState();
        ScheduleSave();
    }

    [RelayCommand]
    private void OpenHistory(HistoryEntry? entry)
    {
        if (entry is null)
        {
            return;
        }

        AddTab(entry.Url, entry.Title, select: true);
        IsLibraryOpen = false;
    }

    [RelayCommand]
    private void RemoveHistory(HistoryEntry? entry)
    {
        if (entry is null)
        {
            return;
        }

        History.Remove(entry);
        ScheduleSave();
    }

    [RelayCommand]
    private void ClearHistory()
    {
        History.Clear();
        ScheduleSave();
    }

    [RelayCommand]
    private void CopyAddress()
    {
        if (SelectedTab is null)
        {
            return;
        }

        if (Shell.CopyText(SelectedTab.Url))
        {
            ShowStatus(LocalizationService.Get("Copied", "Copied"));
        }
    }

    [RelayCommand]
    private void FocusAddress() => FocusAddressRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void OpenDownloads() => OpenDownloadsRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void ClearBrowsingData() => RequestClearBrowsingData();

    [RelayCommand]
    private void OpenExternal()
    {
        if (SelectedTab is not null && UrlHelper.IsHttp(SelectedTab.Url))
        {
            Shell.OpenUrl(SelectedTab.Url);
        }
    }

    public bool IsSiteShieldEnabled(string? url) =>
        _blocker.IsSiteEnabled(UrlHelper.HostOf(url));

    public bool ShouldBlockRequest(string? requestUrl, string? pageUrl, bool isDocument) =>
        Uri.TryCreate(requestUrl, UriKind.Absolute, out var uri) &&
        _blocker.ShouldBlock(uri, pageUrl, isDocument);

    public string NormalizeAddress(string? input) =>
        UrlHelper.NormalizeAddress(input, _settingsService.Current.SearchEngine);

    public void RequestClearBrowsingData() => ClearBrowsingDataRequested?.Invoke(this, EventArgs.Empty);

    public void OnBrowsingDataCleared()
    {
        History.Clear();
        SaveNow();
        ShowStatus(LocalizationService.Get("SiteDataCleared", "Browsing data cleared"));
    }

    public void OnAdBlockChanged()
    {
        OnPropertyChanged(nameof(IsGlobalAdBlockEnabled));
        if (SelectedTab is not null)
        {
            SelectedTab.SetShieldsSilently(
                _blocker.IsSiteEnabled(UrlHelper.HostOf(SelectedTab.Url)));
        }
    }

    public void RefreshTexts()
    {
        foreach (var tab in Tabs)
        {
            tab.RefreshLocalizedText();
        }

        OnPropertyChanged(nameof(SelectedTab));
    }

    public void RequestDownload(string url, string? fileName, Dictionary<string, string>? headers)
    {
        if (!UrlHelper.IsHttp(url))
        {
            return;
        }

        DownloadRequested?.Invoke(this, new AddDownloadRequest
        {
            Url = url,
            FileName = string.IsNullOrWhiteSpace(fileName) ? null : fileName,
            Folder = _settingsService.Current.DownloadFolder,
            Threads = _settingsService.Current.DefaultThreads,
            SpeedLimitKbps = _settingsService.Current.GlobalSpeedLimitKbps,
            StartNow = true,
            Headers = headers
        });
    }

    public void AddHistory(string? url, string? title)
    {
        if (!UrlHelper.IsHttp(url))
        {
            return;
        }

        var existing = History.FirstOrDefault(
            h => string.Equals(h.Url, url, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            History.Remove(existing);
        }

        History.Insert(0, new HistoryEntry
        {
            Url = url!,
            Title = string.IsNullOrWhiteSpace(title) ? url! : title.Trim(),
            VisitedAt = DateTimeOffset.Now
        });

        while (History.Count > 800)
        {
            History.RemoveAt(History.Count - 1);
        }

        ScheduleSave();
    }

    public void UpdateSelectedUrl(string? url)
    {
        if (SelectedTab is null || string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        if (!UrlHelper.IsHttp(url) && !url.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        SelectedTab.Url = url;
        SelectedTab.AddressText = url;
        SelectedTab.IsSecure = url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        SelectedTab.SetShieldsSilently(_blocker.IsSiteEnabled(UrlHelper.HostOf(url)));
        OnPropertyChanged(nameof(SelectedHost));
        OnPropertyChanged(nameof(IsCurrentBookmarked));
        OnPropertyChanged(nameof(IsStartPage));
        UpdateSelectedBookmarkState();
        ScheduleSave();
    }

    public void ShowStatus(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        StatusMessage = message;
        IsStatusVisible = true;
        _statusTimer.Stop();
        _statusTimer.Start();
    }

    private void OnTabPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not BrowserTabViewModel tab)
        {
            return;
        }

        if (ReferenceEquals(tab, SelectedTab) &&
            e.PropertyName is nameof(BrowserTabViewModel.Url) or nameof(BrowserTabViewModel.Host) or nameof(BrowserTabViewModel.IsStartPage))
        {
            OnPropertyChanged(nameof(SelectedHost));
            OnPropertyChanged(nameof(IsCurrentBookmarked));
            OnPropertyChanged(nameof(IsStartPage));
            UpdateSelectedBookmarkState();
        }

        if (e.PropertyName is nameof(BrowserTabViewModel.Url) or nameof(BrowserTabViewModel.Title))
        {
            ScheduleSave();
        }
    }

    private void OnTabShieldsChanged(object? sender, EventArgs e)
    {
        if (sender is not BrowserTabViewModel tab)
        {
            return;
        }

        var host = UrlHelper.HostOf(tab.Url);
        if (!string.IsNullOrWhiteSpace(host))
        {
            _blocker.SetSiteEnabled(host, tab.ShieldsEnabled);
            _settingsService.Save();
            tab.RequestReload();
            ShowStatus(LocalizationService.Get(
                tab.ShieldsEnabled ? "ShieldOn" : "ShieldOff",
                tab.ShieldsEnabled ? "Shields are on" : "Shields are off"));
        }
    }

    private void UpdateSelectedBookmarkState()
    {
        if (SelectedTab is null)
        {
            return;
        }

        SelectedTab.IsBookmarked = !SelectedTab.IsStartPage &&
            Bookmarks.Any(b => string.Equals(b.Url, SelectedTab.Url, StringComparison.OrdinalIgnoreCase));
    }

    private void OnBookmarksChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(HasBookmarks));
        UpdateSelectedBookmarkState();
    }

    private void OnHistoryChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(HasHistory));
    }

    private void ScheduleSave()
    {
        if (_disposed)
        {
            return;
        }

        _saveTimer.Stop();
        _saveTimer.Start();
    }

    public void SaveNow()
    {
        if (_disposed)
        {
            return;
        }

        _saveTimer.Stop();
        _data.Bookmarks = Bookmarks.ToList();
        _data.History = History.ToList();
        _data.Tabs = Tabs
            .Select(t => new BrowserTabState { Url = t.Url, Title = t.Title })
            .ToList();
        _data.ActiveTabIndex = SelectedTab is null ? 0 : Math.Max(0, Tabs.IndexOf(SelectedTab));
        _store.Save(_data);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        SaveNow();
        _disposed = true;
        _saveTimer.Stop();
        _statusTimer.Stop();
    }
}
