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
}
