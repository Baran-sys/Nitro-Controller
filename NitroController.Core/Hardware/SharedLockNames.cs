namespace NitroController.Core.Hardware;

/// <summary>Names of the locks shared by every process that uses the same hardware.</summary>
internal static class SharedLockNames
{
    public const string MachineScope = @"Global\";

    /// <summary>
    /// Tests use a scope of their own. They drive simulated hardware, and holding the real lock kept a running
    /// app on the same laptop from writing its fan levels.
    /// </summary>
    public static string Scope { get; set; } = MachineScope;

    public static string For(string name) => Scope + name;
}
