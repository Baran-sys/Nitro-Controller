using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NitroController.Frontend.Services;

namespace NitroController.Tests;

[TestClass]
public sealed class UiTextConsistencyTests
{
    private static readonly Regex Placeholder = new(@"\{\d+[^{}]*\}", RegexOptions.CultureInvariant);

    // Added after a number: "30s" in English, "30 sn" or "30 s" in the translations.
    private static readonly HashSet<string> OwnLeadingSpace = ["s"];

    private static IEnumerable<(string Language, UiTextTable Table)> Tables() =>
        UiText.Languages.Where(language => language != "en-US").Select(language => (language, UiText.For(language)!));

    [TestMethod]
    public void EveryLanguage_TranslatesTheSameKeys()
    {
        var all = Tables().SelectMany(entry => entry.Table.Keys).ToHashSet(StringComparer.Ordinal);
        AssertNone(Tables().SelectMany(entry => all
            .Where(key => !entry.Table.ContainsKey(key))
            .Select(key => $"{entry.Language}: missing \"{key}\"")));
    }

    [TestMethod]
    public void NoTable_DefinesAKeyTwice()
    {
        AssertNone(Tables().SelectMany(entry => entry.Table.DuplicateKeys
            .Select(key => $"{entry.Language}: \"{key}\" is defined more than once")));
    }

    [TestMethod]
    public void NoTable_HasEmptyEntries()
    {
        AssertNone(Tables().SelectMany(entry => entry.Table
            .Where(text => string.IsNullOrWhiteSpace(text.Key) || string.IsNullOrWhiteSpace(text.Value))
            .Select(text => $"{entry.Language}: empty key or translation at \"{text.Key}\"")));
    }

    [TestMethod]
    public void Translations_KeepTheEnglishPlaceholders()
    {
        AssertNone(Tables().SelectMany(entry => entry.Table
            .Where(text => !Placeholders(text.Key).SetEquals(Placeholders(text.Value)))
            .Select(text => $"{entry.Language}: placeholders differ in \"{text.Key}\" -> \"{text.Value}\"")));
    }

    [TestMethod]
    public void TranslationsWithPlaceholders_AreValidFormatStrings()
    {
        object[] arguments = Enumerable.Range(0, 10).Cast<object>().ToArray();
        var problems = new List<string>();
        foreach (var (language, table) in Tables())
        {
            foreach (var (key, value) in table.Where(text => Placeholder.IsMatch(text.Key)))
            {
                try
                {
                    _ = string.Format(CultureInfo.InvariantCulture, value, arguments);
                }
                catch (FormatException ex)
                {
                    problems.Add($"{language}: \"{key}\" -> {ex.Message}");
                }
            }
        }
        AssertNone(problems);
    }

    [TestMethod]
    public void Translations_KeepLeadingAndTrailingSpaces()
    {
        AssertNone(Tables().SelectMany(entry => entry.Table
            .Where(text => !OwnLeadingSpace.Contains(text.Key))
            .Where(text => char.IsWhiteSpace(text.Key[0]) != char.IsWhiteSpace(text.Value[0])
                || char.IsWhiteSpace(text.Key[^1]) != char.IsWhiteSpace(text.Value[^1]))
            .Select(text => $"{entry.Language}: outer spaces differ in \"{text.Key}\" -> \"{text.Value}\"")));
    }

    [TestMethod]
    public void UiTextTable_ReportsAKeyThatIsWrittenTwice()
    {
        var table = new UiTextTable { ["Key"] = "first", ["Other"] = "other" };
        Assert.IsEmpty(table.DuplicateKeys);

        table["Key"] = "second";

        Assert.AreEqual("second", table["Key"]);
        CollectionAssert.AreEqual(new[] { "Key" }, table.DuplicateKeys.ToArray());
    }

    private static HashSet<string> Placeholders(string text) =>
        Placeholder.Matches(text).Select(match => match.Value).ToHashSet(StringComparer.Ordinal);

    private static void AssertNone(IEnumerable<string> problems)
    {
        string[] found = problems.ToArray();
        Assert.IsEmpty(found, string.Join(Environment.NewLine, found.Take(50)));
    }
}
