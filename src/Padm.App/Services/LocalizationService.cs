using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

namespace Padm.App.Services;

/// <summary>
/// Swaps the Persian/English string dictionaries at runtime and mirrors the UI
/// for right-to-left languages.
/// </summary>
public sealed class LocalizationService
{
    private readonly Application _app;

    public LocalizationService(Application app)
    {
        _app = app;
    }

    public string Language { get; private set; } = "en";

    public bool IsRtl => Language == "fa";

    public event EventHandler? LanguageChanged;

    public void Apply(string? setting)
    {
        var language = setting is "fa" or "en"
            ? setting
            : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("fa", StringComparison.OrdinalIgnoreCase)
                ? "fa"
                : "en";

        Language = language;

        var dictionary = new ResourceDictionary
        {
            Source = new Uri(
                language == "fa" ? "Resources/Strings.fa.xaml" : "Resources/Strings.en.xaml",
                UriKind.Relative)
        };

        var merged = _app.Resources.MergedDictionaries;
        for (var i = merged.Count - 1; i >= 0; i--)
        {
            var source = merged[i].Source?.OriginalString ?? string.Empty;
            if (source.Contains("Strings.", StringComparison.OrdinalIgnoreCase))
            {
                merged.RemoveAt(i);
            }
        }

        merged.Add(dictionary);

        try
        {
            var culture = CultureInfo.GetCultureInfo(language == "fa" ? "fa-IR" : "en-US");
            CultureInfo.CurrentUICulture = culture;
        }
        catch
        {
            // ignored
        }

        foreach (Window window in _app.Windows)
        {
            ApplyFlow(window);
        }

        LanguageChanged?.Invoke(this, EventArgs.Empty);

        // Formatted strings produced by converters do not listen to resource
        // changes, so re-evaluate every binding after the language swap.
        _app.Dispatcher.BeginInvoke(
            () =>
            {
                foreach (Window window in _app.Windows)
                {
                    RefreshBindings(window);
                }
            },
            DispatcherPriority.Loaded);
    }

    /// <summary>
    /// Keeps the native window chrome (caption buttons, title) in its standard
    /// Windows position and mirrors only the WPF client content.
    /// </summary>
    public void ApplyFlow(Window window)
    {
        window.FlowDirection = FlowDirection.LeftToRight;
        if (window.Content is FrameworkElement root)
        {
            root.FlowDirection = IsRtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        }
    }

    private static void RefreshBindings(DependencyObject root)
    {
        var values = root.GetLocalValueEnumerator();
        while (values.MoveNext())
        {
            var property = values.Current.Property;
            if (!BindingOperations.IsDataBound(root, property))
            {
                continue;
            }

            BindingOperations.GetBindingExpressionBase(root, property)?.UpdateTarget();
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            RefreshBindings(VisualTreeHelper.GetChild(root, i));
        }
    }

    public static string Get(string key, string fallback = "")
    {
        return Application.Current?.TryFindResource(key) as string ?? fallback;
    }

    public static string Format(string key, params object?[] args)
    {
        var format = Get(key);
        if (string.IsNullOrEmpty(format))
        {
            return string.Empty;
        }

        try
        {
            return string.Format(CultureInfo.CurrentCulture, format, args);
        }
        catch (FormatException)
        {
            return format;
        }
    }
}
