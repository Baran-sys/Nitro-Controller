using System.Globalization;
using System.Text.RegularExpressions;

namespace NitroController.Frontend.Services;

/// <summary>
/// Translates messages that already carry their values, such as "Export failed: disk full". Status messages stay
/// English in the log and in the check that picks the notice color, so they are matched when they are shown.
/// </summary>
internal sealed class UiTextTemplates
{
    // A template that begins with a value and has little text of its own would match unrelated sentences.
    private const int MinimumLettersAfterValue = 10;
    private static readonly Regex Placeholder = new(@"\{(\d+)[^{}]*\}", RegexOptions.CultureInvariant);

    private sealed record Template(string[] Literals, int[] Values, string Translation, bool NumbersOnly);

    private readonly Template[] _templates;

    public UiTextTemplates(IReadOnlyDictionary<string, string> table)
    {
        _templates = table.Where(entry => Placeholder.IsMatch(entry.Key))
            .Select(entry => Parse(entry.Key, entry.Value))
            .OrderByDescending(template => template.Literals.Sum(literal => literal.Length)) // Most specific first.
            .ToArray();
    }

    private static Template Parse(string key, string translation)
    {
        MatchCollection values = Placeholder.Matches(key);
        var literals = new string[values.Count + 1];
        int position = 0;
        for (int i = 0; i < values.Count; i++)
        {
            literals[i] = key[position..values[i].Index];
            position = values[i].Index + values[i].Length;
        }
        literals[^1] = key[position..];
        bool numbersOnly = literals[0].Length == 0 && literals.Sum(literal => literal.Count(char.IsLetter)) < MinimumLettersAfterValue;
        return new Template(literals, values.Select(value => int.Parse(value.Groups[1].Value, CultureInfo.InvariantCulture)).ToArray(), translation, numbersOnly);
    }

    /// <summary>Returns null when no template fits. Each value goes through <paramref name="translateValue"/>.</summary>
    public string? Translate(string text, Func<string, string> translateValue)
    {
        foreach (Template template in _templates)
        {
            if (Match(template, text) is not { } values) continue;
            object[] arguments = values.Select(value => (object)translateValue(value ?? string.Empty)).ToArray();
            return string.Format(CultureInfo.CurrentUICulture, template.Translation, arguments);
        }
        return null;
    }

    private static string?[]? Match(Template template, string text)
    {
        string[] literals = template.Literals;
        if (!text.StartsWith(literals[0], StringComparison.Ordinal) || !text.EndsWith(literals[^1], StringComparison.Ordinal)) return null;

        var values = new string?[template.Values.Max() + 1];
        int position = literals[0].Length;
        int lastLiteral = text.Length - literals[^1].Length;
        for (int i = 0; i < template.Values.Length; i++)
        {
            bool last = i == template.Values.Length - 1;
            if (position > lastLiteral) return null;
            int end = last ? lastLiteral
                : literals[i + 1].Length == 0 ? position
                : text.IndexOf(literals[i + 1], position, StringComparison.Ordinal);
            if (end < 0 || end > lastLiteral) return null;

            string value = text[position..end];
            if (template.NumbersOnly && !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) return null;
            ref string? stored = ref values[template.Values[i]];
            if (stored is not null && stored != value) return null;
            stored = value;
            position = end + literals[i + 1].Length;
        }
        return values;
    }
}
