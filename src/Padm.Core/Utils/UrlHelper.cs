namespace Padm.Core.Utils;

public static class UrlHelper
{
    public static bool LooksLikeUrl(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        var value = input.Trim();
        if (value.Contains(' ', StringComparison.Ordinal))
        {
            return false;
        }

        if (Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            return true;
        }

        return value.Contains('.', StringComparison.Ordinal) &&
               !value.StartsWith('.') &&
               !value.EndsWith('.');
    }

    public static string NormalizeAddress(string? input, string searchEngine)
    {
        var value = (input ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(value))
        {
            return HomeUrl(searchEngine);
        }

        if (Uri.TryCreate(value, UriKind.Absolute, out var absolute) &&
            (absolute.Scheme == Uri.UriSchemeHttp || absolute.Scheme == Uri.UriSchemeHttps ||
             absolute.Scheme == Uri.UriSchemeFile || absolute.Scheme == "edge"))
        {
            return absolute.ToString();
        }

        if (!value.Contains(' ', StringComparison.Ordinal) &&
            value.Contains('.', StringComparison.Ordinal) &&
            !value.StartsWith('.') &&
            !value.EndsWith('.'))
        {
            return "https://" + value;
        }

        var query = Uri.EscapeDataString(value);
        return searchEngine switch
        {
            "Bing" => "https://www.bing.com/search?q=" + query,
            "DuckDuckGo" => "https://duckduckgo.com/?q=" + query,
            _ => "https://www.google.com/search?q=" + query
        };
    }

    public static string HomeUrl(string searchEngine) => searchEngine switch
    {
        "Bing" => "https://www.bing.com",
        "DuckDuckGo" => "https://duckduckgo.com",
        _ => "https://www.google.com"
    };

    public static string HostOf(string? url)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : string.Empty;
    }

    public static string DisplayHost(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return string.Empty;
        }

        return uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port}";
    }

    public static bool IsHttp(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}
