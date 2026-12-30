using System.IO.Pipes;
using System.Text;
using NitroController.Core.Services;

namespace NitroController.Tests;

[TestClass]
[DoNotParallelize]
public class FanGuardWatchdogTests
{
    [TestMethod]
    [DataRow("SAFE 0\nPING\nSAFE 1\nPING\n", true)]
    [DataRow("SAFE 1\nPING\nSAFE 0\n", false)]
    public async Task Client_AppliesTheLastSafeModeOfTheParentBeforeItRestoresTheFans(string lines, bool expected)
    {
        string pipeName = $"NitroController_Test_FanGuard_{Guid.NewGuid():N}";
        var calls = new List<string>();
        using (var server = new NamedPipeServerStream(pipeName, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
        {
            var client = Task.Run(() => FanGuardClient.Run(0, pipeName, () => calls.Add("restore"), 1000, safe => calls.Add($"safe:{safe}")));
            await server.WaitForConnectionAsync();
            await server.WriteAsync(Encoding.ASCII.GetBytes(lines));
            await server.FlushAsync();
            Assert.IsTrue(await client);
        }
        CollectionAssert.AreEqual(new[] { $"safe:{expected}", "restore" }, calls);
    }

    [TestMethod]
    public void Launcher_FallsBackToADirectStart_OnlyWhenTaskSchedulerCannot()
    {
        var task = new FakeChild();
        var direct = new FakeChild();
        Assert.AreSame(task, FanGuardChildProcess.FirstStarted("a.exe", "", (_, _) => task, (_, _) => throw new InvalidOperationException()));
        Assert.AreSame(direct, FanGuardChildProcess.FirstStarted("a.exe", "", (_, _) => null, (_, _) => direct));
        Assert.IsNull(FanGuardChildProcess.FirstStarted("a.exe", "", (_, _) => null, (_, _) => null));
    }

    [TestMethod]
    public void Launcher_TaskXmlRunsElevatedWithoutLimitsAndEscapesThePath()
    {
        var xml = System.Xml.Linq.XDocument.Parse(FanGuardTaskLauncher.BuildTaskXml(@"C:\A & B\app.exe", "--fanguard 12 pipe", "S-1-5-21-1"));
        string? Value(string name) => xml.Descendants().Single(e => e.Name.LocalName == name).Value;
        Assert.AreEqual(@"C:\A & B\app.exe", Value("Command"));
        Assert.AreEqual(@"C:\A & B", Value("WorkingDirectory"));
        Assert.AreEqual("--fanguard 12 pipe", Value("Arguments"));
        Assert.AreEqual("HighestAvailable", Value("RunLevel"));
        Assert.AreEqual("PT0S", Value("ExecutionTimeLimit"));
        Assert.AreEqual("false", Value("StopIfGoingOnBatteries"));
        Assert.IsFalse(xml.Descendants().Any(e => e.Name.LocalName == "Triggers"), "It must never start by itself.");
    }

    [TestMethod]
    public void Launcher_StartsAProcessThatIsNotAChildOfThisOne()
    {
        using var child = FanGuardTaskLauncher.Start(Path.Combine(Environment.SystemDirectory, "ping.exe"), "-n 20 127.0.0.1");
        if (child is null)
            Assert.Inconclusive("Task Scheduler needs administrator rights and a signed-in user.");
        try
        {
            Assert.IsFalse(child.HasExited);
            using var query = new System.Management.ManagementObjectSearcher($"SELECT ParentProcessId FROM Win32_Process WHERE ProcessId={child.Id}");
            uint parent = query.Get().Cast<System.Management.ManagementBaseObject>().Select(o => (uint)o["ParentProcessId"]).Single();
            Assert.AreNotEqual((uint)Environment.ProcessId, parent);
        }
        finally { child.Kill(); }
    }

    private sealed class FakeChild : IFanGuardChild
    {
        public int Id => 1;
        public volatile bool Exited;
        public bool Killed { get; private set; }
        public bool HasExited => Exited;
        public void Kill() { Killed = true; Exited = true; }
        public void Dispose() { }
    }

    private static FanGuardHost CreateHost(List<FakeChild> children, int connectTimeoutMs)
    {
        // Any process id other than this one keeps the pipe name apart from a real host.
        return new FanGuardHost(Random.Shared.Next(int.MaxValue / 2, int.MaxValue))
        {
            ConnectTimeoutMs = connectTimeoutMs,
            RespawnDelayMs = _ => 20,
            StartProcess = (_, _) =>
            {
                var child = new FakeChild();
                lock (children) children.Add(child);
                return child;
            }
        };
    }

    private static bool Start(FanGuardHost host) => host.TryStart(Path.Combine(Environment.SystemDirectory, "where.exe"));

    private static async Task<bool> WaitFor(Func<bool> condition, int timeoutMs = 5000)
    {
        long end = Environment.TickCount64 + timeoutMs;
        while (!condition())
        {
            if (Environment.TickCount64 > end) return false;
            await Task.Delay(10);
        }
        return true;
    }

    private static int Count(List<FakeChild> children) { lock (children) return children.Count; }

    [TestMethod]
    public async Task Host_ReplacesAChildThatDoesNotConnectInTime_BeyondTheThirdAttempt()
    {
        var children = new List<FakeChild>();
        using var host = CreateHost(children, connectTimeoutMs: 50);
        Assert.IsTrue(Start(host));

        Assert.IsTrue(await WaitFor(() => Count(children) >= 5));
        Assert.IsTrue(children[0].Killed, "A late child must not take the pipe of its successor.");
    }

    [TestMethod]
    public async Task Host_TryStartReplacesADeadChild()
    {
        var children = new List<FakeChild>();
        using var host = CreateHost(children, connectTimeoutMs: 30_000);
        host.RespawnDelayMs = _ => 60_000;
        Assert.IsTrue(Start(host));
        Assert.IsTrue(Start(host));
        Assert.AreEqual(1, Count(children));

        children[0].Exited = true;
        Assert.IsTrue(Start(host));
        Assert.AreEqual(2, Count(children));
        Assert.IsTrue(host.IsRunning);
        await Task.CompletedTask;
    }

    [TestMethod]
    public async Task Host_WaitsForAPipeThatWindowsStillHolds()
    {
        var children = new List<FakeChild>();
        using var host = CreateHost(children, connectTimeoutMs: 30_000);
        host.RespawnDelayMs = _ => 60_000;
        var old = new NamedPipeServerStream(host.PipeName, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var release = Task.Run(async () => { await Task.Delay(60); old.Dispose(); });

        Assert.IsTrue(Start(host), "The fans must not wait for the next scheduled try.");
        await release;
    }

    [TestMethod]
    public async Task Host_StopCancelsAScheduledRespawn()
    {
        var children = new List<FakeChild>();
        using var host = CreateHost(children, connectTimeoutMs: 30_000);
        host.RespawnDelayMs = _ => 300;
        Assert.IsTrue(Start(host));
        children[0].Exited = true;
        Assert.IsTrue(await WaitFor(() => !host.HasPipe));

        host.Stop();
        await Task.Delay(600);
        Assert.AreEqual(1, Count(children));
    }

    [TestMethod]
    public async Task Host_KeepsAConnectedChildAndEndsItWithoutRecovery()
    {
        var children = new List<FakeChild>();
        using var host = CreateHost(children, connectTimeoutMs: 30_000);
        Assert.IsTrue(Start(host));
        bool restored = false;
        var client = Task.Run(() => FanGuardClient.Run(0, host.PipeName, () => restored = true, 4000));
        await Task.Delay(1500);
        host.Stop();
        Assert.IsFalse(await client);
        Assert.IsFalse(restored);
        Assert.AreEqual(1, Count(children));
    }

    [TestMethod]
    public async Task Host_StopsTheHeartbeatWhenTheFanLoopHangs_SoTheChildRecovers()
    {
        var children = new List<FakeChild>();
        using var host = CreateHost(children, connectTimeoutMs: 30_000);
        host.IsFanLoopAlive = () => false;
        Assert.IsTrue(Start(host));
        var client = Task.Run(() => FanGuardClient.Run(0, host.PipeName, () => { }, 2500));
        Assert.AreSame(client, await Task.WhenAny(client, Task.Delay(8000)), "The child still received heartbeats.");
        Assert.IsTrue(await client);
    }

    [TestMethod]
    public void Monitor_ReportsAStallOnlyWhenPassesAreDueAndMissing()
    {
        var monitor = new FanLoopProgressMonitor();
        long now = 1_000_000;
        bool Advance(int seconds, bool expected = true, int passEvery = 0)
        {
            bool alive = true;
            for (int i = 1; i <= seconds; i++)
            {
                now += 1000;
                if (passEvery > 0 && i % passEvery == 0) monitor.ReportPass();
                alive = monitor.IsProgressing(expected, now);
            }
            return alive;
        }

        Assert.IsTrue(Advance(300, passEvery: 5), "slowest polling interval");
        Assert.IsTrue(Advance(300, expected: false), "idle, sleep or calibration");
        Assert.IsTrue(Advance(20), "short delay");
        now += 8 * 3600_000; // The whole process was frozen.
        Assert.IsTrue(Advance(20), "after sleep");
        Assert.IsFalse(monitor.TakeStalled());

        Assert.IsFalse(Advance(20), "hung loop");
        Assert.IsTrue(monitor.TakeStalled());
        Assert.IsFalse(monitor.TakeStalled());
        monitor.ReportPass();
        Assert.IsTrue(Advance(1), "loop runs again");
    }

    [TestMethod]
    public async Task Host_AbandonLetsTheChildRecover()
    {
        var children = new List<FakeChild>();
        using var host = CreateHost(children, connectTimeoutMs: 30_000);
        Assert.IsTrue(Start(host));
        bool restored = false;
        var client = Task.Run(() => FanGuardClient.Run(0, host.PipeName, () => restored = true, 4000));
        await Task.Delay(1000);
        host.Abandon();
        Assert.IsTrue(await client);
        Assert.IsTrue(restored);
        Assert.IsFalse(children[0].Killed);
    }

    [TestMethod]
    [DataRow(1, true, 1)]
    [DataRow(3, true, 3)]
    [DataRow(99, false, 5)]
    public void FailedFanRelease_IsRepeated(int succeedsAt, bool expected, int tries)
    {
        int releases = 0, resets = 0, waited = 0;
        Assert.AreEqual(expected, FanGuardClient.ReleaseWithRetries(
            () => ++releases >= succeedsAt, () => resets++, ms => waited += ms));
        Assert.AreEqual(tries, releases);
        Assert.AreEqual(tries, resets, "The WMI reset must follow every try.");
        Assert.IsLessThanOrEqualTo(2000, waited, "A restarted app must not lose its fans to a late retry.");
    }
}
