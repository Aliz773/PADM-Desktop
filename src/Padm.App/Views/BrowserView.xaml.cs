using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Padm.App.Services;
using Padm.App.ViewModels;
using Padm.Core.Models;
using Padm.Core.Utils;

namespace Padm.App.Views;

public partial class BrowserView : UserControl
{
    private readonly Dictionary<BrowserTabViewModel, WebView2> _webViews = new();
    private readonly HashSet<BrowserTabViewModel> _initializingTabs = new();
    private BrowserViewModel? _viewModel;
    private CoreWebView2Environment? _environment;
    private bool _environmentReady;
    private bool _environmentStarting;
    private bool _disposed;
    private bool _themeHooked;

    public BrowserView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _disposed = false;
        HookTheme();
        if (IsVisible)
        {
            await InitializeAsync();
            await ShowSelectedTabAsync();
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        UnhookTheme();
        _disposed = true;
        DisposeWebViews();
    }

    private async void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible)
        {
            await InitializeAsync();
            await ShowSelectedTabAsync();
        }
    }

    private void HookTheme()
    {
        if (_themeHooked || Application.Current is not App app)
        {
            return;
        }

        _themeHooked = true;
        app.Theme.ThemeChanged += OnThemeChanged;
    }

    private void UnhookTheme()
    {
        if (!_themeHooked || Application.Current is not App app)
        {
            return;
        }

        _themeHooked = false;
        app.Theme.ThemeChanged -= OnThemeChanged;
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        var dark = Application.Current is App app && app.Theme.IsDark;
        var background = dark
            ? System.Drawing.Color.FromArgb(255, 27, 27, 27)
            : System.Drawing.Color.FromArgb(255, 243, 243, 243);

        foreach (var pair in _webViews)
        {
            pair.Value.DefaultBackgroundColor = background;
            if (pair.Value.CoreWebView2 is { } core)
            {
                try
                {
                    core.Profile.PreferredColorScheme = dark
                        ? CoreWebView2PreferredColorScheme.Dark
                        : CoreWebView2PreferredColorScheme.Light;
                }
                catch
                {
                    // Older runtimes may not support the preference.
                }

                if (string.IsNullOrWhiteSpace(pair.Key.Url))
                {
                    NavigateStartPage(pair.Key, pair.Value);
                }
            }
        }
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (ReferenceEquals(e.NewValue, _viewModel))
        {
            return;
        }

        DetachViewModel();
        _viewModel = e.NewValue as BrowserViewModel;
        AttachViewModel();
    }

    private void AttachViewModel()
    {
        if (_viewModel is null)
        {
            return;
        }

        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.ClearBrowsingDataRequested += OnClearBrowsingDataRequested;
        _viewModel.FocusAddressRequested += OnFocusAddressRequested;
        _viewModel.Tabs.CollectionChanged += OnTabsChanged;

        foreach (var tab in _viewModel.Tabs)
        {
            AttachTab(tab);
        }
    }

    private void DetachViewModel()
    {
        if (_viewModel is null)
        {
            return;
        }

        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.ClearBrowsingDataRequested -= OnClearBrowsingDataRequested;
        _viewModel.FocusAddressRequested -= OnFocusAddressRequested;
        _viewModel.Tabs.CollectionChanged -= OnTabsChanged;

        foreach (var tab in _viewModel.Tabs)
        {
            DetachTab(tab);
        }

        DisposeWebViews();
        _viewModel = null;
    }

    private void AttachTab(BrowserTabViewModel tab)
    {
        tab.NavigateRequested += OnTabNavigateRequested;
        tab.BackRequested += OnTabBackRequested;
        tab.ForwardRequested += OnTabForwardRequested;
        tab.ReloadRequested += OnTabReloadRequested;
        tab.HomeRequested += OnTabHomeRequested;
    }

    private void DetachTab(BrowserTabViewModel tab)
    {
        tab.NavigateRequested -= OnTabNavigateRequested;
        tab.BackRequested -= OnTabBackRequested;
        tab.ForwardRequested -= OnTabForwardRequested;
        tab.ReloadRequested -= OnTabReloadRequested;
        tab.HomeRequested -= OnTabHomeRequested;
    }

    private void OnTabsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
        {
            foreach (BrowserTabViewModel tab in e.OldItems)
            {
                DetachTab(tab);
                if (_webViews.Remove(tab, out var webView))
                {
                    WebViewHost.Children.Remove(webView);
                    try
                    {
                        webView.Dispose();
                    }
                    catch
                    {
                        // ignored
                    }
                }
            }
        }

        if (e.NewItems is not null)
        {
            foreach (BrowserTabViewModel tab in e.NewItems)
            {
                AttachTab(tab);
            }
        }
    }

    private async void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BrowserViewModel.SelectedTab))
        {
            await ShowSelectedTabAsync();
        }
    }

    private async Task InitializeAsync()
    {
        if (_environmentReady || _environmentStarting || _disposed)
        {
            return;
        }

        _environmentStarting = true;
        try
        {
            Directory.CreateDirectory(AppPaths.WebViewDataFolder);

            var options = new CoreWebView2EnvironmentOptions
            {
                AdditionalBrowserArguments = "--disable-features=msWebOOUI,msPdfOOUI"
            };

            _environment = await CoreWebView2Environment.CreateAsync(
                browserExecutableFolder: null,
                userDataFolder: AppPaths.WebViewDataFolder,
                options: options);

            _environmentReady = true;
        }
        catch (WebView2RuntimeNotFoundException)
        {
            if (_viewModel is not null)
            {
                _viewModel.IsWebViewUnavailable = true;
                _viewModel.WebViewError = LocalizationService.Get(
                    "WebViewMissingBody",
                    "PADM needs the Microsoft Edge WebView2 Runtime.");
            }
        }
        catch (Exception ex)
        {
            if (_viewModel is not null)
            {
                _viewModel.IsWebViewUnavailable = true;
                _viewModel.WebViewError = ex.Message;
            }
        }
        finally
        {
            _environmentStarting = false;
        }

        if (_environmentReady)
        {
            await ShowSelectedTabAsync();
        }
    }

    private async Task ShowSelectedTabAsync()
    {
        var tab = _viewModel?.SelectedTab;
        if (tab is null)
        {
            foreach (var control in _webViews.Values)
            {
                control.Visibility = Visibility.Collapsed;
            }

            return;
        }

        if (_webViews.TryGetValue(tab, out var existing))
        {
            foreach (var pair in _webViews)
            {
                pair.Value.Visibility = ReferenceEquals(pair.Key, tab)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            }

            return;
        }

        if (!_environmentReady || _environment is null || _initializingTabs.Contains(tab))
        {
            return;
        }

        _initializingTabs.Add(tab);
        WebView2? webViewControl = null;
        try
        {
            webViewControl = new WebView2
            {
                Visibility = Visibility.Visible,
                DefaultBackgroundColor = Application.Current is App app && app.Theme.IsDark
                    ? System.Drawing.Color.FromArgb(255, 27, 27, 27)
                    : System.Drawing.Color.FromArgb(255, 243, 243, 243)
            };

            _webViews[tab] = webViewControl;
            WebViewHost.Children.Add(webViewControl);
            await webViewControl.EnsureCoreWebView2Async(_environment);

            if (_disposed || !_webViews.ContainsKey(tab) || webViewControl.CoreWebView2 is null)
            {
                return;
            }

            ConfigureTab(tab, webViewControl);

            if (string.IsNullOrWhiteSpace(tab.Url))
            {
                NavigateStartPage(tab, webViewControl);
            }
            else
            {
                webViewControl.CoreWebView2.Navigate(tab.Url);
            }

            foreach (var pair in _webViews)
            {
                pair.Value.Visibility = ReferenceEquals(pair.Key, tab)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            }
        }
        catch (Exception ex)
        {
            if (webViewControl is not null)
            {
                WebViewHost.Children.Remove(webViewControl);
                _webViews.Remove(tab);
                try
                {
                    webViewControl.Dispose();
                }
                catch
                {
                    // ignored
                }
            }

            _viewModel?.ShowStatus(ex.Message);
        }
        finally
        {
            _initializingTabs.Remove(tab);
        }
    }

    private void ConfigureTab(BrowserTabViewModel tab, WebView2 webView)
    {
        var core = webView.CoreWebView2;
        var settings = core.Settings;

        settings.AreDevToolsEnabled = false;
        settings.AreDefaultContextMenusEnabled = true;
        settings.IsStatusBarEnabled = false;
        settings.IsZoomControlEnabled = true;
        settings.AreBrowserAcceleratorKeysEnabled = true;
        settings.IsPasswordAutosaveEnabled = true;
        settings.IsGeneralAutofillEnabled = true;
        settings.IsSwipeNavigationEnabled = false;

        try
        {
            core.Profile.PreferredColorScheme = Application.Current is App app && app.Theme.IsDark
                ? CoreWebView2PreferredColorScheme.Dark
                : CoreWebView2PreferredColorScheme.Light;
        }
        catch
        {
            // ignored
        }

        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);

        core.WebResourceRequested += (_, e) => OnWebResourceRequested(tab, webView, e);
        core.NavigationStarting += (_, e) =>
        {
            tab.ResetBlocked();
            tab.NotifyNavigationStarting(e.Uri);
        };
        core.NavigationCompleted += (_, e) => OnNavigationCompleted(tab, webView, e);
        core.SourceChanged += (_, e) =>
        {
            if (e.IsNewDocument)
            {
                OnSourceChanged(tab, webView);
            }
        };
        core.DocumentTitleChanged += (_, _) =>
        {
            tab.NotifyTitleChanged(core.DocumentTitle);
            if (UrlHelper.IsHttp(core.Source))
            {
                _viewModel?.AddHistory(core.Source, core.DocumentTitle);
            }
        };
        core.HistoryChanged += (_, _) => tab.NotifyHistoryChanged(core.CanGoBack, core.CanGoForward);
        core.NewWindowRequested += (_, e) => OnNewWindowRequested(tab, e);
        core.DownloadStarting += (_, e) => OnDownloadStarting(e);
        core.WebMessageReceived += (_, e) => OnWebMessageReceived(webView, e);
    }

    private void OnWebResourceRequested(
        BrowserTabViewModel tab,
        WebView2 webView,
        CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (_viewModel is null || _environment is null)
        {
            return;
        }

        var isDocument = e.ResourceContext == CoreWebView2WebResourceContext.Document;
        if (!_viewModel.ShouldBlockRequest(e.Request.Uri, webView.Source?.ToString(), isDocument))
        {
            return;
        }
        tab.IncrementBlocked();

        try
        {
            e.Response = _environment.CreateWebResourceResponse(
                new MemoryStream(Array.Empty<byte>()),
                403,
                "Blocked by PADM Shields",
                "Content-Type: text/plain");
        }
        catch
        {
            // A failed block still lets the request continue.
        }
    }

    private void OnSourceChanged(BrowserTabViewModel tab, WebView2 webView)
    {
        var url = webView.Source?.ToString() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(url) ||
            url.StartsWith("about:", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith("edge:", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        tab.Url = url;
        tab.AddressText = url;
        tab.IsSecure = url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        tab.SetShieldsSilently(_viewModel?.IsSiteShieldEnabled(url) ?? true);
    }

    private void OnNavigationCompleted(
        BrowserTabViewModel tab,
        WebView2 webView,
        CoreWebView2NavigationCompletedEventArgs e)
    {
        tab.NotifyNavigationCompleted(
            e.IsSuccess,
            e.IsSuccess ? null : e.WebErrorStatus.ToString());

        if (e.IsSuccess)
        {
            var url = webView.Source?.ToString() ?? string.Empty;
            if (UrlHelper.IsHttp(url))
            {
                _viewModel?.AddHistory(
                    url,
                    string.IsNullOrWhiteSpace(tab.Title) ? url : tab.Title);
            }
        }
    }

    private void OnNewWindowRequested(BrowserTabViewModel tab, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;

        if (e.IsUserInitiated && UrlHelper.IsHttp(e.Uri))
        {
            _viewModel?.AddTab(e.Uri, null, select: true);
            return;
        }

        tab.IncrementBlocked();
    }

    private void OnDownloadStarting(CoreWebView2DownloadStartingEventArgs e)
    {
        var uri = e.DownloadOperation.Uri;
        if (!UrlHelper.IsHttp(uri))
        {
            return;
        }

        var suggestedName = string.IsNullOrWhiteSpace(e.ResultFilePath)
            ? null
            : Path.GetFileName(e.ResultFilePath);

        e.Cancel = true;

        _viewModel?.RequestDownload(
            uri,
            string.IsNullOrWhiteSpace(suggestedName) ? null : suggestedName,
            headers: null);
    }

    private void OnWebMessageReceived(WebView2 webView, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        try
        {
            using var document = JsonDocument.Parse(e.WebMessageAsJson);
            var root = document.RootElement;
            if (!root.TryGetProperty("type", out var typeElement))
            {
                return;
            }

            var type = typeElement.GetString();
            if (string.Equals(type, "search", StringComparison.OrdinalIgnoreCase) &&
                root.TryGetProperty("query", out var queryElement))
            {
                var query = queryElement.GetString();
                if (!string.IsNullOrWhiteSpace(query))
                {
                    Navigate(webView, _viewModel.NormalizeAddress(query));
                }
            }
            else if (string.Equals(type, "open", StringComparison.OrdinalIgnoreCase) &&
                     root.TryGetProperty("url", out var urlElement))
            {
                var url = urlElement.GetString();
                if (UrlHelper.IsHttp(url))
                {
                    Navigate(webView, url!);
                }
            }
        }
        catch
        {
            // Ignore malformed page messages.
        }
    }

    private void OnTabNavigateRequested(object? sender, string url)
    {
        if (sender is not BrowserTabViewModel tab)
        {
            return;
        }

        if (_webViews.TryGetValue(tab, out var webView) && webView.CoreWebView2 is not null)
        {
            Navigate(webView, url);
            return;
        }

        tab.Url = url;
        _ = ShowSelectedTabAsync();
    }

    private void OnTabBackRequested(object? sender, EventArgs e)
    {
        if (sender is BrowserTabViewModel tab &&
            _webViews.TryGetValue(tab, out var webView) &&
            webView.CoreWebView2 is { CanGoBack: true } core)
        {
            core.GoBack();
        }
    }

    private void OnTabForwardRequested(object? sender, EventArgs e)
    {
        if (sender is BrowserTabViewModel tab &&
            _webViews.TryGetValue(tab, out var webView) &&
            webView.CoreWebView2 is { CanGoForward: true } core)
        {
            core.GoForward();
        }
    }

    private void OnTabReloadRequested(object? sender, EventArgs e)
    {
        if (sender is not BrowserTabViewModel tab ||
            !_webViews.TryGetValue(tab, out var webView) ||
            webView.CoreWebView2 is not { } core)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(tab.Url))
        {
            NavigateStartPage(tab, webView);
        }
        else
        {
            core.Reload();
        }
    }

    private void OnTabHomeRequested(object? sender, EventArgs e)
    {
        if (sender is not BrowserTabViewModel tab)
        {
            return;
        }

        if (_webViews.TryGetValue(tab, out var webView) && webView.CoreWebView2 is not null)
        {
            NavigateStartPage(tab, webView);
            return;
        }

        tab.Url = string.Empty;
        tab.AddressText = string.Empty;
        _ = ShowSelectedTabAsync();
    }

    private void Navigate(WebView2 webView, string url)
    {
        if (webView.CoreWebView2 is null)
        {
            return;
        }

        webView.CoreWebView2.Navigate(url);
    }

    private void NavigateStartPage(BrowserTabViewModel tab, WebView2 webView)
    {
        if (webView.CoreWebView2 is null)
        {
            return;
        }

        tab.Url = string.Empty;
        tab.AddressText = string.Empty;
        tab.IsSecure = false;
        tab.HasError = false;
        tab.ErrorMessage = string.Empty;

        webView.CoreWebView2.NavigateToString(BuildStartPageHtml());
    }

    private string BuildStartPageHtml()
    {
        var rtl = Application.Current is App app && app.Localization.IsRtl;
        var title = LocalizationService.Get("NewTab", "New tab");
        var tagline = LocalizationService.Get("AppTagline", "Download Manager");
        var placeholder = LocalizationService.Get("AddressPlaceholder", "Search or enter an address");
        var search = LocalizationService.Get("CommonSearch", "Search");
        var hint = LocalizationService.Get("StartPageHint", "Search the web or open one of your bookmarks");

        var links = new StringBuilder();
        if (_viewModel is not null)
        {
            foreach (var bookmark in _viewModel.Bookmarks.Take(8))
            {
                var bookmarkTitle = string.IsNullOrWhiteSpace(bookmark.Title) ? bookmark.Url : bookmark.Title;
                var initial = bookmarkTitle.Trim().Length > 0
                    ? bookmarkTitle.Trim()[..1].ToUpperInvariant()
                    : "â€¢";

                links.Append(
                    $"<div class=\"link\" data-url=\"{WebUtility.HtmlEncode(bookmark.Url)}\">" +
                    $"<div class=\"fav\">{WebUtility.HtmlEncode(initial)}</div>" +
                    "<div class=\"meta\">" +
                    $"<div class=\"t\">{WebUtility.HtmlEncode(bookmarkTitle)}</div>" +
                    $"<div class=\"u\">{WebUtility.HtmlEncode(UrlHelper.DisplayHost(bookmark.Url))}</div>" +
                    "</div></div>");
            }
        }

        links.Append(
            "<div class=\"link\" data-url=\"https://github.com/Aliz773/PADM-Desktop\">" +
            "<div class=\"fav\">GH</div><div class=\"meta\">" +
            "<div class=\"t\">GitHub</div><div class=\"u\">github.com</div></div></div>");
        links.Append(
            "<div class=\"link\" data-url=\"https://t.me/TS_PETROS313\">" +
            "<div class=\"fav\">TG</div><div class=\"meta\">" +
            "<div class=\"t\">Telegram</div><div class=\"u\">t.me</div></div></div>");

        var html = """
<!doctype html>
<html lang="en" dir="__DIR__">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>__TITLE__</title>
<style>
:root { color-scheme: light dark; --bg:#f3f3f3; --card:#ffffff; --stroke:#e2e2e2; --text:#1a1a1a; --muted:#6b6b6b; --chip:#f0f0f3; --hover:#f7f7fa; --accent:#2563eb; }
@media (prefers-color-scheme: dark) { :root { --bg:#1b1b1b; --card:#232323; --stroke:#333333; --text:#f5f5f5; --muted:#a0a0a0; --chip:#2c2c2c; --hover:#2a2a2a; --accent:#6ba0ff; } }
* { box-sizing:border-box; }
body { margin:0; min-height:100vh; display:flex; align-items:center; justify-content:center; background:var(--bg); color:var(--text); font-family:'Segoe UI',system-ui,-apple-system,sans-serif; }
.wrap { width:min(760px,88vw); padding:40px 0 56px; text-align:center; }
.logo { width:74px; height:74px; margin:0 auto 18px; border-radius:19px; background:linear-gradient(135deg,#8b5cf6,#3b82f6); display:flex; align-items:center; justify-content:center; color:#fff; font-size:36px; font-weight:700; box-shadow:0 18px 44px rgba(59,130,246,.28); }
h1 { margin:0; font-size:30px; letter-spacing:.6px; }
.tag { margin-top:6px; font-size:13px; color:var(--muted); }
form { margin-top:30px; display:flex; gap:6px; padding:5px; background:var(--card); border:1px solid var(--stroke); border-radius:13px; box-shadow:0 10px 34px rgba(0,0,0,.10); }
input { flex:1; min-width:0; border:0; outline:0; background:transparent; color:var(--text); font-size:15px; padding:12px 14px; }
button { border:0; border-radius:9px; background:linear-gradient(135deg,#8b5cf6,#3b82f6); color:#fff; font-size:13.5px; font-weight:600; padding:0 22px; cursor:pointer; }
button:hover { filter:brightness(1.09); }
.links { margin-top:32px; display:grid; grid-template-columns:repeat(auto-fill,minmax(180px,1fr)); gap:10px; text-align:__ALIGN__; }
.link { display:flex; align-items:center; gap:10px; padding:11px 12px; background:var(--card); border:1px solid var(--stroke); border-radius:10px; cursor:pointer; transition:background .12s ease, transform .12s ease; }
.link:hover { background:var(--hover); transform:translateY(-1px); }
.fav { width:30px; height:30px; flex:none; border-radius:8px; background:var(--chip); color:var(--accent); display:flex; align-items:center; justify-content:center; font-size:12px; font-weight:700; }
.meta { min-width:0; }
.t { font-size:12.5px; overflow:hidden; text-overflow:ellipsis; white-space:nowrap; }
.u { margin-top:2px; font-size:10.5px; color:var(--muted); overflow:hidden; text-overflow:ellipsis; white-space:nowrap; }
.hint { margin-top:22px; font-size:11.5px; color:var(--muted); }
</style>
</head>
<body>
<div class="wrap">
<div class="logo">P</div>
<h1>PADM</h1>
<div class="tag">__TAGLINE__</div>
<form id="f"><input id="q" placeholder="__PLACEHOLDER__" autocomplete="off" autofocus><button type="submit">__SEARCH__</button></form>
<div class="links">__LINKS__</div>
<div class="hint">__HINT__</div>
</div>
<script>
const post = (message) => window.chrome && window.chrome.webview && window.chrome.webview.postMessage(message);
document.getElementById('f').addEventListener('submit', (event) => {
  event.preventDefault();
  const value = document.getElementById('q').value.trim();
  if (value) { post({ type: 'search', query: value }); }
});
document.querySelectorAll('.link').forEach((element) => {
  element.addEventListener('click', () => post({ type: 'open', url: element.dataset.url }));
});
</script>
</body>
</html>
""";

        return html
            .Replace("__DIR__", rtl ? "rtl" : "ltr")
            .Replace("__ALIGN__", rtl ? "right" : "left")
            .Replace("__TITLE__", WebUtility.HtmlEncode(title))
            .Replace("__TAGLINE__", WebUtility.HtmlEncode(tagline))
            .Replace("__PLACEHOLDER__", WebUtility.HtmlEncode(placeholder))
            .Replace("__SEARCH__", WebUtility.HtmlEncode(search))
            .Replace("__HINT__", WebUtility.HtmlEncode(hint))
            .Replace("__LINKS__", links.ToString());
    }

    private async void OnClearBrowsingDataRequested(object? sender, EventArgs e)
    {
        try
        {
            foreach (var webView in _webViews.Values)
            {
                if (webView.CoreWebView2 is { } core)
                {
                    await core.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.AllProfile);
                    break;
                }
            }

            _viewModel?.OnBrowsingDataCleared();
        }
        catch (Exception ex)
        {
            _viewModel?.ShowStatus(ex.Message);
        }
    }

    private void OnFocusAddressRequested(object? sender, EventArgs e)
    {
        AddressBox.Focus();
        AddressBox.SelectAll();
    }

    private void Shields_Click(object sender, RoutedEventArgs e)
    {
        MenuPopup.IsOpen = false;
        ShieldsPopup.IsOpen = true;
    }

    private void Menu_Click(object sender, RoutedEventArgs e)
    {
        ShieldsPopup.IsOpen = false;
        MenuPopup.IsOpen = true;
    }

    private void MenuAction_Click(object sender, RoutedEventArgs e)
    {
        MenuPopup.IsOpen = false;
        ShieldsPopup.IsOpen = false;
    }

    private void LibraryList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ListBox list || _viewModel is null)
        {
            return;
        }

        switch (list.SelectedItem)
        {
            case BookmarkEntry bookmark:
                _viewModel.OpenBookmarkCommand.Execute(bookmark);
                break;

            case HistoryEntry entry:
                _viewModel.OpenHistoryCommand.Execute(entry);
                break;
        }
    }

    private void InstallWebView_Click(object sender, RoutedEventArgs e)
    {
        if (Application.Current is App app)
        {
            app.Shell.OpenUrl("https://go.microsoft.com/fwlink/p/?LinkId=2124703");
        }
    }

    private void DisposeWebViews()
    {
        foreach (var webView in _webViews.Values)
        {
            WebViewHost.Children.Remove(webView);
            try
            {
                webView.Dispose();
            }
            catch
            {
                // ignored
            }
        }

        _webViews.Clear();
    }
}
