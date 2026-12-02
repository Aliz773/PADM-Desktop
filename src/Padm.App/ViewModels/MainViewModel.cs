using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Data;
using System.Windows.Shell;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Padm.App.Dialogs;
using Padm.App.Services;
using Padm.Core.Models;
using Padm.Core.Services;
using Padm.Core.Utils;

namespace Padm.App.ViewModels;

public enum NavPage
{
    Downloads,
    Queue,
    Browser,
    Categories,
    Settings
}

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly SettingsService _settingsService;
    private readonly DownloadEngine _engine;
    private readonly DownloadStore _store;
    private readonly ShellService _shell;
    private readonly TrayService _tray;
    private readonly UpdateService _updates;
    private readonly ThemeService _theme;
    private readonly LocalizationService _localization;
    private readonly StartupService _startup;
    private readonly DispatcherTimer _saveTimer;

    private TaskbarItemProgressState _taskbarState = TaskbarItemProgressState.None;
    private double _overallProgress;
    private bool _disposed;

    public MainViewModel(
        SettingsService settingsService,
        DownloadEngine engine,
        DownloadStore store,
        ShellService shell,
        TrayService tray,
        UpdateService updates,
        ThemeService theme,
        LocalizationService localization,
        StartupService startup,
        BrowserViewModel browser)
    {
        _settingsService = settingsService;
        _engine = engine;
        _store = store;
        _shell = shell;
        _tray = tray;
        _updates = updates;
        _theme = theme;
        _localization = localization;
        _startup = startup;
        Browser = browser;

        Downloads = new ObservableCollection<DownloadItem>(_store.Load());
        foreach (var item in Downloads)
        {
            item.NotificationContext = SynchronizationContext.Current;
        }

        DownloadsView = new ListCollectionView(Downloads)
        {
            Filter = FilterDownload
        };
        DownloadsView.SortDescriptions.Add(
            new SortDescription(nameof(DownloadItem.CreatedAt), ListSortDirection.Descending));

        Filters = Enum.GetValues<DownloadFilter>();

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _saveTimer.Tick += (_, _) => SaveNow();

        Settings.PropertyChanged += OnSettingsChanged;
        _engine.StateChanged += OnEngineStateChanged;
        _engine.Completed += OnEngineCompleted;
        _engine.Failed += OnEngineFailed;
        _engine.ProgressTick += OnEngineProgressTick;
        Browser.DownloadRequested += OnBrowserDownloadRequested;
        Browser.OpenDownloadsRequested += OnBrowserOpenDownloads;

        _startup.SetEnabled(Settings.StartWithWindows);
        _engine.MaxConcurrent = Settings.MaxConcurrent;

        RefreshStructure();

        if (Settings.ResumeOnStartup)
        {
            foreach (var item in Downloads
                         .Where(d => d.Status == DownloadStatus.Paused)
                         .OrderBy(d => d.SortOrder)
                         .ToList())
            {
                _engine.Resume(item);
            }
        }
    }

    public ObservableCollection<DownloadItem> Downloads { get; }

    public ListCollectionView DownloadsView { get; }

    public IReadOnlyList<DownloadFilter> Filters { get; }

    public ObservableCollection<CategorySummary> CategorySummaries { get; } = new();

    public BrowserViewModel Browser { get; }

    public AppSettings Settings => _settingsService.Current;

    public Version AppVersion =>
        typeof(MainViewModel).Assembly.GetName().Version ?? new Version(1, 0, 0, 0);

    public string VersionText =>
        LocalizationService.Format("VersionTextFormat", AppVersion.ToString(3));

    public string AboutVersionText => LocalizationService.Format("AboutVersionFormat", AppVersion.ToString(3));

    [ObservableProperty]
    private NavPage _page = NavPage.Downloads;

    [ObservableProperty]
    private DownloadFilter _filter = DownloadFilter.All;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private DownloadCategory? _categoryFilter;

    [ObservableProperty]
    private bool _isCheckingUpdates;

    [ObservableProperty]
    private string _updateStatus = string.Empty;

    [ObservableProperty]
    private string? _updateUrl;

    public int SelectedNavIndex
    {
        get => (int)Page;
        set
        {
            if (value is >= 0 and <= 4 && (int)Page != value)
            {
                Page = (NavPage)value;
            }
        }
    }

    public IReadOnlyList<DownloadItem> ActiveDownloads => Downloads
        .Where(d => d.Status is DownloadStatus.Preparing or DownloadStatus.Downloading)
        .OrderBy(d => d.SortOrder)
        .ToList();

    public IReadOnlyList<DownloadItem> WaitingDownloads => Downloads
        .Where(d => d.Status is DownloadStatus.Queued or DownloadStatus.Paused)
        .OrderBy(d => d.SortOrder)
        .ToList();

    public int ActiveCount => Downloads.Count(d => d.Status is DownloadStatus.Preparing or DownloadStatus.Downloading);

    public int WaitingCount => Downloads.Count(d => d.Status is DownloadStatus.Queued or DownloadStatus.Paused);

    public double TotalSpeed => Downloads
        .Where(d => d.Status is DownloadStatus.Preparing or DownloadStatus.Downloading)
        .Sum(d => d.SpeedBps);

    public bool HasActiveDownloads => ActiveCount > 0;

    public bool HasActiveQueue => ActiveCount > 0;

    public bool HasWaitingQueue => WaitingCount > 0;

    public bool IsQueueEmpty => ActiveCount == 0 && WaitingCount == 0;

    public bool IsDownloadsEmpty => DownloadsView.IsEmpty;

    public bool HasCategoryFilter => CategoryFilter.HasValue;

    public string CategoryFilterText => CategoryFilter is { } category
        ? LocalizationService.Format("CategoryFilterFormat", LocalizationService.Get(CategoryHelper.ResourceKey(category)))
        : string.Empty;

    public string DownloadsSubtitle
    {
        get
        {
            var size = Downloads.Sum(d => d.TotalBytes > 0 ? d.TotalBytes : d.DownloadedBytes);
            return LocalizationService.Format(
                "DownloadsSubtitleFormat",
                Downloads.Count,
                Format.Bytes(size));
        }
    }

    public string QueueSubtitle =>
        LocalizationService.Format("QueueSubtitleFormat", ActiveCount, WaitingCount);

    public string ActiveSummary => ActiveCount == 0
        ? LocalizationService.Get("NoActiveDownloads", "No active downloads")
        : LocalizationService.Format("ActiveSummaryFormat", ActiveCount, Format.Speed(TotalSpeed));

    public string EmptyDownloadsTitle =>
        Filter != DownloadFilter.All || HasCategoryFilter || !string.IsNullOrWhiteSpace(SearchText)
            ? LocalizationService.Get("NoResults", "No downloads match your filters")
            : LocalizationService.Get("EmptyDownloadsTitle", "No downloads yet");

    public string EmptyDownloadsSubtitle =>
        Filter != DownloadFilter.All || HasCategoryFilter || !string.IsNullOrWhiteSpace(SearchText)
            ? LocalizationService.Get("NoResultsHint", "Try a different search or filter.")
            : LocalizationService.Get("EmptyDownloadsSubtitle", "Add a link to start your first download.");

    public TaskbarItemProgressState TaskbarState
    {
        get => _taskbarState;
        private set => SetProperty(ref _taskbarState, value);
    }

    public double OverallProgress
    {
        get => _overallProgress;
        private set => SetProperty(ref _overallProgress, value);
    }

    partial void OnPageChanged(NavPage value) => OnPropertyChanged(nameof(SelectedNavIndex));

    partial void OnFilterChanged(DownloadFilter value) => RefreshFilter();

    partial void OnSearchTextChanged(string value) => RefreshFilter();

    partial void OnCategoryFilterChanged(DownloadCategory? value)
    {
        OnPropertyChanged(nameof(HasCategoryFilter));
        OnPropertyChanged(nameof(CategoryFilterText));
        RefreshFilter();
    }

    [RelayCommand]
    private void NewDownload()
    {
        var viewModel = new AddDownloadViewModel(
            Settings.DownloadFolder,
            Settings.DefaultThreads,
            Settings.GlobalSpeedLimitKbps,
            ReadClipboardUrl());

        var dialog = new AddDownloadDialog(viewModel)
        {
            Owner = Application.Current?.MainWindow
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        if (!viewModel.TryBuild(out var request) || request is null)
        {
            return;
        }

        if (Downloads.Any(d => string.Equals(d.Url, request.Url, StringComparison.OrdinalIgnoreCase)))
        {
            var add = ConfirmDialog.Show(
                Application.Current?.MainWindow,
                LocalizationService.Get("NewDownload", "New download"),
                LocalizationService.Get("DuplicateDownload", "This link is already in the list. Add it again?"),
                LocalizationService.Get("AddDownloadButton", "Download"),
                LocalizationService.Get("CommonCancel", "Cancel"),
                destructive: false);

            if (!add)
            {
                return;
            }
        }

        AddDownload(request, fromBrowser: false);
    }

    public void AddDownload(AddDownloadRequest request, bool fromBrowser)
    {
        if (!UrlHelper.IsHttp(request.Url))
        {
            ShowError(LocalizationService.Get("InvalidUrl", "Enter a valid http or https link."));
            return;
        }

        var folder = string.IsNullOrWhiteSpace(request.Folder) ? Settings.DownloadFolder : request.Folder!;
        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
            return;
        }

        var fileName = string.IsNullOrWhiteSpace(request.FileName)
            ? string.Empty
            : FileNameHelper.Sanitize(request.FileName.Trim());

        var speedKbps = request.SpeedLimitKbps;
        var item = new DownloadItem
        {
            Url = request.Url,
            FileName = fileName,
            Folder = folder,
            ThreadCount = Math.Clamp(request.Threads ?? Settings.DefaultThreads, 1, 16),
            SpeedLimitBytesPerSec = Math.Max(0, (speedKbps ?? 0) * 1024L),
            UseGlobalSpeedLimit = speedKbps is null,
            SortOrder = NextSortOrder(),
            Status = DownloadStatus.Queued
        };

        item.NotificationContext = SynchronizationContext.Current;

        if (request.Headers is not null)
        {
            foreach (var (name, value) in request.Headers)
            {
                if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(value))
                {
                    item.Headers[name] = value;
                }
            }
        }

        Downloads.Insert(0, item);
        SaveSoon();
        RefreshStructure();

        if (request.StartNow)
        {
            _engine.Enqueue(item);
        }
        else
        {
            item.Status = DownloadStatus.Queued;
        }

        if (fromBrowser)
        {
            Browser.ShowStatus(LocalizationService.Get("DownloadAddedToast", "Download added"));
        }
    }

    [RelayCommand]
    private void Pause(DownloadItem? item)
    {
        if (item is null)
        {
            return;
        }

        _engine.Pause(item);
        RefreshStructure();
        SaveSoon();
    }

    [RelayCommand]
    private void Resume(DownloadItem? item)
    {
        if (item is null)
        {
            return;
        }

        _engine.Resume(item);
        RefreshStructure();
        SaveSoon();
    }

    [RelayCommand]
    private void StartNow(DownloadItem? item)
    {
        if (item is null)
        {
            return;
        }

        var minimum = WaitingDownloads.Count > 0 ? WaitingDownloads.Min(d => d.SortOrder) : 0;
        item.SortOrder = minimum - 1;

        if (item.Status == DownloadStatus.Queued)
        {
            _engine.Enqueue(item);
        }
        else if (item.Status is DownloadStatus.Paused or DownloadStatus.Failed)
        {
            _engine.Resume(item);
        }

        RefreshStructure();
        SaveSoon();
    }

    [RelayCommand]
    private void PauseAll()
    {
        _engine.PauseAll();

        foreach (var item in Downloads.Where(d => d.Status == DownloadStatus.Queued))
        {
            item.Status = DownloadStatus.Paused;
        }

        RefreshStructure();
        SaveSoon();
    }

    [RelayCommand]
    private void ResumeAll()
    {
        foreach (var item in Downloads
                     .Where(d => d.Status is DownloadStatus.Queued or DownloadStatus.Paused or DownloadStatus.Failed)
                     .OrderBy(d => d.SortOrder)
                     .ToList())
        {
            if (item.Status == DownloadStatus.Queued)
            {
                _engine.Enqueue(item);
            }
            else
            {
                _engine.Resume(item);
            }
        }

        RefreshStructure();
        SaveSoon();
    }

    [RelayCommand]
    private void ClearCompleted()
    {
        foreach (var item in Downloads.Where(d => d.Status == DownloadStatus.Completed).ToList())
        {
            Downloads.Remove(item);
        }

        RefreshStructure();
        SaveNow();
    }

    [RelayCommand]
    private void MoveUp(DownloadItem? item)
    {
        Move(item, -1);
    }

    [RelayCommand]
    private void MoveDown(DownloadItem? item)
    {
        Move(item, 1);
    }

    private void Move(DownloadItem? item, int direction)
    {
        if (item is null)
        {
            return;
        }

        var waiting = WaitingDownloads.ToList();
        var index = waiting.IndexOf(item);
        var target = index + direction;
        if (index < 0 || target < 0 || target >= waiting.Count)
        {
            return;
        }

        (waiting[index].SortOrder, waiting[target].SortOrder) =
            (waiting[target].SortOrder, waiting[index].SortOrder);

        RefreshStructure();
        SaveSoon();
    }

    [RelayCommand]
    private void Remove(DownloadItem? item)
    {
        if (item is null)
        {
            return;
        }

        var remove = ConfirmDialog.Show(
            Application.Current?.MainWindow,
            LocalizationService.Get("ConfirmRemoveTitle", "Remove download"),
            LocalizationService.Format(
                "RemoveConfirm",
                string.IsNullOrWhiteSpace(item.DisplayName) ? item.Url : item.DisplayName),
            LocalizationService.Get("CommonRemove", "Remove"),
            LocalizationService.Get("CommonCancel", "Cancel"),
            destructive: true);

        if (!remove)
        {
            return;
        }

        _engine.Cancel(item, deleteTemporaryFile: true);
        Downloads.Remove(item);
        SaveNow();
        RefreshStructure();
    }

    [RelayCommand]
    private void DeleteFile(DownloadItem? item)
    {
        if (item is null)
        {
            return;
        }

        var delete = ConfirmDialog.Show(
            Application.Current?.MainWindow,
            LocalizationService.Get("ConfirmDeleteTitle", "Delete file"),
            LocalizationService.Format(
                "DeleteFileConfirm",
                string.IsNullOrWhiteSpace(item.DisplayName) ? item.Url : item.DisplayName),
            LocalizationService.Get("CommonDelete", "Delete"),
            LocalizationService.Get("CommonCancel", "Cancel"),
            destructive: true);

        if (!delete)
        {
            return;
        }

        if (item.Status is DownloadStatus.Preparing or DownloadStatus.Downloading or DownloadStatus.Queued or DownloadStatus.Paused)
        {
            _engine.Cancel(item, deleteTemporaryFile: true);
        }

        if (!string.IsNullOrWhiteSpace(item.FilePath) && !_shell.DeleteFile(item.FilePath))
        {
            ShowError(LocalizationService.Get("CannotOpenFile", "The file could not be deleted."));
            return;
        }

        Downloads.Remove(item);
        SaveNow();
        RefreshStructure();
    }

    [RelayCommand]
    private void OpenItem(DownloadItem? item)
    {
        if (item is null)
        {
            return;
        }

        if (File.Exists(item.FilePath) && _shell.OpenPath(item.FilePath))
        {
            return;
        }

        if (item.Status == DownloadStatus.Completed)
        {
            item.Status = DownloadStatus.Failed;
            item.Error = LocalizationService.Get("FileMissing", "The file no longer exists on disk.");
            SaveSoon();
            RefreshStructure();
        }

        ShowError(LocalizationService.Get("FileMissing", "The file no longer exists on disk."));
    }

    [RelayCommand]
    private void OpenFolder(DownloadItem? item)
    {
        if (item is null)
        {
            return;
        }

        if (!_shell.ShowInFolder(item.FilePath))
        {
            _shell.OpenFolder(item.Folder);
        }
    }

    [RelayCommand]
    private void CopyLink(DownloadItem? item)
    {
        if (item is null)
        {
            return;
        }

        _shell.CopyText(item.Url);
    }

    [RelayCommand]
    private void SelectCategory(DownloadCategory? category)
    {
        if (category is null)
        {
            return;
        }

        CategoryFilter = category;
        Page = NavPage.Downloads;
    }

    [RelayCommand]
    private void ClearCategoryFilter() => CategoryFilter = null;

    [RelayCommand]
    private void BrowseFolder()
    {
        var dialog = new OpenFolderDialog
        {
            Title = LocalizationService.Get("FolderDialogTitle", "Choose download folder"),
            InitialDirectory = Settings.DownloadFolder,
            Multiselect = false
        };

        if (dialog.ShowDialog(Application.Current?.MainWindow) == true &&
            !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            Settings.DownloadFolder = dialog.FolderName;
        }
    }

    [RelayCommand]
    private async Task CheckUpdatesAsync()
    {
        if (IsCheckingUpdates)
        {
            return;
        }

        IsCheckingUpdates = true;
        UpdateStatus = LocalizationService.Get("CheckingUpdates", "Checking for updates…");
        UpdateUrl = null;

        try
        {
            var result = await _updates.CheckAsync(AppVersion, CancellationToken.None);
            if (result is null)
            {
                UpdateStatus = LocalizationService.Get("UpdateError", "Could not check for updates.");
                return;
            }

            var tag = result.LatestTag.TrimStart('v', 'V');
            if (result.HasUpdate)
            {
                UpdateStatus = LocalizationService.Format("UpdateAvailableFormat", tag);
                UpdateUrl = result.ReleaseUrl;
            }
            else if (result.LatestIsNewer && !result.LatestHasWindowsAsset)
            {
                UpdateStatus = LocalizationService.Format("UpdateWindowsMissingFormat", tag);
                UpdateUrl = result.ReleaseUrl;
            }
            else
            {
                UpdateStatus = LocalizationService.Get("UpToDate", "You're up to date.");
            }
        }
        catch
        {
            UpdateStatus = LocalizationService.Get("UpdateError", "Could not check for updates.");
        }
        finally
        {
            IsCheckingUpdates = false;
        }
    }

    [RelayCommand]
    private void OpenUpdate()
    {
        _shell.OpenUrl(UpdateUrl ?? "https://github.com/Aliz773/PADM-Desktop/releases");
    }

    [RelayCommand]
    private void OpenReleases() =>
        _shell.OpenUrl("https://github.com/Aliz773/PADM-Desktop/releases");

    [RelayCommand]
    private void OpenGithub() =>
        _shell.OpenUrl("https://github.com/Aliz773/PADM-Desktop");

    [RelayCommand]
    private void OpenTelegram() =>
        _shell.OpenUrl("https://t.me/TS_PETROS313");

    [RelayCommand]
    private void OpenDataFolder() => _shell.OpenFolder(AppPaths.Root);

    [RelayCommand]
    private void OpenDownloadFolder() => _shell.OpenFolder(Settings.DownloadFolder);

    [RelayCommand]
    private void ClearBrowsingData()
    {
        var clear = ConfirmDialog.Show(
            Application.Current?.MainWindow,
            LocalizationService.Get("ClearBrowsingData", "Clear browsing data"),
            LocalizationService.Get("ClearBrowsingDataConfirm", "Clear browsing history, cookies and cached files?"),
            LocalizationService.Get("CommonDelete", "Clear"),
            LocalizationService.Get("CommonCancel", "Cancel"),
            destructive: true);

        if (clear)
        {
            Browser.RequestClearBrowsingData();
        }
    }

    private bool FilterDownload(object value)
    {
        if (value is not DownloadItem item)
        {
            return false;
        }

        if (CategoryFilter is { } category && item.Category != category)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            var text = SearchText.Trim();
            if (!item.FileName.Contains(text, StringComparison.OrdinalIgnoreCase) &&
                !item.Url.Contains(text, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return Filter switch
        {
            DownloadFilter.Downloading => item.Status is DownloadStatus.Preparing or DownloadStatus.Downloading,
            DownloadFilter.Paused => item.Status == DownloadStatus.Paused,
            DownloadFilter.Completed => item.Status == DownloadStatus.Completed,
            DownloadFilter.Failed => item.Status == DownloadStatus.Failed,
            _ => true
        };
    }

    private void RefreshFilter()
    {
        DownloadsView.Refresh();
        OnPropertyChanged(nameof(IsDownloadsEmpty));
        OnPropertyChanged(nameof(EmptyDownloadsTitle));
        OnPropertyChanged(nameof(EmptyDownloadsSubtitle));
    }

    private void RefreshStructure()
    {
        if (_disposed)
        {
            return;
        }

        DownloadsView.Refresh();
        OnPropertyChanged(nameof(ActiveDownloads));
        OnPropertyChanged(nameof(WaitingDownloads));
        OnPropertyChanged(nameof(ActiveCount));
        OnPropertyChanged(nameof(WaitingCount));
        OnPropertyChanged(nameof(TotalSpeed));
        OnPropertyChanged(nameof(HasActiveDownloads));
        OnPropertyChanged(nameof(HasActiveQueue));
        OnPropertyChanged(nameof(HasWaitingQueue));
        OnPropertyChanged(nameof(IsQueueEmpty));
        OnPropertyChanged(nameof(IsDownloadsEmpty));
        OnPropertyChanged(nameof(DownloadsSubtitle));
        OnPropertyChanged(nameof(QueueSubtitle));
        OnPropertyChanged(nameof(ActiveSummary));
        OnPropertyChanged(nameof(EmptyDownloadsTitle));
        OnPropertyChanged(nameof(EmptyDownloadsSubtitle));
        OnPropertyChanged(nameof(CategoryFilterText));

        RefreshCategorySummaries();
        UpdateTaskbar();
        UpdateTrayTooltip();
    }

    private void RefreshSpeed()
    {
        if (_disposed)
        {
            return;
        }

        OnPropertyChanged(nameof(TotalSpeed));
        OnPropertyChanged(nameof(ActiveSummary));
        UpdateTaskbar();
        UpdateTrayTooltip();
    }

    private void RefreshCategorySummaries()
    {
        CategorySummaries.Clear();
        foreach (var category in Enum.GetValues<DownloadCategory>())
        {
            var items = Downloads.Where(d => d.Category == category).ToList();
            var size = items.Sum(d => Math.Max(d.TotalBytes, d.DownloadedBytes));
            CategorySummaries.Add(new CategorySummary(category, items.Count, size));
        }
    }

    private void UpdateTaskbar()
    {
        var active = Downloads
            .Where(d => d.Status is DownloadStatus.Preparing or DownloadStatus.Downloading)
            .ToList();

        if (active.Count == 0)
        {
            TaskbarState = TaskbarItemProgressState.None;
            OverallProgress = 0;
            return;
        }

        if (active.Any(d => d.TotalBytes <= 0))
        {
            TaskbarState = TaskbarItemProgressState.Indeterminate;
            return;
        }

        var total = active.Sum(d => d.TotalBytes);
        var done = active.Sum(d => Math.Min(d.DownloadedBytes, d.TotalBytes));
        OverallProgress = total > 0 ? Math.Clamp(done / (double)total, 0, 1) : 0;
        TaskbarState = TaskbarItemProgressState.Normal;
    }

    private void UpdateTrayTooltip()
    {
        _tray.SetTooltip(ActiveCount > 0 ? $"PADM • {ActiveSummary}" : "PADM");
    }

    private void OnEngineStateChanged(object? sender, DownloadItem item)
    {
        RunOnUi(() =>
        {
            if (_disposed)
            {
                return;
            }

            RefreshStructure();
            SaveSoon();
        });
    }

    private void OnEngineCompleted(object? sender, DownloadItem item)
    {
        RunOnUi(() =>
        {
            if (_disposed)
            {
                return;
            }

            RefreshStructure();
            SaveSoon();

            if (Settings.Notifications)
            {
                _tray.ShowNotification(
                    LocalizationService.Get("CompletedToastTitle", "Download complete"),
                    string.IsNullOrWhiteSpace(item.DisplayName) ? item.Url : item.DisplayName);
            }
        });
    }

    private void OnEngineFailed(object? sender, DownloadItem item)
    {
        RunOnUi(() =>
        {
            if (_disposed)
            {
                return;
            }

            RefreshStructure();
            SaveSoon();

            if (Settings.Notifications)
            {
                _tray.ShowNotification(
                    LocalizationService.Get("FailedToastTitle", "Download failed"),
                    $"{item.DisplayName}: {item.Error}",
                    isError: true);
            }
        });
    }

    private void OnEngineProgressTick(object? sender, EventArgs e)
    {
        RunOnUi(() =>
        {
            if (!_disposed)
            {
                RefreshSpeed();
            }
        });
    }

    private void OnBrowserDownloadRequested(object? sender, AddDownloadRequest request)
    {
        RunOnUi(() => AddDownload(request, fromBrowser: true));
    }

    private void OnBrowserOpenDownloads(object? sender, EventArgs e)
    {
        RunOnUi(() => Page = NavPage.Downloads);
    }

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AppSettings.Theme):
                _theme.Apply(Settings.Theme);
                break;

            case nameof(AppSettings.Language):
                _localization.Apply(Settings.Language);
                OnLanguageChanged();
                break;

            case nameof(AppSettings.StartWithWindows):
                _startup.SetEnabled(Settings.StartWithWindows);
                break;

            case nameof(AppSettings.MaxConcurrent):
                _engine.MaxConcurrent = Settings.MaxConcurrent;
                break;

            case nameof(AppSettings.AdBlockEnabled):
                Browser.OnAdBlockChanged();
                break;
        }
    }

    private void OnLanguageChanged()
    {
        _tray.RefreshTexts();
        Browser.RefreshTexts();
        RefreshCategorySummaries();
        DownloadsView.Refresh();

        OnPropertyChanged(nameof(VersionText));
        OnPropertyChanged(nameof(AboutVersionText));
        OnPropertyChanged(nameof(DownloadsSubtitle));
        OnPropertyChanged(nameof(QueueSubtitle));
        OnPropertyChanged(nameof(ActiveSummary));
        OnPropertyChanged(nameof(CategoryFilterText));
        OnPropertyChanged(nameof(EmptyDownloadsTitle));
        OnPropertyChanged(nameof(EmptyDownloadsSubtitle));
    }

    private int NextSortOrder()
    {
        var max = Downloads.Count == 0 ? 0 : Downloads.Max(d => d.SortOrder);
        if (max >= int.MaxValue - 2)
        {
            var order = 1;
            foreach (var item in Downloads.OrderBy(d => d.SortOrder))
            {
                item.SortOrder = order++;
            }

            max = order - 1;
        }

        return max + 1;
    }

    private static string? ReadClipboardUrl()
    {
        try
        {
            if (!Clipboard.ContainsText())
            {
                return null;
            }

            var text = Clipboard.GetText().Trim();
            return UrlHelper.LooksLikeUrl(text) ? text : null;
        }
        catch
        {
            return null;
        }
    }

    private static void ShowError(string message)
    {
        ConfirmDialog.Show(
            Application.Current?.MainWindow,
            LocalizationService.Get("ErrorTitle", "PADM"),
            message,
            LocalizationService.Get("CommonClose", "Close"),
            null,
            destructive: false);
    }

    private void SaveSoon()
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
        _saveTimer.Stop();
        _store.Save(Downloads);
    }

    private static void RunOnUi(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            dispatcher.BeginInvoke(action);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _saveTimer.Stop();
        Settings.PropertyChanged -= OnSettingsChanged;
        _engine.StateChanged -= OnEngineStateChanged;
        _engine.Completed -= OnEngineCompleted;
        _engine.Failed -= OnEngineFailed;
        _engine.ProgressTick -= OnEngineProgressTick;
        Browser.DownloadRequested -= OnBrowserDownloadRequested;
        Browser.OpenDownloadsRequested -= OnBrowserOpenDownloads;

        SaveNow();
        _settingsService.SaveNow();
    }
}

public sealed record CategorySummary(DownloadCategory Category, int Count, long Bytes);
