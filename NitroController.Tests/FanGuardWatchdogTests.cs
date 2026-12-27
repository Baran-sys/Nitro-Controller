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
}
