using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace NitroController.Frontend.Services;

/// <summary>
/// Shows either the everyday settings, all of them, or those matching a search. Each row is put in a host whose
/// visibility is controlled here, so the row's own "is this supported" visibility keeps working untouched.
/// </summary>
public sealed class SettingsFilter
{
    public static readonly DependencyProperty IsAdvancedProperty = DependencyProperty.RegisterAttached(
        "IsAdvanced", typeof(bool), typeof(SettingsFilter), new PropertyMetadata(false));

    public static bool GetIsAdvanced(DependencyObject element) => (bool)element.GetValue(IsAdvancedProperty);
    public static void SetIsAdvanced(DependencyObject element, bool value) => element.SetValue(IsAdvancedProperty, value);

    private sealed record Row(FrameworkElement Element, StackPanel Host, bool IsAdvanced, string[] Texts);
    private sealed record Group(Expander Expander, string Title, List<Row> Rows);

    private readonly List<Group> _groups = [];
    private Dictionary<Expander, bool>? _expandedBeforeSearch;

    public SettingsFilter(Panel settings)
    {
        foreach (Expander expander in settings.Children.OfType<Expander>())
        {
            if (expander.Content is not Panel panel) continue;
            string title = TextsOf(expander.Header as DependencyObject).FirstOrDefault() ?? string.Empty;
            _groups.Add(new Group(expander, title, HostRows(panel)));
        }
    }

    /// <summary>Returns whether any setting is left to show.</summary>
    public bool Apply(string? search, bool showAdvanced)
    {
        string query = Fold(search?.Trim());
        bool searching = query.Length > 0;
        if (searching)
            _expandedBeforeSearch ??= _groups.ToDictionary(g => g.Expander, g => g.Expander.IsExpanded);

        bool any = false;
        foreach (Group group in _groups)
        {
            bool wholeGroup = searching && Matches(group.Title, query);
            bool anyInGroup = false;
            foreach (Row row in group.Rows)
            {
                bool show = searching ? wholeGroup || row.Texts.Any(text => Matches(text, query)) : showAdvanced || !row.IsAdvanced;
                row.Host.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                anyInGroup |= show;
            }
            group.Expander.Visibility = anyInGroup ? Visibility.Visible : Visibility.Collapsed;
            if (searching && anyInGroup)
            {
                // Rows only find out whether this laptop supports them once their group is open.
                group.Expander.IsExpanded = true;
                group.Expander.UpdateLayout();
                anyInGroup = group.Rows.Any(row => row.Host.Visibility == Visibility.Visible && row.Element.Visibility == Visibility.Visible);
                if (!anyInGroup) group.Expander.Visibility = Visibility.Collapsed;
            }
            any |= anyInGroup;
        }

        if (!searching && _expandedBeforeSearch is { } expanded)
        {
            foreach (var (expander, wasExpanded) in expanded) expander.IsExpanded = wasExpanded;
            _expandedBeforeSearch = null;
        }
        return any;
    }

    private static List<Row> HostRows(Panel panel)
    {
        var rows = new List<Row>();
        var elements = panel.Children.OfType<FrameworkElement>().ToArray();
        panel.Children.Clear();
        Separator? separator = null;
        foreach (FrameworkElement element in elements)
        {
            if (element is Separator line) { separator = line; continue; }
            // A loose line of text is the status of the setting above it.
            if (element is TextBlock && rows.Count > 0) { rows[^1].Host.Children.Add(element); continue; }

            var host = new StackPanel();
            if (separator is not null) { host.Children.Add(separator); separator = null; }
            host.Children.Add(element);
            panel.Children.Add(host);
            rows.Add(new Row(element, host, GetIsAdvanced(element), TextsOf(element).ToArray()));
        }
        return rows;
    }

    /// <summary>The untranslated texts a setting can be found by: titles, tooltips, labels, and button captions.</summary>
    private static IEnumerable<string> TextsOf(DependencyObject? element)
    {
        if (element is null) yield break;
        if (element.GetType().GetProperty("Title")?.GetValue(element) is string title && title.Length > 0) yield return title;
        if (element is TextBlock { Text.Length: > 0 } text) yield return text.Text;
        if (element is Button { Content: string caption }) yield return caption;
        if (ToolTipService.GetToolTip(element) is string toolTip) yield return toolTip;
        if (element is UserControl) yield break;
        foreach (object child in LogicalTreeHelper.GetChildren(element))
            if (child is DependencyObject node)
                foreach (string found in TextsOf(node))
                    yield return found;
    }

    private static bool Matches(string text, string query) =>
        Fold(LocalizationService.Translate(text)).Contains(query, StringComparison.Ordinal)
        || Fold(text).Contains(query, StringComparison.Ordinal);

    /// <summary>Ignores case and accents, so "pil", "PİL" and "ışık", "isik" find the same settings.</summary>
    internal static string Fold(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var folded = new StringBuilder(text.Length);
        foreach (char c in text.Normalize(NormalizationForm.FormD).ToLowerInvariant())
        {
            if (c == 'ı') folded.Append('i');
            else if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) folded.Append(c);
        }
        return folded.ToString();
    }
}
