namespace Padm.Core.Models;

public enum DownloadStatus
{
    Queued,
    Preparing,
    Downloading,
    Paused,
    Completed,
    Failed,
    Canceled
}

public enum DownloadCategory
{
    Apps,
    Video,
    Audio,
    Images,
    Documents,
    Compressed,
    Other
}

public enum DownloadFilter
{
    All,
    Downloading,
    Paused,
    Completed,
    Failed
}

public static class DownloadStatusExtensions
{
    public static bool IsRunning(this DownloadStatus status) =>
        status is DownloadStatus.Preparing or DownloadStatus.Downloading;

    public static bool IsFinished(this DownloadStatus status) =>
        status is DownloadStatus.Completed or DownloadStatus.Failed or DownloadStatus.Canceled;
}
