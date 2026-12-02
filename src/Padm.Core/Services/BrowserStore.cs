using Padm.Core.Models;
using Padm.Core.Utils;

namespace Padm.Core.Services;

public sealed class BrowserStore
{
    public BrowserData Load()
    {
        var data = JsonFile.Load(AppPaths.BrowserFile, () => new BrowserData());
        data.Bookmarks ??= new List<BookmarkEntry>();
        data.History ??= new List<HistoryEntry>();
        data.Tabs ??= new List<BrowserTabState>();

        if (data.History.Count > 800)
        {
            data.History = data.History
                .OrderByDescending(h => h.VisitedAt)
                .Take(800)
                .ToList();
        }

        return data;
    }

    public void Save(BrowserData data)
    {
        try
        {
            if (data.History.Count > 800)
            {
                data.History = data.History
                    .OrderByDescending(h => h.VisitedAt)
                    .Take(800)
                    .ToList();
            }

            JsonFile.Save(AppPaths.BrowserFile, data);
        }
        catch
        {
            // ignored
        }
    }
}
