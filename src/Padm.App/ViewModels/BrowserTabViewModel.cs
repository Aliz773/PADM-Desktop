using CommunityToolkit.Mvvm.ComponentModel;
using Padm.App.Services;
using Padm.Core.Utils;

namespace Padm.App.ViewModels;

public sealed class BrowserTabViewModel : ObservableObject
{
    private string _title = string.Empty;
    private string _url = string.Empty;
    private string _addressText = string.Empty;
    private bool _isLoading;
    private bool _canGoBack;
    private bool _canGoForward;
    private bool _isSecure;
    private bool _shieldsEnabled = true;
    private int _blockedCount;
    private bool _hasError;
    private string _errorMessage = string.Empty;
    private bool _isBookmarked;

    public event EventHandler<string>? NavigateRequested;
    public event EventHandler? BackRequested;
    public event EventHandler? ForwardRequested;
    public event EventHandler? ReloadRequested;
    public event EventHandler? HomeRequested;
    public event EventHandler? ShieldsChanged;

    public string Title
    {
        get => _title;
        set
        {
            if (SetProperty(ref _title, value))
            {
                OnPropertyChanged(nameof(DisplayTitle));
            }
        }
    }

    public string Url
    {
        get => _url;
        set
        {
            if (SetProperty(ref _url, value))
            {
                OnPropertyChanged(nameof(DisplayTitle));
                OnPropertyChanged(nameof(Host));
                OnPropertyChanged(nameof(IsStartPage));
                OnPropertyChanged(nameof(IsSecure));
                OnPropertyChanged(nameof(SecurityGlyph));
            }
        }
    }

    public string AddressText
    {
        get => _addressText;
        set => SetProperty(ref _addressText, value);
    }

    public bool IsLoading
    {
        get => _isLoading;
        set => SetProperty(ref _isLoading, value);
    }

    public bool CanGoBack
    {
        get => _canGoBack;
        set => SetProperty(ref _canGoBack, value);
    }

    public bool CanGoForward
    {
        get => _canGoForward;
        set => SetProperty(ref _canGoForward, value);
    }

    public bool IsSecure
    {
        get => _isSecure;
        set
        {
            if (SetProperty(ref _isSecure, value))
            {
                OnPropertyChanged(nameof(SecurityGlyph));
            }
        }
    }

    public bool ShieldsEnabled
    {
        get => _shieldsEnabled;
        set
        {
            if (SetProperty(ref _shieldsEnabled, value))
            {
                ShieldsChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public int BlockedCount
    {
        get => _blockedCount;
        set => SetProperty(ref _blockedCount, value);
    }

    public bool HasError
    {
        get => _hasError;
        set => SetProperty(ref _hasError, value);
    }

    public string ErrorMessage
    {
        get => _errorMessage;
        set => SetProperty(ref _errorMessage, value);
    }

    public bool IsBookmarked
    {
        get => _isBookmarked;
        set => SetProperty(ref _isBookmarked, value);
    }

    public string DisplayTitle => !string.IsNullOrWhiteSpace(Title)
        ? Title
        : IsStartPage
            ? LocalizationService.Get("NewTab", "New tab")
            : Host;

    public string Host => UrlHelper.DisplayHost(Url);

    public bool IsStartPage => string.IsNullOrWhiteSpace(Url);

    public string SecurityGlyph => IsSecure ? "\uE72E" : "\uE774";

    public void SetShieldsSilently(bool enabled)
    {
        if (_shieldsEnabled == enabled)
        {
            return;
        }

        _shieldsEnabled = enabled;
        OnPropertyChanged(nameof(ShieldsEnabled));
    }

    public void RefreshLocalizedText() => OnPropertyChanged(nameof(DisplayTitle));

    public void Navigate(string url)
    {
        AddressText = url;
        NavigateRequested?.Invoke(this, url);
    }

    public void RequestBack() => BackRequested?.Invoke(this, EventArgs.Empty);

    public void RequestForward() => ForwardRequested?.Invoke(this, EventArgs.Empty);

    public void RequestReload() => ReloadRequested?.Invoke(this, EventArgs.Empty);

    public void RequestHome() => HomeRequested?.Invoke(this, EventArgs.Empty);

    public void NotifyNavigationStarting(string? url)
    {
        HasError = false;
        ErrorMessage = string.Empty;
        IsLoading = true;

        if (!string.IsNullOrWhiteSpace(url) &&
            (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
             url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
             url.StartsWith("file://", StringComparison.OrdinalIgnoreCase)))
        {
            Url = url;
            AddressText = url;
            IsSecure = url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        }
    }

    public void NotifyNavigationCompleted(bool success, string? error)
    {
        IsLoading = false;
        if (!success)
        {
            HasError = true;
            ErrorMessage = string.IsNullOrWhiteSpace(error)
                ? LocalizationService.Get("WebViewError", "The page could not be loaded.")
                : error;
        }
    }

    public void NotifyTitleChanged(string? title)
    {
        if (!string.IsNullOrWhiteSpace(title))
        {
            Title = title.Trim();
        }
    }

    public void NotifyHistoryChanged(bool canGoBack, bool canGoForward)
    {
        CanGoBack = canGoBack;
        CanGoForward = canGoForward;
    }

    public void IncrementBlocked() => BlockedCount++;

    public void ResetBlocked()
    {
        if (_blockedCount != 0)
        {
            BlockedCount = 0;
        }
    }
}
