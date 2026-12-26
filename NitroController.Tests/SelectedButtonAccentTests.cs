using System.Text.RegularExpressions;
using System.Windows.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NitroController.Frontend.Services;

namespace NitroController.Tests;

[TestClass]
public sealed class SelectedButtonAccentTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void GlassSelection_KeepsTheAccentHue(bool isLight)
    {
        var purple = Color.FromRgb(0x8E, 0x3C, 0xD8);
        var brush = (LinearGradientBrush)ThemeManager.BuildGlassSelectedTileBrush(purple, isLight);

        foreach (var stop in brush.GradientStops)
        {
            Assert.IsTrue(stop.Color.B > stop.Color.R && stop.Color.R > stop.Color.G, $"{stop.Color} is not purple.");
            Assert.IsTrue(stop.Color.A is > 0 and < 255, "Glass selections must stay translucent.");
        }
    }

    [TestMethod]
    public void MainWindowSelections_UseTheAccentBorder()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "NitroController.slnx"))) dir = dir.Parent;
        string xaml = File.ReadAllText(Path.Combine(dir!.FullName, "NitroController.Frontend", "MainWindow.xaml"));

        Assert.IsFalse(Regex.IsMatch(xaml, @"<Setter Property=""BorderBrush"" Value=""\{DynamicResource Mode\w+Brush\}"""),
            "Selected buttons must follow the Windows accent colour, not a fixed mode colour.");
    }
}
