using System.Text.RegularExpressions;

namespace NitroController.Tests;

[TestClass]
public sealed class IgnoredErrorLoggingTests
{
    [TestMethod]
    public void IgnoredError_IsReportedOncePerPlace()
    {
        var error = new IOException("disk busy");

        Assert.IsTrue(AppLogger.TryDescribeIgnored(error, @"C:\src\Fan.cs", 12, "Write", out string message));
        Assert.AreEqual("[Ignored] Fan.cs:12 Write: IOException: disk busy", message);
        Assert.IsFalse(AppLogger.TryDescribeIgnored(error, @"C:\src\Fan.cs", 12, "Write", out _));
        Assert.IsTrue(AppLogger.TryDescribeIgnored(error, @"C:\src\Fan.cs", 40, "Read", out _));
    }

    [TestMethod]
    public void ProductionCode_HasNoSilentCatchAll()
    {
        string? root = AppContext.BaseDirectory;
        while (root is not null && !File.Exists(Path.Combine(root, "NitroController.slnx"))) root = Path.GetDirectoryName(root);
        Assert.IsNotNull(root);

        var silent = new[] { "NitroController.Core", "NitroController.Frontend", "NitroController.Overlay" }
            .SelectMany(project => Directory.EnumerateFiles(Path.Combine(root, project), "*.cs", SearchOption.AllDirectories))
            .Where(file => !file.Contains(@"\obj\") && !file.EndsWith("AppLogger.cs"))
            .Where(file => Regex.IsMatch(File.ReadAllText(file), @"catch\s*\{\s*\}"))
            .Select(Path.GetFileName);

        Assert.AreEqual("", string.Join(", ", silent), "Use AppLogger.Ignored(ex) or explain the empty catch.");
    }
}
