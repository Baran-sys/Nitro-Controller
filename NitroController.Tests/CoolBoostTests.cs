using System.Reflection;
using System.Runtime.CompilerServices;
using NitroController.Core.Configuration;
using NitroController.Core.Hardware;
using NitroController.Core.Services;
using NitroController.Frontend.Services;
using NitroController.Frontend.ViewModels;
using NitroController.Mode;

namespace NitroController.Tests;

[TestClass]
[DoNotParallelize]
public class CoolBoostTests
{
    private const string Confirmed = "Nitro AN515-57";

    [TestMethod]
    [DataRow("Nitro AN515-45", CoolBoostSupport.Supported)]
    [DataRow("Nitro AN515-57", CoolBoostSupport.Supported)]
    [DataRow("Nitro AN515-44", CoolBoostSupport.Unconfirmed)]
    [DataRow("Nitro AN517-54", CoolBoostSupport.Unconfirmed)]
    [DataRow("Nitro AN515-58", CoolBoostSupport.NotSupported)]
    [DataRow("Predator PHN16-71", CoolBoostSupport.NotSupported)]
    [DataRow("Nitro AN515-571", CoolBoostSupport.NotSupported)]
    [DataRow("", CoolBoostSupport.NotSupported)]
    [DataRow(null, CoolBoostSupport.NotSupported)]
    public void OnlyConfirmedModelsCount(string? model, CoolBoostSupport expected) =>
        Assert.AreEqual(expected, CoolBoostControl.ForModel(model));

    [TestMethod]
    public void AnswersAreDecodedStrictly()
    {
        Assert.AreEqual(new CoolBoostState(CoolBoostSupport.Supported, false), CoolBoostControl.Decode(0x0000));
        Assert.AreEqual(new CoolBoostState(CoolBoostSupport.Supported, true), CoolBoostControl.Decode(0x0100));
        Assert.AreEqual(CoolBoostSupport.NotSupported, CoolBoostControl.Decode(0xE1).Support);
        Assert.AreEqual(CoolBoostSupport.Unknown, CoolBoostControl.Decode(null).Support);
        Assert.AreEqual(CoolBoostSupport.Unknown, CoolBoostControl.Decode(0x0200).Support);
        Assert.AreEqual(CoolBoostSupport.Unknown, CoolBoostControl.Decode(0xE2).Support);
    }

    [TestMethod]
    public void OtherModels_AreNeitherAskedNorWritten()
    {
        foreach (string model in new[] { "Nitro AN515-58", "Nitro AN515-55", "Predator PHN16-71", "" })
        {
            var firmware = new Firmware();
            var control = new CoolBoostControl(firmware.Send, model);
            Assert.AreNotEqual(CoolBoostSupport.Supported, control.Set(true).Support);
            Assert.IsEmpty(firmware.Calls, model);
        }
    }

    [TestMethod]
    public void Set_WritesTheKnownWordsAndReadsBack()
    {
        var firmware = new Firmware();
        var control = new CoolBoostControl(firmware.Send, Confirmed);

        Assert.AreEqual(new CoolBoostState(CoolBoostSupport.Supported, true), control.Set(true));
        Assert.AreEqual(new CoolBoostState(CoolBoostSupport.Supported, true), control.Set(true));
        Assert.AreEqual(new CoolBoostState(CoolBoostSupport.Supported, false), control.Set(false));

        CollectionAssert.AreEqual(new[] { "SetFunction:10007", "SetFunction:7" }, firmware.Writes);
        Assert.AreEqual("GetFunction:207", firmware.Calls[0]);
    }

    [TestMethod]
    public void NoAnswer_IsUnknownAndNotWritten()
    {
        var firmware = new Firmware { ReadAnswer = _ => null };
        Assert.AreEqual(CoolBoostSupport.Unknown, new CoolBoostControl(firmware.Send, Confirmed).Set(true).Support);
        Assert.IsEmpty(firmware.Writes);
    }

    [TestMethod]
    public void RefusedWrite_CountsAsUnsupportedFromThenOn()
    {
        var firmware = new Firmware { WriteAnswer = 0xE1 };
        var control = new CoolBoostControl(firmware.Send, Confirmed);

        Assert.AreEqual(CoolBoostSupport.NotSupported, control.Set(true).Support);
        Assert.AreEqual(CoolBoostSupport.NotSupported, control.Read().Support);
        control.Set(true);
        Assert.HasCount(1, firmware.Writes);
    }

    [TestMethod]
    public void FailedWrite_IsUnknown()
    {
        var firmware = new Firmware { WriteAnswer = null };
        Assert.AreEqual(CoolBoostSupport.Unknown, new CoolBoostControl(firmware.Send, Confirmed).Set(true).Support);
    }

    [TestMethod]
    public void WithoutAChoice_TheFirmwareIsLeftAlone() => WithSettings(FanControlMode.Auto, null, hardware =>
    {
        var vm = Create(hardware);
        Run(vm, "SyncCoolBoost");
        Assert.IsEmpty(hardware.Requests);
    });

    [TestMethod]
    [DataRow(FanControlMode.Auto, true)]
    [DataRow(FanControlMode.Max, false)]
    [DataRow(FanControlMode.Custom, false)]
    public void TheChoiceAppliesOnlyInAuto(FanControlMode mode, bool expected) => WithSettings(mode, true, hardware =>
    {
        var vm = Create(hardware);
        Run(vm, "SyncCoolBoost");
        CollectionAssert.AreEqual(new[] { expected }, hardware.Requests);
        Assert.IsTrue(ConfigurationService.Instance.GetCurrent().Fans.CoolBoost);
    });

    [TestMethod]
    public void RestoringTheFanMode_RestoresTheChoice() => WithSettings(FanControlMode.Auto, true, hardware =>
    {
        var vm = Create(hardware);
        Run(vm, "RestoreFanMode");
        CollectionAssert.AreEqual(new[] { true }, hardware.Requests);
    });

    [TestMethod]
    public void SleepAndExit_BlockWrites() => WithSettings(FanControlMode.Auto, true, hardware =>
    {
        var vm = Create(hardware);
        vm.ReleaseFansForSuspend();
        Run(vm, "SyncCoolBoost");
        Assert.IsEmpty(hardware.Requests);

        vm.AllowFansAfterResume();
        Run(vm, "SyncCoolBoost");
        Assert.HasCount(1, hardware.Requests);

        vm.ReleaseFansForExit();
        Run(vm, "SyncCoolBoost");
        Assert.HasCount(1, hardware.Requests);
    });

    [TestMethod]
    [DataRow(FanControlMode.Custom, true)]
    [DataRow(FanControlMode.Max, true)]
    [DataRow(FanControlMode.Custom, false)]
    public void Exit_GivesTheChoiceBackToAuto(FanControlMode mode, bool choice) => WithSettings(mode, choice, hardware =>
    {
        var vm = Create(hardware);
        Run(vm, "SyncCoolBoost");
        CollectionAssert.AreEqual(new[] { false }, hardware.Requests);

        vm.ReleaseFansForExit();
        vm.ReleaseFansForExit();
        CollectionAssert.AreEqual(choice ? new[] { false, true } : new[] { false }, hardware.Requests);
    });

    [TestMethod]
    public void Calibration_RunsWithoutIt() => WithSettings(FanControlMode.Auto, true, hardware =>
    {
        var vm = Create(hardware);
        Set(vm, "_calibratingFans", true);
        Run(vm, "SyncCoolBoost");
        CollectionAssert.AreEqual(new[] { false }, hardware.Requests);
    });

    [TestMethod]
    public void CalibrationCancelledAtItsStart_BringsItBack() => WithSettings(FanControlMode.Auto, true, hardware =>
    {
        hardware.HasDirectEc = true;
        var vm = Create(hardware);
        var result = vm.RunFanCalibrationAsync(cancellationToken: new CancellationToken(canceled: true)).GetAwaiter().GetResult();
        Assert.AreEqual(FanCalibrationStatus.Cancelled, result.Status);
        CollectionAssert.AreEqual(new[] { false, true }, hardware.Requests);
    });

    [TestMethod]
    public void FailedChange_KeepsTheEarlierChoice() => WithSettings(FanControlMode.Auto, false, hardware =>
    {
        hardware.Answer = _ => new CoolBoostState(CoolBoostSupport.Unknown);
        var vm = Create(hardware);
        Assert.IsNotNull(vm.ApplyCoolBoostChoice(true));
        Assert.IsFalse(ConfigurationService.Instance.GetCurrent().Fans.CoolBoost);

        hardware.Answer = null;
        Assert.IsNull(vm.ApplyCoolBoostChoice(true));
        Assert.IsTrue(ConfigurationService.Instance.GetCurrent().Fans.CoolBoost);
    });

    [TestMethod]
    [DataRow(CoolBoostSupport.Supported, true)]
    [DataRow(CoolBoostSupport.Unconfirmed, false)]
    [DataRow(CoolBoostSupport.Unknown, false)]
    [DataRow(CoolBoostSupport.NotSupported, false)]
    public async Task OnlySupportedIsClickable(CoolBoostSupport support, bool clickable)
    {
        var hardware = new FakeHardware { Current = new CoolBoostState(support, true) };
        var vm = Create(hardware);
        Set(vm, "_coolBoostRequests", new LatestRequest());
        await vm.RefreshCoolBoostAsync();
        Assert.AreEqual(clickable, vm.CanUseCoolBoost);
        Assert.IsEmpty(hardware.Requests);
        if (!clickable)
        {
            Assert.IsFalse(vm.IsCoolBoostOn);
            vm.IsCoolBoostOn = true;
            Assert.IsFalse(((LatestRequest)Get(vm, "_coolBoostRequests")!).IsBusy);
            Assert.IsEmpty(hardware.Requests);
        }
    }

    private static void WithSettings(FanControlMode mode, bool? choice, Action<FakeHardware> test)
    {
        var store = ConfigurationService.Instance;
        var original = store.GetCurrent();
        try
        {
            store.Update(cfg =>
            {
                cfg.Fans.CoolBoost = choice;
                cfg.Fans.Balanced.ControlMode = (int)mode;
            });
            test(new FakeHardware());
        }
        finally { store.Save(original); }
    }

    private static MainViewModel Create(FakeHardware hardware)
    {
        var vm = (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));
        Set(vm, "_hw", hardware);
        Set(vm, "_dispatcher", System.Windows.Threading.Dispatcher.CurrentDispatcher);
        Set(vm, "_fanControlGate", new object());
        Set(vm, "_fanFollower", new FanCurveFollower());
        Set(vm, "_runningFanProfileMode", (byte)1);
        vm.FanWriteBackoffMs = [0, 0, 0];
        return vm;
    }

    private static FieldInfo Field(string name) =>
        typeof(MainViewModel).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static void Set(MainViewModel vm, string field, object value) => Field(field).SetValue(vm, value);
    private static object? Get(MainViewModel vm, string field) => Field(field).GetValue(vm);
    private static void Run(MainViewModel vm, string method) =>
        typeof(MainViewModel).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(vm, null);

    private sealed class Firmware
    {
        private bool _on;
        public readonly List<string> Calls = [];
        public string[] Writes => Calls.Where(call => call.StartsWith("Set", StringComparison.Ordinal)).ToArray();
        public Func<bool, ulong?> ReadAnswer = on => on ? 0x100ul : 0ul;
        public ulong? WriteAnswer = 0;

        public ulong? Send(string method, ulong input)
        {
            Calls.Add($"{method}:{input:X}");
            if (method == "GetFunction") return ReadAnswer(_on);
            if (WriteAnswer == 0) _on = (input >> 16) == 1;
            return WriteAnswer;
        }
    }

    private sealed class FakeHardware : MockHardwareService, IHardwareService
    {
        public readonly List<bool> Requests = [];
        public CoolBoostState Current = new(CoolBoostSupport.Supported);
        public Func<bool, CoolBoostState>? Answer;
        public bool HasDirectEc;
        bool IHardwareService.IsDirectEcFanControlSupported => HasDirectEc;
        bool IHardwareService.RestoreDirectEcFansToAuto() => HasDirectEc;
        public CoolBoostState ReadCoolBoost() => Current;
        public CoolBoostState SetCoolBoost(bool enabled)
        {
            Requests.Add(enabled);
            return Answer?.Invoke(enabled) ?? (Current = Current with { Enabled = enabled });
        }
    }
}
