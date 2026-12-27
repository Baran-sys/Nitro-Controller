using NitroController.Frontend.Services;

namespace NitroController.Tests;

[TestClass]
public class UiTextTemplatesTests
{
    private static string Turkish(string text)
    {
        var table = UiText.For("tr-TR")!;
        return table.TryGetValue(text, out string? exact) ? exact : new UiTextTemplates(table).Translate(text, Turkish) ?? text;
    }

    [TestMethod]
    [DataRow("Export failed: Disk full.", "Dışa aktarma başarısız: Disk full.")]
    [DataRow("GPU mode set to dGPU Only.", null)]
    [DataRow("Turbo mode was reverted to Balanced by EC firmware.", null)]
    [DataRow("165Hz was not confirmed. Still at 60Hz.", null)]
    [DataRow("Added 3 game(s) from Steam/Epic/GOG/Xbox.", null)]
    [DataRow("Diagnostic bundle saved (7 files).", null)]
    [DataRow("Health: 92.5% (53.2 / 57.5 Wh) · 120 cycles", null)]
    [DataRow("Hybrid power drain detected on AC (-12.3 W, battery at 74%). Consider lowering CPU PL1 or GPU wattage limit.", null)]
    [DataRow("CPU limits are out of range. Previous game settings could not be fully restored.", null)]
    public void MessageWithValues_IsTranslated(string english, string? expected)
    {
        string translated = Turkish(english);
        Assert.AreNotEqual(english, translated);
        Assert.DoesNotContain("{", translated);
        if (expected is not null) Assert.AreEqual(expected, translated);
        foreach (string number in System.Text.RegularExpressions.Regex.Matches(english, @"\d+").Select(m => m.Value))
            Assert.Contains(number, translated);
    }

    [TestMethod]
    public void ValuesThatAreNamesInTheApp_AreTranslatedToo()
    {
        string translated = Turkish("Turbo mode was reverted to Balanced by EC firmware.");
        Assert.Contains(UiText.For("tr-TR")!["Balanced"], translated);
        Assert.DoesNotContain("Balanced", translated);
    }

    [TestMethod]
    [DataRow("Cyberpunk 2077")]
    [DataRow("60 Hz")]
    [DataRow("Motor cycles")]
    [DataRow("This and that more")]
    [DataRow("NVIDIA GeForce RTX 4060 Laptop GPU")]
    public void OtherText_StaysAsItIs(string text) => Assert.AreEqual(text, Turkish(text));

    [TestMethod]
    public void EveryTemplate_MatchesItsOwnMessageInEveryLanguage()
    {
        foreach (string language in UiText.Languages.Where(l => l != "en-US"))
        {
            var table = UiText.For(language)!;
            var templates = new UiTextTemplates(table);
            foreach (var (key, translation) in table.Where(entry => entry.Key.Contains("{0")))
            {
                object[] values = ["11", "22", "33", "44", "55", "66", "77"];
                string expected = string.Format(translation, values);
                Assert.AreEqual(expected, templates.Translate(string.Format(key, values), value => value), $"{language}: {key}");
            }
        }
    }
}
