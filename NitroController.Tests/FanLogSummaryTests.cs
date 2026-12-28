using NitroController.Core.Diagnostics;
using NitroController.Core.Services;

namespace NitroController.Tests;

[TestClass]
public sealed class FanLogSummaryTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 28, 3, 0, 0, TimeSpan.FromHours(3));

    private static string Line(int second, string mode, int cpu, int targetRpm, int level, int rpm, bool emergency = false, string control = "Custom")
    {
        var time = Start.AddSeconds(second);
        return $"{time.UtcDateTime:O},{time:yyyy-MM-ddTHH:mm:ss.fffzzz},{mode},{control},{cpu},-1,{targetRpm},{targetRpm},0,0,{level},{level},{rpm},{rpm},DirectEC,{(emergency ? "true" : "false")},Curve,,,,,,true,,5,None";
    }

    [TestMethod]
    public void CountsStartsAndUnsteadyLevels_ButNotModeSwitchesOrGaps()
    {
        string summary = FanLogSummary.Build(
        [
            FanDiagnosticLogger.CsvHeader,
            Line(0, "Quiet", 45, 0, 0, 0),
            Line(3, "Quiet", 48, 1300, 13, 0),      // needless start
            Line(6, "Quiet", 47, 1300, 14, 1300),   // unsteady at the same target
            Line(9, "Quiet", 44, 0, 0, 1200),
            Line(12, "Quiet", 72, 2000, 20, 0),     // start with a reason
            Line(15, "Quiet", 50, 0, 0, 1800),
            Line(18, "Balanced", 50, 2000, 20, 0),  // another mode
            Line(21, "Balanced", 96, 5000, 79, 5200, emergency: true),
            Line(500, "Balanced", 40, 0, 0, 0),     // the app was closed in between
            "2026-12-28T00:08:23Z,2026-12-28T03:08"
        ])!;

        StringAssert.Contains(summary, "9 samples, 1 gaps");
        StringAssert.Contains(summary, "2 fan starts, 1 of them below 60°C");
        StringAssert.Contains(summary, "1 level changes");
        StringAssert.Contains(summary, "CPU 96°C, GPU not read, 5200 RPM");
        StringAssert.Contains(summary, "Emergency cooling: 1 times");
        StringAssert.Contains(summary, "Quiet/Custom 67%");
    }

    [TestMethod]
    public void NothingUsable_GivesNoSummary()
    {
        Assert.IsNull(FanLogSummary.Build([]));
        Assert.IsNull(FanLogSummary.Build([FanDiagnosticLogger.CsvHeader]));
        Assert.IsNull(FanLogSummary.FromFile(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".csv")));
    }

    [TestMethod]
    public void IssueReport_CarriesTheSummary()
    {
        string report = GitHubIssueReportBuilder.BuildMarkdown("3.7.2", "Nitro", "1", "2", null, fanLogSummary: "Period: x");
        StringAssert.Contains(report, "### Fan Log Summary");
        StringAssert.Contains(report, "Period: x");
        Assert.DoesNotContain("### Fan Log Summary", GitHubIssueReportBuilder.BuildMarkdown("3.7.2", "Nitro", "1", "2", null));
    }
}
