using System.Windows.Threading;
using NitroController.Core.Services;
using NitroController.Frontend.ViewModels;

namespace NitroController.Tests;

[TestClass]
[DoNotParallelize]
public class UsbChargingRetryTests
{
    private sealed class UsbHardware : MockHardwareService, IHardwareService
    {
        public bool Refuses;
        public readonly ManualResetEventSlim WriteTried = new();
        void IHardwareService.SetUsbChargingLevel(int percent)
        {
            WriteTried.Set();
            if (Refuses) throw new InvalidOperationException("refused");
            SetUsbChargingLevel(percent);
        }
    }

    [TestMethod]
    public void OneRefusedWrite_KeepsTheSettingUsable() => RunWithDispatcher(async () =>
    {
        var hw = new UsbHardware();
        var vm = new MainViewModel(hw);
        int first = vm.UsbChargingCutoffPercent == 10 ? 20 : 10;
        await vm.SetUsbChargingAsync(first);
        Assert.AreEqual(first, vm.UsbChargingCutoffPercent);

        hw.Refuses = true;
        await vm.SetUsbChargingAsync(30);
        Assert.AreEqual(first, vm.UsbChargingCutoffPercent);
        Assert.IsTrue(vm.CanChangeUsbCharging);

        hw.Refuses = false;
        await vm.SetUsbChargingAsync(30);
        Assert.AreEqual(30, vm.UsbChargingCutoffPercent);
        Assert.AreEqual(string.Empty, vm.UsbChargingStatus);
    });

    [TestMethod]
    public void ALaptopWithoutTheFeature_StillShowsItAsUnavailable() => RunWithDispatcher(async () =>
    {
        var vm = new MainViewModel(new UsbHardware { Refuses = true });
        await vm.SetUsbChargingAsync(vm.UsbChargingCutoffPercent == 10 ? 20 : 10);
        Assert.IsFalse(vm.CanChangeUsbCharging);
    });

    [TestMethod]
    public void TheResultIsInPlaceWhenTheCallReturns_EvenIfTheWriteFinishesFirst() => RunWithDispatcher(async () =>
    {
        var hw = new UsbHardware { Refuses = true };
        var vm = new MainViewModel(hw);
        hw.WriteTried.Reset();
        // The awaiting code runs before anything the write queued for the window.
        SynchronizationContext.SetSynchronizationContext(
            new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher, DispatcherPriority.Send));
        Task write = vm.SetUsbChargingAsync(vm.UsbChargingCutoffPercent == 10 ? 20 : 10);
        Assert.IsTrue(hw.WriteTried.Wait(TimeSpan.FromSeconds(30)));
        Thread.Sleep(200);
        await write;
        Assert.IsFalse(vm.CanChangeUsbCharging);
        Assert.AreNotEqual(string.Empty, vm.UsbChargingStatus);
    });

    private static void RunWithDispatcher(Func<Task> body)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.BeginInvoke(async () =>
            {
                try { await body(); }
                catch (Exception ex) { failure = ex; }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(90)), "CLI command timed out.");
        if (failure is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
    }
}
