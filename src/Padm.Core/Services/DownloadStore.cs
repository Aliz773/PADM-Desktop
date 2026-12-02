using Padm.Core.Models;
using Padm.Core.Utils;

namespace Padm.Core.Services;

public sealed class DownloadStore
{
    public List<DownloadItem> Load()
    {
        var items = JsonFile.Load(AppPaths.DownloadsFile, () => new List<DownloadItem>());
        var result = new List<DownloadItem>();

        foreach (var item in items)
        {
            item.Segments ??= new List<DownloadSegment>();
            item.Headers ??= new Dictionary<string, string>();

            if (item.Id == Guid.Empty)
            {
                item.Id = Guid.NewGuid();
            }

            item.NotificationContext = SynchronizationContext.Current;

            if (string.IsNullOrWhiteSpace(item.Folder))
            {
                item.Folder = AppPaths.DefaultDownloadFolder;
            }

            if (string.IsNullOrWhiteSpace(item.TempPath))
            {
                item.TempPath = AppPaths.PartialFile(item.Folder, item.Id);
            }

            if (item.Status == DownloadStatus.Canceled)
            {
                continue;
            }

            if (item.Status is DownloadStatus.Queued or DownloadStatus.Preparing or DownloadStatus.Downloading)
            {
                item.Status = DownloadStatus.Paused;
            }

            if (item.Status == DownloadStatus.Completed)
            {
                if (string.IsNullOrWhiteSpace(item.FilePath) || !File.Exists(item.FilePath))
                {
                    item.Status = DownloadStatus.Failed;
                    item.Error = "The downloaded file no longer exists.";
                }
                else
                {
                    item.TotalBytes = Math.Max(item.TotalBytes, item.DownloadedBytes);
                    item.DownloadedBytes = item.TotalBytes;
                    item.SpeedBps = 0;
                    item.EtaSeconds = 0;
                }
            }

            if (item.Status is DownloadStatus.Paused or DownloadStatus.Failed)
            {
                item.RecalculateDownloaded();
                item.SpeedBps = 0;
                item.EtaSeconds = 0;
            }

            if (item.SortOrder == 0)
            {
                item.SortOrder = result.Count + 1;
            }

            result.Add(item);
        }

        return result;
    }

    public void Save(IEnumerable<DownloadItem> items)
    {
        try
        {
            JsonFile.Save(AppPaths.DownloadsFile, items.ToList());
        }
        catch
        {
            // Never let persistence take down the app.
        }
    }
}
