using System.Text.Json.Serialization;

namespace Padm.Core.Models;

public sealed class DownloadSegment
{
    public int Index { get; set; }

    /// <summary>Inclusive start offset.</summary>
    public long Start { get; set; }

    /// <summary>Inclusive end offset, or -1 when the remote size is unknown.</summary>
    public long End { get; set; } = -1;

    /// <summary>Number of bytes already written for this segment.</summary>
    public long Downloaded { get; set; }

    [JsonIgnore]
    public long Length => End >= Start ? End - Start + 1 : -1;

    [JsonIgnore]
    public long NextOffset => Start + Downloaded;

    [JsonIgnore]
    public bool IsComplete => End >= Start && Downloaded >= Length;
}
