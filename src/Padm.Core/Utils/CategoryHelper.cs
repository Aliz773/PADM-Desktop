using Padm.Core.Models;

namespace Padm.Core.Utils;

public static class CategoryHelper
{
    public static DownloadCategory FromFileName(string? fileName)
    {
        var extension = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
        return extension switch
        {
            ".apk" or ".apks" or ".xapk" or ".aab" or ".exe" or ".msi" or ".msix" or ".appx" or ".dmg" or ".deb" or ".rpm" => DownloadCategory.Apps,
            ".mp4" or ".mkv" or ".avi" or ".mov" or ".webm" or ".wmv" or ".flv" or ".m4v" or ".ts" or ".m3u8" => DownloadCategory.Video,
            ".mp3" or ".flac" or ".wav" or ".m4a" or ".aac" or ".ogg" or ".opus" or ".wma" or ".mid" => DownloadCategory.Audio,
            ".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" or ".bmp" or ".svg" or ".tif" or ".tiff" or ".ico" or ".heic" => DownloadCategory.Images,
            ".pdf" or ".doc" or ".docx" or ".xls" or ".xlsx" or ".ppt" or ".pptx" or ".txt" or ".rtf" or ".odt" or ".csv" or ".epub" or ".mobi" => DownloadCategory.Documents,
            ".zip" or ".rar" or ".7z" or ".tar" or ".gz" or ".bz2" or ".xz" or ".iso" or ".cab" => DownloadCategory.Compressed,
            _ => DownloadCategory.Other
        };
    }

    public static DownloadCategory FromMime(string? mimeType)
    {
        if (string.IsNullOrWhiteSpace(mimeType))
        {
            return DownloadCategory.Other;
        }

        var mime = mimeType.Split(';')[0].Trim().ToLowerInvariant();
        if (mime.StartsWith("image/", StringComparison.Ordinal)) return DownloadCategory.Images;
        if (mime.StartsWith("audio/", StringComparison.Ordinal)) return DownloadCategory.Audio;
        if (mime.StartsWith("video/", StringComparison.Ordinal)) return DownloadCategory.Video;
        if (mime.Contains("android.package", StringComparison.Ordinal) || mime.Contains("executable", StringComparison.Ordinal)) return DownloadCategory.Apps;
        if (mime.StartsWith("text/", StringComparison.Ordinal) || mime.Contains("pdf", StringComparison.Ordinal) || mime.Contains("document", StringComparison.Ordinal) || mime.Contains("sheet", StringComparison.Ordinal) || mime.Contains("presentation", StringComparison.Ordinal)) return DownloadCategory.Documents;
        if (mime.Contains("zip", StringComparison.Ordinal) || mime.Contains("compressed", StringComparison.Ordinal) || mime.Contains("tar", StringComparison.Ordinal)) return DownloadCategory.Compressed;
        return DownloadCategory.Other;
    }

    public static string ResourceKey(DownloadCategory category) => category switch
    {
        DownloadCategory.Apps => "CategoryApps",
        DownloadCategory.Video => "CategoryVideo",
        DownloadCategory.Audio => "CategoryAudio",
        DownloadCategory.Images => "CategoryImages",
        DownloadCategory.Documents => "CategoryDocuments",
        DownloadCategory.Compressed => "CategoryCompressed",
        _ => "CategoryOther"
    };

    public static string IconAsset(DownloadCategory category) => category switch
    {
        DownloadCategory.Apps => "apps.png",
        DownloadCategory.Video => "video.png",
        DownloadCategory.Audio => "audio.png",
        DownloadCategory.Images => "image.png",
        DownloadCategory.Documents => "document.png",
        DownloadCategory.Compressed => "archive.png",
        _ => "other.png"
    };
}
