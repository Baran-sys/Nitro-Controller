using System.Reflection;
using System.Runtime.CompilerServices;
using NitroController.Core.Services;
using NitroController.Frontend.Services;
using NitroController.Frontend.ViewModels;

namespace NitroController.Tests;

[TestClass]
[DoNotParallelize]
public class LcdOverdriveRequestTests
{
    [TestMethod]
    public async Task QuickTogglesEndOnTheLastChoice()
    {
        var hardware = new SlowFirstWrite();
        var store = NitroController.Core.Configuration.ConfigurationService.Instance;
        var original = store.GetCurrent();
        try
        {
            var vm = (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));
            void Set(string field, object value) =>
                typeof(MainViewModel).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(vm, value);
            var requests = new LatestRequest();
            Set("_hw", hardware);
            Set("_lcdOverdriveRequests", requests);
            Set("_isLcdOverdriveSupported", true);

            vm.IsLcdOverdriveEnabled = true;
            Assert.IsTrue(hardware.FirstStarted.Wait(5000));
            vm.IsLcdOverdriveEnabled = false;
            await Task.Delay(50);
            hardware.ReleaseFirst.Set();
            for (int i = 0; i < 200 && requests.IsBusy; i++) await Task.Delay(10);

            CollectionAssert.AreEqual(new[] { true, false }, hardware.Completed);
        }
        finally { store.Save(original); }
    }

    private sealed class SlowFirstWrite : MockHardwareService, IHardwareService
    {
        public readonly ManualResetEventSlim FirstStarted = new(), ReleaseFirst = new();
        public readonly List<bool> Completed = new();
        public new bool SetLcdOverdrive(bool enable)
        {
            if (enable) { FirstStarted.Set(); ReleaseFirst.Wait(5000); }
            lock (Completed) Completed.Add(enable);
            return true;
        }
    }
}
