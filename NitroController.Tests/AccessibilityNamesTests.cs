using System.Xml.Linq;

namespace NitroController.Tests;

/// <summary>Buttons that show only an icon or a panel have no name of their own for screen readers.</summary>
[TestClass]
public class AccessibilityNamesTests
{
    private static readonly string[] Windows = ["MainWindow.xaml", "Views/GamesWindow.xaml", "Views/ModeSettingsWindow.xaml", "Views/SettingsWindow.xaml", "Views/MediaFlyoutWindow.xaml"];

    [TestMethod]
    public void ButtonsSlidersAndLists_HaveANameForScreenReaders()
    {
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "NitroController.Frontend"));
        var unnamed = new List<string>();
        foreach (string file in Windows)
        {
            foreach (XElement element in XDocument.Load(Path.Combine(root, file), LoadOptions.SetLineInfo).Descendants())
            {
                string kind = element.Name.LocalName;
                bool textButton = kind == "Button" && element.Attribute("Content")?.Value is { } text && text.Any(char.IsLetter);
                if (kind is not ("Button" or "Slider" or "ComboBox" or "ListBox" or "TextBox" or "RectangularSwitch") || textButton) continue;
                if (string.IsNullOrWhiteSpace(element.Attribute("AutomationProperties.Name")?.Value))
                    unnamed.Add($"{file}:{((System.Xml.IXmlLineInfo)element).LineNumber} {kind}");
            }
        }
        Assert.IsEmpty(unnamed, string.Join(", ", unnamed));
    }

    [TestMethod]
    public void TitleBarButtonsAndSettingsGroups_CanBeReachedWithTheKeyboard()
    {
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "NitroController.Frontend"));
        Assert.DoesNotContain("Focusable=\"False\"", File.ReadAllText(Path.Combine(root, "MainWindow.xaml")));
        string styles = File.ReadAllText(Path.Combine(root, "Styles", "Controls.xaml"));
        int toggle = styles.IndexOf("x:Name=\"HeaderToggle\"", StringComparison.Ordinal);
        Assert.IsGreaterThanOrEqualTo(0, toggle);
        Assert.DoesNotContain("Focusable=\"False\"", styles[toggle..styles.IndexOf('>', toggle)]);
    }
}
