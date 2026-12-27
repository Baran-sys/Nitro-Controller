using NitroController.Frontend.Services;

namespace NitroController.Tests;

[TestClass]
public class LocalizedTextTests
{
    private static string Turkish(string text) => text == "Fans" ? "Fanlar" : text;
    private static string French(string text) => text == "Fans" ? "Ventilateurs" : text;
    private static string English(string text) => text;

    [TestMethod]
    public void FixedText_IsAlwaysTranslatedFromTheEnglishOriginal()
    {
        var text = new LocalizedText("Fans");
        Assert.AreEqual("Fanlar", text.Update("Fans", Turkish));
        Assert.AreEqual("Ventilateurs", text.Update("Fanlar", French));
        Assert.AreEqual("Fans", text.Update("Ventilateurs", English));
    }

    [TestMethod]
    public void ValueChangedByTheWindow_IsNotResetWhenTheLanguageChanges()
    {
        var text = new LocalizedText("28 s");
        Assert.AreEqual("28 s", text.Update("28 s", Turkish));
        Assert.AreEqual("56 s", text.Update("56 s", French), "The slider moved in the meantime.");
        Assert.AreEqual("56 s", text.Update("56 s", English));
    }
}
