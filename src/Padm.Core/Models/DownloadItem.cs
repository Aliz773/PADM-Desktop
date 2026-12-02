using System.ComponentModel;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;
using Padm.Core.Utils;

namespace Padm.Core.Models;

public sealed class DownloadItem : ObservableObject
{
    /// <summary>
    /// The synchronization context captured when the item was created (the UI thread
    /// in the desktop app). Property change notifications are posted back to it so
    /// the download engine can safely update models from worker threads.
    /// </summary>
    [JsonIgnore]
    public SynchronizationContext? NotificationContext { get; set; } = SynchronizationContext.Current;

    private Guid _id = Guid.NewGuid();
    private string _url = string.Empty;
    private string _fileName = string.Empty;
    private string _folder = string.Empty;
    private string _filePath = string.Empty;
    private string _tempPath = string.Empty;
    private DownloadStatus _status = DownloadStatus.Queued;
    private DownloadCategory _category = DownloadCategory.Other;
    private long _totalBytes;
    private long _downloadedBytes;
    private double _speedBps;
    private long _etaSeconds;
    private int _threadCount = 8;
    private long _speedLimitBytesPerSec;
    private bool _useGlobalSpeedLimit = true;
    private int _sortOrder;
    private DateTimeOffset _createdAt = DateTimeOffset.Now;
    private DateTimeOffset? _completedAt;
    private string? _error;
    private string? _etag;
    private string? _lastModified;
    private string? _mimeType;
    private bool _supportsRanges;

    public Guid Id
    {
        get => _id;
        set => SetProperty(ref _id, value);
    }

    public string Url
    {
        get => _url;
        set
        {
            if (SetProperty(ref _url, value))
            {
                OnPropertyChanged(nameof(Host));
            }
        }
    }

    public string FileName
    {
        get => _fileName;
        set
        {
            if (SetProperty(ref _fileName, value))
            {
                OnPropertyChanged(nameof(DisplayName));
                OnPropertyChanged(nameof(Extension));
            }
        }
    }

    /// <summary>Destination folder selected when the download was created.</summary>
    public string Folder
    {
        get => _folder;
        set => SetProperty(ref _folder, value);
    }

    /// <summary>Final path, available once the file has been moved into place.</summary>
    public string FilePath
    {
        get => _filePath;
        set
        {
            if (SetProperty(ref _filePath, value))
            {
                OnPropertyChanged(nameof(FolderPath));
            }
        }
    }

    public string TempPath
    {
        get => _tempPath;
        set => SetProperty(ref _tempPath, value);
    }

    public DownloadStatus Status
    {
        get => _status;
        set
        {
            if (SetProperty(ref _status, value))
            {
                OnPropertyChanged(nameof(IsActive));
                OnPropertyChanged(nameof(CanPause));
                OnPropertyChanged(nameof(CanResume));
                OnPropertyChanged(nameof(CanRetry));
                OnPropertyChanged(nameof(IsCompleted));
                OnPropertyChanged(nameof(IsIndeterminate));
                OnPropertyChanged(nameof(Progress));
            }
        }
    }

    public DownloadCategory Category
    {
        get => _category;
        set => SetProperty(ref _category, value);
    }

    public long TotalBytes
    {
        get => _totalBytes;
        set
        {
            if (SetProperty(ref _totalBytes, value))
            {
                OnPropertyChanged(nameof(Progress));
                OnPropertyChanged(nameof(IsIndeterminate));
            }
        }
    }

    public long DownloadedBytes
    {
        get => _downloadedBytes;
        set
        {
            if (SetProperty(ref _downloadedBytes, value))
            {
                OnPropertyChanged(nameof(Progress));
            }
        }
    }

    [JsonIgnore]
    public double SpeedBps
    {
        get => _speedBps;
        set => SetProperty(ref _speedBps, value);
    }

    [JsonIgnore]
    public long EtaSeconds
    {
        get => _etaSeconds;
        set => SetProperty(ref _etaSeconds, value);
    }

    public int ThreadCount
    {
        get => _threadCount;
        set => SetProperty(ref _threadCount, value);
    }

    public long SpeedLimitBytesPerSec
    {
        get => _speedLimitBytesPerSec;
        set => SetProperty(ref _speedLimitBytesPerSec, value);
    }

    /// <summary>When true the app-wide speed limit is used instead of the per-item value.</summary>
    public bool UseGlobalSpeedLimit
    {
        get => _useGlobalSpeedLimit;
        set => SetProperty(ref _useGlobalSpeedLimit, value);
    }

    public int SortOrder
    {
        get => _sortOrder;
        set => SetProperty(ref _sortOrder, value);
    }

    public DateTimeOffset CreatedAt
    {
        get => _createdAt;
        set => SetProperty(ref _createdAt, value);
    }

    public DateTimeOffset? CompletedAt
    {
        get => _completedAt;
        set => SetProperty(ref _completedAt, value);
    }

    public string? Error
    {
        get => _error;
        set => SetProperty(ref _error, value);
    }

    public string? ETag
    {
        get => _etag;
        set => SetProperty(ref _etag, value);
    }

    public string? LastModified
    {
        get => _lastModified;
        set => SetProperty(ref _lastModified, value);
    }

    public string? MimeType
    {
        get => _mimeType;
        set => SetProperty(ref _mimeType, value);
    }

    public bool SupportsRanges
    {
        get => _supportsRanges;
        set => SetProperty(ref _supportsRanges, value);
    }

    public List<DownloadSegment> Segments { get; set; } = new();

    /// <summary>Extra request headers captured from the browser (cookies, referer, user agent).</summary>
    public Dictionary<string, string> Headers { get; set; } = new();

    [JsonIgnore]
    public string DisplayName
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(FileName))
            {
                return FileName;
            }

            if (Uri.TryCreate(Url, UriKind.Absolute, out var uri) &&
                uri.Segments.Length > 0 &&
                !string.IsNullOrWhiteSpace(uri.Segments[^1].Trim('/')))
            {
                return Uri.UnescapeDataString(uri.Segments[^1].Trim('/'));
            }

            return Host is { Length: > 0 } ? Host : "…";
        }
    }

    [JsonIgnore]
    public string Host => UrlHelper.DisplayHost(Url);

    [JsonIgnore]
    public string Extension => Path.GetExtension(FileName);

    [JsonIgnore]
    public string FolderPath
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(FilePath))
            {
                return Path.GetDirectoryName(FilePath) ?? Folder;
            }

            return Folder;
        }
    }

    [JsonIgnore]
    public double Progress => TotalBytes > 0
        ? Math.Clamp(DownloadedBytes / (double)TotalBytes, 0, 1)
        : 0;

    [JsonIgnore]
    public bool IsIndeterminate => TotalBytes <= 0 && Status == DownloadStatus.Downloading;

    [JsonIgnore]
    public bool IsActive => Status is DownloadStatus.Preparing or DownloadStatus.Downloading;

    [JsonIgnore]
    public bool CanPause => Status is DownloadStatus.Queued or DownloadStatus.Preparing or DownloadStatus.Downloading;

    [JsonIgnore]
    public bool CanResume => Status is DownloadStatus.Paused or DownloadStatus.Failed;

    [JsonIgnore]
    public bool CanRetry => Status is DownloadStatus.Failed;

    [JsonIgnore]
    public bool IsCompleted => Status == DownloadStatus.Completed;

    public void RecalculateDownloaded()
    {
        DownloadedBytes = Segments.Sum(s => s.Downloaded);
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        var context = NotificationContext;
        if (context is not null && SynchronizationContext.Current != context)
        {
            context.Post(
                static state =>
                {
                    var (item, args) = ((DownloadItem, PropertyChangedEventArgs))state!;
                    item.RaisePropertyChanged(args);
                },
                (this, e));
            return;
        }

        base.OnPropertyChanged(e);
    }

    private void RaisePropertyChanged(PropertyChangedEventArgs e) => base.OnPropertyChanged(e);
}
