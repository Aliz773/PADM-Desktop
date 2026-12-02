namespace Padm.Core.Models;

public sealed class BookmarkEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
}

public sealed class HistoryEntry
{
    public string Title { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public DateTimeOffset VisitedAt { get; set; } = DateTimeOffset.Now;
}

public sealed class BrowserTabState
{
    public string Url { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
}

public sealed class BrowserData
{
    public List<BookmarkEntry> Bookmarks { get; set; } = new();
    public List<HistoryEntry> History { get; set; } = new();
    public List<BrowserTabState> Tabs { get; set; } = new();
    public int ActiveTabIndex { get; set; }
}
