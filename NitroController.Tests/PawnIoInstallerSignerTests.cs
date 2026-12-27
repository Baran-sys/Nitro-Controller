using NitroController.Frontend.Services;

namespace NitroController.Tests;

[TestClass]
public sealed class PawnIoInstallerSignerTests
{
    [TestMethod]
    [DataRow("E=admin@namazso.eu, CN=namazso.eu, O=namazso, L=Debrecen, C=HU", true)]
    [DataRow("CN=namazso, O=Someone Else, C=HU", false)]
    [DataRow("CN=Contoso, O=\"namazso, Inc.\", C=US", false)]
    [DataRow("CN=\"x, O=namazso\", O=Contoso", false)]
    [DataRow("", false)]
    [DataRow("not a name", false)]
    public void PawnIoInstaller_MustBeSignedByItsAuthor(string subject, bool expected) =>
        Assert.AreEqual(expected, PawnIoInstallerSigner.IsExpected(subject));
}
