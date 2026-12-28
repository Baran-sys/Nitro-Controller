using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using NitroController.Core.Hardware;
using NitroController.Helpers;
using NitroController.Rgb;

namespace NitroController.Tests;

/// <summary>Runs the effect loop against a recording sink. Nothing here opens lighting hardware.</summary>
[TestClass]
[DoNotParallelize]
public class LightingEngineBehaviorTests
{
    private static readonly Color Screen = Color.FromArgb(10, 120, 200);

    private sealed class RecordingSink : ILightingFrameSink
    {
        public readonly ConcurrentQueue<(Color[] Colors, byte Brightness)> Writes = new();
        public bool TimeoutFails;
        public Action<Color[]>? OnWrite;
        public Color[] ZoneColors { get; } = [Color.Black, Color.Black, Color.Black, Color.Black];
        public bool IsEnekRgbAvailable => true;
        public void SetZoneColors(Color[] colors, byte brightness, bool animationFrame)
        {
            Writes.Enqueue(((Color[])colors.Clone(), brightness));
            OnWrite?.Invoke(colors);
        }
        public void SetLedTimeoutSeconds(int seconds)
        {
            if (TimeoutFails) throw new InvalidOperationException("No timeout setting.");
        }
        public (Color Color, byte Brightness) Last => Writes.IsEmpty ? default : (Writes.Last().Colors[0], Writes.Last().Brightness);
    }

    /// <summary>A screen that never changes: only the first sample reports a change.</summary>
    private sealed class StillScreen : IAmbientZoneSource
    {
        private bool _sampled;
        public double TransitionTauMs { get; set; }
        public bool TrySampleZones(Color[] destination, out bool changed)
        {
            Array.Fill(destination, Screen);
            changed = !_sampled;
            _sampled = true;
            return true;
        }
        public void Dispose() { }
    }

    private static CustomLightingEffectsEngine Create(RecordingSink sink) => new(sink, () => new StillScreen());

    private static void WaitFor(Func<bool> condition, string message)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(15)) Assert.Fail(message);
            Thread.Sleep(10);
        }
    }

    [TestMethod]
    public void ScreenAmbient_StillScreen_LightsUpAgainAfterIdle()
    {
        var sink = new RecordingSink();
        using var engine = Create(sink);
        engine.SetIdleTimeoutSeconds(1);
        engine.StartEffect(CustomEffectMode.ScreenAmbient, 80, 50);
        WaitFor(() => engine.IsIdleDimmed && sink.Last.Brightness == 0, "The idle timeout must turn the keyboard off.");
        KeyboardActivity.NoteKeyDown();
        WaitFor(() => sink.Last == (Screen, (byte)80), "The screen colors must return although the screen did not change.");
    }

    [TestMethod]
    public void ScreenAmbient_StillScreen_ReturnsAfterModeFlash()
    {
        var sink = new RecordingSink();
        using var engine = Create(sink);
        engine.StartEffect(CustomEffectMode.ScreenAmbient, 80, 50);
        WaitFor(() => sink.Last.Color == Screen, "First frame.");
        engine.TriggerModeFlash(Color.Red, durationMs: 200);
        WaitFor(() => sink.Last.Color.ToArgb() == Color.Red.ToArgb(), "Flash.");
        WaitFor(() => sink.Last.Color == Screen, "The flash color must not stay on the keyboard.");
    }

    [TestMethod]
    public void BrightnessChangeWhileIdle_StaysDarkAndAppliesWithTheNextKey()
    {
        var sink = new RecordingSink();
        using var engine = Create(sink);
        engine.SetIdleTimeoutSeconds(1);
        engine.StartEffect(CustomEffectMode.ScreenAmbient, 80, 50);
        WaitFor(() => engine.IsIdleDimmed && sink.Last.Brightness == 0, "Idle.");
        int before = sink.Writes.Count;
        engine.SetBrightness(40);
        Thread.Sleep(200);
        Assert.HasCount(before, sink.Writes, "Nothing may light an idle keyboard.");
        KeyboardActivity.NoteKeyDown();
        WaitFor(() => sink.Last == (Screen, (byte)40), "The new brightness applies on wake.");
    }

    [TestMethod]
    public void FirmwareWithoutTimeoutSetting_DoesNotStopTheEffect()
    {
        var sink = new RecordingSink { TimeoutFails = true };
        using var engine = Create(sink);
        engine.SetIdleTimeoutSeconds(30);
        engine.StartEffect(CustomEffectMode.RainbowCycle, 80, 50);
        WaitFor(() => sink.Writes.Count > 5, "The effect must keep running.");
        Assert.IsTrue(engine.IsRunning);
        engine.StopAndWait();
        int stopped = sink.Writes.Count;
        Thread.Sleep(300);
        Assert.HasCount(stopped, sink.Writes);
    }

    [TestMethod]
    public void RestingEffect_RepeatsAnUnchangedFrameOnlyOncePerSecond()
    {
        var sink = new RecordingSink();
        using var engine = Create(sink);
        engine.StartEffect(CustomEffectMode.ReactiveTyping, 80, 50);
        Thread.Sleep(1700);
        Assert.IsTrue(sink.Writes.Count is >= 1 and <= 3, $"{sink.Writes.Count} writes for a frame that never changed.");
    }

    [TestMethod]
    public void ConcurrentStarts_LeaveOneLoopThatStops()
    {
        var sink = new RecordingSink();
        using var engine = Create(sink);
        Parallel.For(0, 16, i => engine.StartEffect(i % 2 == 0 ? CustomEffectMode.RainbowCycle : CustomEffectMode.PlasmaOrb, 80, 50));
        Assert.IsTrue(engine.IsRunning);
        engine.StopAndWait();
        int stopped = sink.Writes.Count;
        Thread.Sleep(400);
        Assert.HasCount(stopped, sink.Writes, "A forgotten loop is still writing.");
    }

    [TestMethod]
    public void Dispose_LeavesTheUserColorInsteadOfTheLastFrame()
    {
        var sink = new RecordingSink();
        var engine = Create(sink);
        engine.ActiveBrushColor = Color.FromArgb(1, 2, 3);
        engine.StartEffect(CustomEffectMode.GlitchStorm, 70, 50);
        WaitFor(() => !sink.Writes.IsEmpty, "First frame.");
        engine.Dispose();
        Assert.AreEqual((Color.FromArgb(1, 2, 3), (byte)70), sink.Last);
        int writes = sink.Writes.Count;
        engine.StartEffect(CustomEffectMode.RainbowCycle, 70, 50);
        Thread.Sleep(100);
        Assert.HasCount(writes, sink.Writes, "A disposed engine must not start.");
    }

    [TestMethod]
    public void StaticFlash_OvertakenByANewerWrite_RestoresTheLighting()
    {
        var sink = new RecordingSink();
        using var engine = Create(sink);
        using var restored = new ManualResetEventSlim();
        // The newer write lands while the flash is being sent.
        sink.OnWrite = _ => engine.Stop();
        engine.TriggerModeFlash(Color.Red, restoreAfterStatic: restored.Set);
        Assert.IsTrue(restored.Wait(TimeSpan.FromSeconds(10)), "The flash color would stay on the keyboard.");
    }

    [TestMethod]
    public void ShouldDispatchFrame_KeepsTheWriteLimitAndSkipsRepeats()
    {
        Color[] a = [Color.Red, Color.Red, Color.Red, Color.Red];
        Color[] b = [Color.Red, Color.Red, Color.Red, Color.Blue];
        bool Decide(Color[] frame, byte brightness, int sent, double elapsed, bool force = false, double refresh = 1000) =>
            CustomLightingEffectsEngine.ShouldDispatchFrame(frame, brightness, a, sent, elapsed, 70, refresh, force);

        Assert.IsTrue(Decide(a, 50, -1, 0), "First frame.");
        Assert.IsFalse(Decide(b, 50, 50, 69), "Changed, but too early.");
        Assert.IsTrue(Decide(b, 50, 50, 70));
        Assert.IsTrue(Decide(a, 60, 50, 70), "Brightness alone counts as a change.");
        Assert.IsFalse(Decide(a, 50, 50, 999));
        Assert.IsTrue(Decide(a, 50, 50, 1000));
        Assert.IsFalse(Decide(a, 50, 50, 1e9, refresh: double.PositiveInfinity));
        Assert.IsTrue(Decide(a, 50, 50, 0, force: true));
    }

    [TestMethod]
    public void PoliceStrobe_ShowsBothColorsAtEverySpeed()
    {
        const int frameMs = 28;
        for (int speed = 0; speed <= 100; speed++)
        {
            int throttle = Math.Max(80, 220 - (int)(speed * 1.4));
            int phase = (throttle + frameMs - 1) / frameMs;
            var seen = new HashSet<bool>();
            var frame = new Color[4];
            for (int n = 1; n < phase * 6; n += phase)
            {
                CustomLightingEffectsEngine.GeneratePoliceStrobeFrame(frame, n, phase);
                seen.Add(frame[0].B == 255);
            }
            Assert.HasCount(2, seen, $"Speed {speed} never changes color on the keyboard.");
        }
    }

    [TestMethod]
    public void MissingController_IsSearchedLessOftenAfterStartup()
    {
        Assert.AreEqual(Stopwatch.Frequency, EnekRgbClient.MissingBackoffTicks(1));
        Assert.AreEqual(Stopwatch.Frequency, EnekRgbClient.MissingBackoffTicks(15));
        Assert.AreEqual(30 * Stopwatch.Frequency, EnekRgbClient.MissingBackoffTicks(16));
    }

    [TestMethod]
    public void EcHidReply_IsMatchedToItsRequest()
    {
        byte[] request = AcerEcHidProtocol.ModeRequest();
        var mode = new EcHidReply(AcerEcHidProtocol.StatusDone, (ushort)EcHidCommand.Mode, []);
        var status = new EcHidReply(AcerEcHidProtocol.StatusDone, (ushort)EcHidCommand.Status, []);
        Assert.IsTrue(AcerEcHidProtocol.Answers(mode, request));
        Assert.IsFalse(AcerEcHidProtocol.Answers(status, request));
    }
}
