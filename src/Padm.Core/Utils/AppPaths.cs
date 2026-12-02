namespace Padm.Core.Utils;

public static class AppPaths
{
    public static string Root { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PADM");

    public static string SettingsFile => Path.Combine(Root, "settings.json");
    public static string DownloadsFile => Path.Combine(Root, "downloads.json");
    public static string BrowserFile => Path.Combine(Root, "browser.json");
    public static string WebViewDataFolder => Path.Combine(Root, "WebView2");
    public static string LogsFolder => Path.Combine(Root, "logs");

    public static string DefaultDownloadFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "PADM");

    public static void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(LogsFolder);
    }

    public static string PartialFolder(string destinationFolder) =>
        Path.Combine(destinationFolder, ".padm");

    public static string PartialFile(string destinationFolder, Guid id) =>
        Path.Combine(PartialFolder(destinationFolder), id.ToString("N") + ".part");
}
