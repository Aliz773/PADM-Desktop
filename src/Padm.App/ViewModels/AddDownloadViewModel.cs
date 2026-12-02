using CommunityToolkit.Mvvm.ComponentModel;
using Padm.App.Services;
using Padm.Core.Models;
using Padm.Core.Utils;

namespace Padm.App.ViewModels;

public sealed class AddDownloadViewModel : ObservableObject
{
    private string _url = string.Empty;
    private string _fileName = string.Empty;
    private string _folder;
    private int _threads;
    private int _speedLimitKbps;
    private bool _startNow = true;
    private string _validationMessage = string.Empty;

    public AddDownloadViewModel(string folder, int threads, int speedLimitKbps, string? initialUrl = null)
    {
        _folder = folder;
        _threads = Math.Clamp(threads, 1, 16);
        _speedLimitKbps = Math.Max(0, speedLimitKbps);
        _url = initialUrl ?? string.Empty;
    }

    public string Url
    {
        get => _url;
        set
        {
            if (SetProperty(ref _url, value))
            {
                ValidationMessage = string.Empty;
            }
        }
    }

    public string FileName
    {
        get => _fileName;
        set => SetProperty(ref _fileName, value);
    }

    public string Folder
    {
        get => _folder;
        set
        {
            if (SetProperty(ref _folder, value))
            {
                ValidationMessage = string.Empty;
            }
        }
    }

    public int Threads
    {
        get => _threads;
        set => SetProperty(ref _threads, Math.Clamp(value, 1, 16));
    }

    public int SpeedLimitKbps
    {
        get => _speedLimitKbps;
        set => SetProperty(ref _speedLimitKbps, Math.Max(0, value));
    }

    public bool StartNow
    {
        get => _startNow;
        set => SetProperty(ref _startNow, value);
    }

    public string ValidationMessage
    {
        get => _validationMessage;
        private set
        {
            if (SetProperty(ref _validationMessage, value))
            {
                OnPropertyChanged(nameof(HasValidationError));
            }
        }
    }

    public bool HasValidationError => !string.IsNullOrWhiteSpace(ValidationMessage);

    public bool TryBuild(out AddDownloadRequest? request)
    {
        request = null;

        var url = (Url ?? string.Empty).Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            if (!url.Contains(' ', StringComparison.Ordinal) &&
                url.Contains('.', StringComparison.Ordinal) &&
                !url.StartsWith('.') &&
                !url.EndsWith('.'))
            {
                url = "https://" + url;
            }
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            ValidationMessage = LocalizationService.Get("InvalidUrl", "Enter a valid http or https link.");
            return false;
        }

        var folder = (Folder ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(folder))
        {
            ValidationMessage = LocalizationService.Get("FolderRequired", "Choose a destination folder.");
            return false;
        }

        string? fileName = null;
        if (!string.IsNullOrWhiteSpace(FileName))
        {
            fileName = FileNameHelper.Sanitize(FileName.Trim());
        }

        request = new AddDownloadRequest
        {
            Url = uri.AbsoluteUri,
            FileName = fileName,
            Folder = folder,
            Threads = Math.Clamp(Threads, 1, 16),
            SpeedLimitKbps = Math.Max(0, SpeedLimitKbps),
            StartNow = StartNow
        };

        return true;
    }
}
