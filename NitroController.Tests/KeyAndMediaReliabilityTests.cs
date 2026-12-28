using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using NitroController.Core.Audio;
using NitroController.Core.Input;
using NitroController.Frontend.Services;
using ReadOutcome = NitroController.HidModeKeyWatcher.ReadOutcome;

namespace NitroController.Tests;

[TestClass]
[DoNotParallelize] // The learned key and the Win lock are shared by the whole app.
public sealed class KeyAndMediaReliabilityTests
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    private const uint ScanPredator = 0x75, ScanMode = 0x85;

    /// <summary>Feeds key events to a hook that is not installed in Windows.</summary>
    private sealed class FakeKeyboard
    {
        public readonly KeyboardHook Hook = (KeyboardHook)RuntimeHelpers.GetUninitializedObject(typeof(KeyboardHook));
        public int Opened, ModePresses;
        public readonly List<int> Numbers = [];
        private readonly MethodInfo _callback = typeof(KeyboardHook).GetMethod("HookCallback", Private)!;

        public FakeKeyboard()
        {
            Set("_seenUnknownOemKeys", new HashSet<ulong>());
            Set("_onPredatorSensePressed", (Action)(() => Opened++));
            Set("_onModeKeyPressed", (Action)(() => ModePresses++));
            Set("_onPredatorNumberPressed", (Action<int>)Numbers.Add);
        }

        public void Set(string field, object value) => typeof(KeyboardHook).GetField(field, Private)!.SetValue(Hook, value);

        public bool Down(uint vk, uint scan) => IsSwallowed(vk, scan, 0x100);
        public bool Up(uint vk, uint scan) => IsSwallowed(vk, scan, 0x101);

        private bool IsSwallowed(uint vk, uint scan, int message)
        {
            IntPtr data = Marshal.AllocHGlobal(24);
            try
            {
                for (int i = 0; i < 24; i += 8) Marshal.WriteInt64(data, i, 0);
                Marshal.WriteInt32(data, 0, (int)vk);
                Marshal.WriteInt32(data, 4, (int)scan);
                return (IntPtr)_callback.Invoke(Hook, [0, (IntPtr)message, data])! == 1;
            }
            finally { Marshal.FreeHGlobal(data); }
        }
    }

    [TestCleanup]
    public void ResetSharedState()
    {
        KeyboardHook.WinKeyLocked = false;
        KeyboardHook.CustomModeKeyScanCode = null;
        KeyboardHook.CustomModeKeyVkCode = null;
    }

    [TestMethod]
    public void HeldKey_TellsRepeatsFromPresses_AndRecoversFromAMissedRelease()
    {
        var key = new HeldKey();
        Assert.IsTrue(key.Press(10_000));
        Assert.IsFalse(key.Press(11_000), "The slowest auto-repeat starts after one second.");
        Assert.IsFalse(key.Press(11_033));
        Assert.IsTrue(key.Press(60_000), "Without a repeat for this long, the release was missed.");
        key.Release();
        Assert.IsTrue(key.Press(60_001));
    }

    [TestMethod]
    public void MissedPredatorRelease_DoesNotTurnTypedNumbersIntoModeSwitches()
    {
        var keyboard = new FakeKeyboard();
        keyboard.Down(0xFF, ScanPredator); // Released on the lock screen: no key-up arrives.
        var longAgo = new HeldKey();
        longAgo.Press(Environment.TickCount64 - KeyboardHook.PredatorHoldLimitMs - 1000);
        keyboard.Set("_predatorKey", longAgo);

        Assert.IsFalse(keyboard.Down(0x31, 0x02));
        Assert.IsFalse(keyboard.Up(0x31, 0x02));
        Assert.IsEmpty(keyboard.Numbers);

        Assert.IsTrue(keyboard.Down(0xFF, ScanPredator));
        Assert.IsTrue(keyboard.Down(0x32, 0x03));
        CollectionAssert.AreEqual(new[] { 2 }, keyboard.Numbers);
    }

    [TestMethod]
    public void NumberHeldBeforeThePredatorKey_IsStillReleasedForOtherApps()
    {
        var keyboard = new FakeKeyboard();
        Assert.IsFalse(keyboard.Down(0x31, 0x02));
        Assert.IsTrue(keyboard.Down(0xFF, ScanPredator));
        Assert.IsFalse(keyboard.Up(0x31, 0x02));
    }

    [TestMethod]
    public void HeldKeysAreForgotten_WhenTheHookIsInstalledAgain()
    {
        var keyboard = new FakeKeyboard();
        keyboard.Down(0xFF, ScanMode);
        keyboard.Down(0xFF, ScanMode); // auto-repeat
        Assert.AreEqual(1, keyboard.ModePresses);
        keyboard.Hook.ForgetHeldKeys();
        keyboard.Down(0xFF, ScanMode);
        Assert.AreEqual(2, keyboard.ModePresses);
    }

    [TestMethod]
    public void SwitchingTheWinLock_NeverLeavesTheWinKeyStuck()
    {
        var keyboard = new FakeKeyboard();
        Assert.IsFalse(keyboard.Down(0x5B, 0x5B));
        KeyboardHook.WinKeyLocked = true;
        Assert.IsFalse(keyboard.Up(0x5B, 0x5B), "Other apps saw it go down.");
        Assert.IsTrue(keyboard.Down(0x5B, 0x5B));
        Assert.IsTrue(keyboard.Up(0x5B, 0x5B));
    }

    [TestMethod]
    public void TeachingAKey_DoesNotRunItUntilItIsPressedAgain()
    {
        var keyboard = new FakeKeyboard();
        using var learned = new ManualResetEventSlim();
        keyboard.Hook.BeginKeyLearn((scan, vk) =>
        {
            KeyboardHook.CustomModeKeyScanCode = scan;
            KeyboardHook.CustomModeKeyVkCode = vk;
            learned.Set();
        });
        Assert.IsTrue(keyboard.Down(0xFF, ScanPredator));
        Assert.IsTrue(learned.Wait(5000));
        Assert.IsTrue(keyboard.Down(0xFF, ScanPredator)); // still held
        Assert.IsTrue(keyboard.Up(0xFF, ScanPredator));
        Assert.AreEqual(0, keyboard.ModePresses);
        Assert.AreEqual(0, keyboard.Opened);

        keyboard.Down(0xFF, ScanPredator);
        Assert.AreEqual(1, keyboard.ModePresses);
    }

    [TestMethod]
    public void TaughtKey_WorksEvenWhenItLooksLikeABrightnessKey()
    {
        KeyboardHook.CustomModeKeyScanCode = 0x58;
        KeyboardHook.CustomModeKeyVkCode = 0x7B; // F12
        var keyboard = new FakeKeyboard();
        Assert.IsTrue(keyboard.Down(0x7B, 0x58));
        Assert.AreEqual(1, keyboard.ModePresses);
        Assert.IsFalse(keyboard.Down(0x7A, 0x57), "F11 stays with the app.");
    }

    [TestMethod]
    public async Task LostHidReader_ComesBackAfterSleep_ButARefusedOneIsLeftAlone()
    {
        var delays = new List<int>();
        async Task<int> RunAsync(params ReadOutcome[] outcomes)
        {
            delays.Clear();
            int reads = 0;
            await HidModeKeyWatcher.KeepReadingAsync(
                () => Task.FromResult(reads++ < outcomes.Length ? outcomes[reads - 1] : ReadOutcome.NeverOpened),
                ms => { delays.Add(ms); return Task.CompletedTask; },
                CancellationToken.None);
            return reads;
        }

        Assert.AreEqual(1, await RunAsync(ReadOutcome.NeverOpened));
        Assert.IsEmpty(delays);

        int tries = HidModeKeyWatcher.ReopenDelaysMs.Length;
        Assert.AreEqual(tries + 1, await RunAsync(ReadOutcome.LostSilent), "It must stop trying in the end.");
        CollectionAssert.AreEqual(HidModeKeyWatcher.ReopenDelaysMs, delays);

        Assert.AreEqual(tries + 3, await RunAsync(ReadOutcome.LostSilent, ReadOutcome.NeverOpened, ReadOutcome.LostAfterReports),
            "Reports prove the device is back, so the waits start over.");
    }

    [TestMethod]
    public void OnePressReportedTwice_CountsOnce()
    {
        long last = -1000;
        Assert.IsTrue(HidModeKeyWatcher.TryTakeTurn(ref last, 80, 5000));
        Assert.IsFalse(HidModeKeyWatcher.TryTakeTurn(ref last, 80, 5079));
        Assert.IsTrue(HidModeKeyWatcher.TryTakeTurn(ref last, 80, 5080));
    }

    [TestMethod]
    public void OnlyANewDefaultMicrophone_MovesTheMuteWatch()
    {
        int moved = 0;
        var changes = new FnFunctionStateWatcher.DefaultMicrophoneChanges(() => moved++);
        changes.OnDefaultDeviceChanged(CoreAudioInterop.ERender, CoreAudioInterop.EConsole, "speakers");
        changes.OnDefaultDeviceChanged(CoreAudioInterop.ECapture, 2, "headset"); // communications role
        Assert.AreEqual(0, moved);
        changes.OnDefaultDeviceChanged(CoreAudioInterop.ECapture, CoreAudioInterop.EConsole, "headset");
        Assert.AreEqual(1, moved);
    }

    [TestMethod]
    public void MediaPlayers_AreOnlyPolledWhileSomethingShowsThem()
    {
        Assert.AreEqual(Timeout.Infinite, MediaSessionService.NextPollDelayMs(autoShow: false, flyoutVisible: false, hasSessions: true));
        Assert.AreEqual(500, MediaSessionService.NextPollDelayMs(autoShow: false, flyoutVisible: true, hasSessions: false));
        Assert.AreEqual(500, MediaSessionService.NextPollDelayMs(autoShow: true, flyoutVisible: false, hasSessions: true));
        Assert.AreEqual(1500, MediaSessionService.NextPollDelayMs(autoShow: true, flyoutVisible: false, hasSessions: false));
    }
}
