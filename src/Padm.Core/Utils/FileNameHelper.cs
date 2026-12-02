using System.Text.RegularExpressions;

namespace Padm.Core.Utils;

public static class FileNameHelper
{
    private static readonly Regex ContentDispositionStar = new(
        @"filename\*\s*=\s*(?:UTF-8|utf-8)''([^;]+)", RegexOptions.Compiled);

    private static readonly Regex ContentDispositionPlain = new(
        "filename\\s*=\\s*\"?([^\";]+)\"?", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly HashSet<char> InvalidChars = new(Path.GetInvalidFileNameChars());

    public static string GetDefaultFileName(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return "download";
        }

        var name = Uri.UnescapeDataString(Path.GetFileName(uri.LocalPath));
        if (string.IsNullOrWhiteSpace(name))
        {
            name = uri.Host;
        }

        return Sanitize(name);
    }

    public static string Sanitize(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "download";
        }

        var cleaned = new string(name
            .Select(c => InvalidChars.Contains(c) || char.IsControl(c) ? '_' : c)
            .ToArray())
            .Trim()
            .TrimEnd('.', ' ');

        if (string.IsNullOrWhiteSpace(cleaned))
        {
            cleaned = "download";
        }

        if (cleaned.Length > 180)
        {
            var extension = Path.GetExtension(cleaned);
            var stem = Path.GetFileNameWithoutExtension(cleaned);
            var keep = Math.Max(1, 180 - extension.Length);
            cleaned = stem[..Math.Min(stem.Length, keep)] + extension;
        }

        return cleaned;
    }

    public static string? ParseContentDisposition(string? header)
    {
        if (string.IsNullOrWhiteSpace(header))
        {
            return null;
        }

        var star = ContentDispositionStar.Match(header);
        if (star.Success)
        {
            try
            {
                return Sanitize(Uri.UnescapeDataString(star.Groups[1].Value.Trim()));
            }
            catch
            {
                // fall through to the plain form
            }
        }

        var plain = ContentDispositionPlain.Match(header);
        return plain.Success ? Sanitize(plain.Groups[1].Value.Trim()) : null;
    }

    public static string EnsureExtension(string fileName, string? mimeType)
    {
        if (!string.IsNullOrWhiteSpace(Path.GetExtension(fileName)))
        {
            return fileName;
        }

        var extension = ExtensionForMime(mimeType);
        return extension is null ? fileName : fileName + extension;
    }

    public static string? ExtensionForMime(string? mimeType)
    {
        if (string.IsNullOrWhiteSpace(mimeType))
        {
            return null;
        }

        var mime = mimeType.Split(';')[0].Trim().ToLowerInvariant();
        return mime switch
        {
            "application/vnd.android.package-archive" => ".apk",
            "application/pdf" => ".pdf",
            "application/zip" => ".zip",
            "application/x-7z-compressed" => ".7z",
            "application/x-rar-compressed" => ".rar",
            "application/x-tar" => ".tar",
            "application/gzip" => ".gz",
            "application/msword" => ".doc",
            "application/vnd.openxmlformats-officedocument.wordprocessingml.document" => ".docx",
            "application/vnd.ms-excel" => ".xls",
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" => ".xlsx",
            "application/vnd.ms-powerpoint" => ".ppt",
            "application/vnd.openxmlformats-officedocument.presentationml.presentation" => ".pptx",
            "audio/mpeg" => ".mp3",
            "audio/flac" => ".flac",
            "audio/wav" => ".wav",
            "audio/ogg" => ".ogg",
            "video/mp4" => ".mp4",
            "video/webm" => ".webm",
            "video/x-matroska" => ".mkv",
            "image/jpeg" => ".jpg",
            "image/png" => ".png",
            "image/gif" => ".gif",
            "image/webp" => ".webp",
            "text/plain" => ".txt",
            "text/html" => ".html",
            _ => null
        };
    }

    public static string GetUniquePath(string folder, string fileName)
    {
        Directory.CreateDirectory(folder);
        var sanitized = Sanitize(fileName);
        var candidate = Path.Combine(folder, sanitized);
        if (!File.Exists(candidate) && !Directory.Exists(candidate))
        {
            return candidate;
        }

        var extension = Path.GetExtension(sanitized);
        var stem = Path.GetFileNameWithoutExtension(sanitized);
        for (var i = 1; i < 10_000; i++)
        {
            candidate = Path.Combine(folder, $"{stem} ({i}){extension}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        return Path.Combine(folder, $"{stem} ({Guid.NewGuid():N}){extension}");
    }
}
