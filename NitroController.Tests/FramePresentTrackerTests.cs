using NitroController.Overlay;

namespace NitroController.Tests;

[TestClass]
public class FramePresentTrackerTests
{
    private const long Second = 10_000_000;
    private const int Pid = 42;

    private static FramePresentTracker Create(int pid = Pid) => new(Second) { TargetPid = pid };

    /// <summary>Records one present now and one after each frame time. Returns the last timestamp.</summary>
    private static long Frames(FramePresentTracker tracker, long start, int count, double ms,
        PresentSource source = PresentSource.Dxgi, int pid = Pid)
    {
        long time = start;
        for (int i = 0; i < count; i++)
        {
            time = start + (long)(i * ms * Second / 1000);
            tracker.Record(source, pid, time);
        }
        return time;
    }

    [TestMethod]
    [DataRow(16.6667, 60.0)]
    [DataRow(2.0, 500.0)]
    [DataRow(1.25, 800.0)]
    [DataRow(200.0, 5.0)]
    public void SteadyFrames_GiveTheSameAverageAndLow(double ms, double fps)
    {
        var tracker = Create();
        long now = Frames(tracker, Second, (int)(12_000 / ms), ms);
        var stats = tracker.Sample(now);
        Assert.AreEqual(fps, stats.Fps, fps * 0.001);
        Assert.AreEqual(fps, stats.OnePercentLowFps, fps * 0.001);
    }

    [TestMethod]
    public void OneSlowFrameInTenSeconds_IsNotTheOnePercentLow()
    {
        var tracker = Create();
        long now = Frames(tracker, Second, 500, 10);
        now = Frames(tracker, now + Second / 10, 500, 10); // one 100 ms frame between them
        var stats = tracker.Sample(now);
        Assert.AreEqual(100, stats.Fps, 0.5);
        // The slowest 10 of 991..1000 frames: one of 100 ms and nine of 10 ms, 19 ms on average.
        Assert.AreEqual(1000.0 / 19, stats.OnePercentLowFps, 0.5);
        Assert.AreEqual(10, stats.PointOnePercentLowFps, 0.1);
    }

    [TestMethod]
    public void AverageFollowsTheLastSecond_AndLowNeverExceedsIt()
    {
        var tracker = Create();
        long now = Frames(tracker, Second, 720, 1000.0 / 144);
        now = Frames(tracker, now + Second / 30, 30, 1000.0 / 30);
        var stats = tracker.Sample(now);
        Assert.AreEqual(30, stats.Fps, 0.5);
        Assert.IsLessThanOrEqualTo(stats.Fps, stats.OnePercentLowFps);
    }

    [TestMethod]
    public void KernelOnlyGameAfterADxgiProcess_IsMeasured()
    {
        var tracker = Create(pid: 7);
        long now = Frames(tracker, Second, 200, 10, PresentSource.Dxgi, pid: 7);
        tracker.TargetPid = Pid;
        Assert.IsTrue(double.IsNaN(tracker.Sample(now).Fps), "The previous process's FPS must not be shown for the new one.");
        now = Frames(tracker, now, 200, 5, PresentSource.Kernel);
        Assert.AreEqual(200, tracker.Sample(now).Fps, 0.5);
    }

    [TestMethod]
    public void FrameReportedByBothProviders_CountsOnce()
    {
        var tracker = Create();
        long time = 0;
        for (int i = 0; i < 300; i++)
        {
            time = Second + i * Second / 100;
            tracker.Record(PresentSource.Dxgi, Pid, time);
            tracker.Record(PresentSource.Kernel, Pid, time + Second / 1000);
        }
        Assert.AreEqual(100, tracker.Sample(time).Fps, 0.5);
    }

    [TestMethod]
    public void KernelEventsTakeOver_WhenAProcessStopsUsingDxgi()
    {
        var tracker = Create();
        long now = Frames(tracker, Second, 100, 10);
        now = Frames(tracker, now + 3 * Second, 100, 20, PresentSource.Kernel);
        Assert.AreEqual(50, tracker.Sample(now).Fps, 0.5);
    }

    [TestMethod]
    public void OtherProcessesAndNoTarget_AreIgnored()
    {
        var tracker = Create();
        Frames(tracker, Second, 100, 10, pid: 9);
        Assert.IsTrue(double.IsNaN(tracker.Sample(2 * Second).Fps));
        tracker.TargetPid = 0;
        Frames(tracker, Second, 100, 10, pid: 0);
        Assert.IsTrue(double.IsNaN(tracker.Sample(2 * Second).Fps));
    }

    [TestMethod]
    public void OutOfOrderEvents_DoNotChangeTheResult()
    {
        var tracker = Create();
        long time = 0;
        for (int i = 0; i < 200; i++)
        {
            time = Second + (i ^ 1) * Second / 100; // each pair is swapped
            tracker.Record(PresentSource.Dxgi, Pid, time);
        }
        var stats = tracker.Sample(3 * Second);
        Assert.AreEqual(100, stats.Fps, 0.5);
        Assert.AreEqual(100, stats.OnePercentLowFps, 0.5);
    }

    [TestMethod]
    public void LoadingScreen_IsNeitherAFrameNorALow()
    {
        var tracker = Create();
        long now = Frames(tracker, Second, 100, 10);
        now = Frames(tracker, now + 5 * Second, 100, 10);
        var stats = tracker.Sample(now);
        Assert.AreEqual(100, stats.Fps, 0.5);
        Assert.AreEqual(100, stats.OnePercentLowFps, 0.5);
    }

    [TestMethod]
    public void LastBatchStaysUsableForTwoIntervals_ThenExpires()
    {
        var tracker = Create();
        long newest = Frames(tracker, Second, 3, 10);
        Assert.AreEqual(100, tracker.Sample(newest + Second * 11 / 10).Fps, 0.5);
        Assert.IsTrue(double.IsNaN(tracker.Sample(newest + Second * 21 / 10).Fps));
    }

    [TestMethod]
    public void MoreFramesThanTheBufferHolds_StillGiveTheRightAverage()
    {
        var tracker = Create();
        long now = Frames(tracker, Second, 25_000, 0.5);
        Assert.AreEqual(2000, tracker.Sample(now).Fps, 5);
    }
}
