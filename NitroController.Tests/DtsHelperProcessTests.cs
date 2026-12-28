using System.Diagnostics;
using System.Text.RegularExpressions;
using NitroController.Core.Audio;

namespace NitroController.Tests;

[TestClass]
public sealed class DtsHelperProcessTests
{
    [TestMethod]
    [DataRow(@"C:\Apps\NitroController.exe", "NitroController", true)]
    [DataRow(@"C:\Downloads\NitroController (1).exe", "NitroController", true)]
    [DataRow(@"C:\dotnet\dotnet.exe", "NitroController", false)]
    [DataRow(@"C:\x\testhost.exe", "testhost", false)]
    [DataRow(null, "NitroController", false)]
    public void TheApp_IsKnownByItsAssembly_NotItsFileName(string? exe, string? assembly, bool expected) =>
        Assert.AreEqual(expected, DtsHelperProcess.IsApp(exe, assembly));

    private static DtsHelperProcess.Reply? RunCmd(string command, double seconds = 10) =>
        DtsHelperProcess.Run(new ProcessStartInfo("cmd.exe", "/c " + command), TimeSpan.FromSeconds(seconds));

    [TestMethod]
    public void CrashedHelper_GivesNoAnswer_AndTheAppGoesOn() =>
        Assert.IsNull(RunCmd("exit -1073740791"));

    [TestMethod]
    public void HungHelper_IsStoppedAtTheTimeout()
    {
        var clock = Stopwatch.StartNew();
        Assert.IsNull(RunCmd("ping -n 30 127.0.0.1", 0.5));
        Assert.IsLessThan(10, clock.Elapsed.TotalSeconds);
    }

    [TestMethod]
    public void Reply_SurvivesTheTrip_AndOtherOutputIsIgnored()
    {
        var reply = RunCmd("echo noise& echo DTS-REPLY {\"Success\":true,\"State\":{\"FriendlyName\":\"Speakers\",\"CurrentKey\":\"APO4-Music\",\"OutputSuffix\":\"\",\"AvailablePresets\":[{\"Key\":\"APO4-Music\",\"Label\":\"Music\"}],\"IsDefaultEndpoint\":true,\"DefaultEndpointName\":\"\"},\"Message\":\"ok\"}");
        Assert.IsNotNull(reply);
        Assert.IsTrue(reply.Success);
        Assert.AreEqual("APO4-Music", reply.State!.CurrentKey);
        Assert.AreEqual("Music", reply.State.AvailablePresets.Single().Label);
    }

    [TestMethod]
    public void UnknownRequest_IsAnsweredWithoutTouchingDts_AndOtherArgumentsAreLeftAlone()
    {
        var output = new StringWriter();
        Assert.IsFalse(DtsHelperProcess.TryHandle(["--fanguard", "1"], output));
        Assert.AreEqual("", output.ToString());
        Assert.IsTrue(DtsHelperProcess.TryHandle(["--dts", "nonsense"], output));
        StringAssert.StartsWith(output.ToString(), "DTS-REPLY {");
    }

    [TestMethod]
    public void AppCode_NeverLoadsTheDtsDriverInItsOwnProcess()
    {
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "NitroController.slnx"))) root = Path.GetDirectoryName(root)!;
        foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "NitroController.Frontend"), "*.cs", SearchOption.AllDirectories))
            Assert.IsFalse(Regex.IsMatch(File.ReadAllText(file), @"DtsTrueHarmonyController\.(TryRead|TrySetPreset)\("), file);
    }

    [TestMethod]
    public void FanGuardMessages_ReachTheLog() =>
        Assert.IsTrue(AppLogger.ShouldPersist("[FanGuard] Parent lost; restored Acer EC fans to Auto (SetFanBehavior(0))."));
}
