namespace NitroController.Frontend.Services;

/// <summary>One text on the screen: the English original and what was last written in its place.</summary>
internal sealed class LocalizedText(string original)
{
    private string _original = original;
    private string _shown = original;

    public string OriginalOf(string current) => current == _shown ? _original : current;

    /// <summary>
    /// Returns the text for the current language. A window can replace a text itself, for example a value
    /// next to a slider; that newer text is then the original, instead of the one seen first.
    /// </summary>
    public string Update(string current, Func<string, string> translate)
    {
        if (current != _shown) _original = current;
        return _shown = translate(_original);
    }
}
