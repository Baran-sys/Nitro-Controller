using NitroController.Core.Hardware;

namespace NitroController.Tests;

[TestClass]
public class AcerModelDisplayNameTests
{
    [TestMethod]
    [DataRow("Nitro AN515-58", "Nitro AN515-58")]
    [DataRow("  Predator PHN16-73 ", "Predator PHN16-73")]
    [DataRow("To Be Filled By O.E.M.", "")]
    [DataRow("System Product Name", "")]
    [DataRow(null, "")]
    public void ModelDisplayName_HidesFirmwarePlaceholders(string? product, string expected) =>
        Assert.AreEqual(expected, AcerModel.FormatDisplayName(product));
}
