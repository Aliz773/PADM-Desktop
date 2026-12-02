using System.Reflection;
using Padm.Core.Models;

namespace Padm.Core.Services;

/// <summary>
/// Host-based ad/tracker blocker with a first-party exemption and per-site shields.
/// </summary>
public sealed class AdBlocker
{
    private static readonly string[] MultiPartSuffixes =
    {
        "co.uk", "org.uk", "ac.uk", "gov.uk", "com.au", "net.au", "org.au",
        "co.jp", "ne.jp", "or.jp", "com.br", "com.tr", "com.cn", "com.hk",
        "co.in", "co.nz", "co.za", "com.mx", "com.ar", "com.sg", "com.my",
        "co.kr", "com.tw", "com.pl", "com.ru", "com.ua"
    };

    private readonly AppSettings _settings;
    private readonly HashSet<string> _blockedHosts;

    public AdBlocker(AppSettings settings)
    {
        _settings = settings;
        _blockedHosts = LoadBlocklist();
    }

    public bool IsEnabled => _settings.AdBlockEnabled;

    public bool IsSiteEnabled(string host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return true;
        }

        host = host.ToLowerInvariant();
        if (_settings.SiteShields.TryGetValue(host, out var enabled))
        {
            return enabled;
        }

        var root = RegistrableDomain(host);
        if (!string.Equals(root, host, StringComparison.OrdinalIgnoreCase) &&
            _settings.SiteShields.TryGetValue(root, out enabled))
        {
            return enabled;
        }

        return true;
    }

    public bool SetSiteEnabled(string host, bool enabled)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return true;
        }

        host = host.ToLowerInvariant();
        _settings.SiteShields[host] = enabled;
        return enabled;
    }

    public bool ShouldBlock(Uri requestUri, string? pageUrl, bool isDocument = false)
    {
        if (!IsEnabled || isDocument)
        {
            return false;
        }

        if (requestUri.Scheme != Uri.UriSchemeHttp && requestUri.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }

        var host = requestUri.Host.ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(host) || host.Length == 0)
        {
            return false;
        }

        var pageHost = PageHost(pageUrl);
        if (!string.IsNullOrWhiteSpace(pageHost))
        {
            if (!IsSiteEnabled(pageHost))
            {
                return false;
            }

            if (IsSameSite(host, pageHost))
            {
                return false;
            }
        }

        return IsBlockedHost(host);
    }

    public int Count => _blockedHosts.Count;

    private bool IsBlockedHost(string host)
    {
        if (_blockedHosts.Contains(host))
        {
            return true;
        }

        var index = host.IndexOf('.');
        while (index >= 0 && index + 1 < host.Length)
        {
            if (_blockedHosts.Contains(host[(index + 1)..]))
            {
                return true;
            }

            index = host.IndexOf('.', index + 1);
        }

        return false;
    }

    private static string PageHost(string? pageUrl)
    {
        if (string.IsNullOrWhiteSpace(pageUrl))
        {
            return string.Empty;
        }

        if (Uri.TryCreate(pageUrl, UriKind.Absolute, out var uri))
        {
            return uri.Host.ToLowerInvariant();
        }

        return pageUrl.Trim().ToLowerInvariant();
    }

    private static bool IsSameSite(string host, string pageHost)
    {
        if (string.Equals(host, pageHost, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var a = RegistrableDomain(host);
        var b = RegistrableDomain(pageHost);
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    public static string RegistrableDomain(string host)
    {
        host = host.Trim('.').ToLowerInvariant();
        if (string.IsNullOrEmpty(host) || System.Net.IPAddress.TryParse(host, out _))
        {
            return host;
        }

        var labels = host.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (labels.Length <= 2)
        {
            return host;
        }

        var lastTwo = labels[^2] + "." + labels[^1];
        if (MultiPartSuffixes.Contains(lastTwo, StringComparer.OrdinalIgnoreCase) && labels.Length >= 3)
        {
            return labels[^3] + "." + lastTwo;
        }

        return lastTwo;
    }

    private static HashSet<string> LoadBlocklist()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var assembly = Assembly.GetExecutingAssembly();
            using var stream = assembly.GetManifestResourceStream("Padm.Core.Resources.blocklist.txt");
            if (stream is null)
            {
                return set;
            }

            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is { } line)
            {
                line = line.Trim();
                if (line.Length == 0 || line.StartsWith('#'))
                {
                    continue;
                }

                if (line.StartsWith("0.0.0.0 ", StringComparison.Ordinal) ||
                    line.StartsWith("127.0.0.1 ", StringComparison.Ordinal))
                {
                    line = line.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? string.Empty;
                }

                line = line.Trim('.');
                if (line.Length > 2 && line.Contains('.'))
                {
                    set.Add(line.ToLowerInvariant());
                }
            }
        }
        catch
        {
            // An empty blocklist simply disables blocking.
        }

        return set;
    }
}
