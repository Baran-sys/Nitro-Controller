using NitroController.Frontend.Services;

namespace NitroController.Tests;

[TestClass]
public sealed class LatestRequestTests
{
    [TestMethod]
    public async Task OnlyTheNewestChoiceReportsBack_AndOvertakenOnesAreSkipped()
    {
        var requests = new LatestRequest();
        using var firstStarted = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var ran = new List<string>();
        string Slow(string key)
        {
            ran.Add(key);
            firstStarted.Set();
            Assert.IsTrue(release.Wait(10000));
            return key;
        }

        var first = requests.RunAsync(() => Slow("Music"));
        Assert.IsTrue(firstStarted.Wait(10000));
        var second = requests.RunAsync(() => Slow("Voice"));
        int beforeLast = requests.Version;
        var last = requests.RunAsync(() => Slow("Movies"));
        Assert.IsTrue(requests.IsBusy);
        Assert.AreNotEqual(beforeLast, requests.Version);
        release.Set();

        Assert.IsFalse((await first).IsNewest);
        Assert.IsFalse((await second).IsNewest);
        Assert.AreEqual((true, "Movies"), await last);
        CollectionAssert.AreEqual(new[] { "Music", "Movies" }, ran);
        Assert.IsFalse(requests.IsBusy);
    }

    [TestMethod]
    public async Task AFailedRequest_DoesNotBlockTheNext()
    {
        var requests = new LatestRequest();
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => requests.RunAsync<int>(() => throw new InvalidOperationException()));
        Assert.IsFalse(requests.IsBusy);
        Assert.AreEqual((true, 7), await requests.RunAsync(() => 7));
    }
}
