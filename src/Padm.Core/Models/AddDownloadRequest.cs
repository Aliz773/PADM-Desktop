namespace Padm.Core.Models;

public sealed class AddDownloadRequest
{
    public required string Url { get; init; }

    /// <summary>Optional explicit filename. When empty the server-provided name is used.</summary>
    public string? FileName { get; init; }

    public string? Folder { get; init; }

    public int? Threads { get; init; }

    public int? SpeedLimitKbps { get; init; }

    public bool StartNow { get; init; } = true;

    public Dictionary<string, string>? Headers { get; init; }
}
