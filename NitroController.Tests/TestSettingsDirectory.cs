namespace NitroController.Tests;

/// <summary>Keep singleton app settings out of build output and user configuration files.</summary>
[TestClass]
public sealed class TestSettingsDirectory
{
    private static string _originalDirectory = null!;
    private static string _settingsDirectory = null!;

    [AssemblyInitialize]
    public static void Initialize(TestContext context)
    {
        NitroController.Core.Hardware.SharedLockNames.Scope = @"Local\NitroControllerTests-" + Guid.NewGuid().ToString("N") + "-";
        // The tests must not change the power plan or power mode of the computer they run on.
        NitroController.Mode.WindowsPowerPlans.WritesBlocked = true;
        _originalDirectory = Directory.GetCurrentDirectory();
        _settingsDirectory = Path.Combine(Path.GetTempPath(), "NitroControllerTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_settingsDirectory);
        Directory.SetCurrentDirectory(_settingsDirectory);
        // Fix the path now: opened first after Cleanup, it would leave a file next to the tests, which later runs would share.
        _ = NitroController.Core.Configuration.ConfigurationService.Instance;
    }

    [AssemblyCleanup]
    public static void Cleanup()
    {
        Directory.SetCurrentDirectory(_originalDirectory);
        // Only remove this run's explicitly created directory, never an app settings folder.
        string tempRoot = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string settingsPath = Path.GetFullPath(_settingsDirectory);
        if (settingsPath.StartsWith(tempRoot, StringComparison.OrdinalIgnoreCase) &&
            Path.GetFileName(settingsPath).StartsWith("NitroControllerTests-", StringComparison.Ordinal) &&
            Directory.Exists(settingsPath))
            DeleteWhenUnused(settingsPath);
    }

    // A background save from the last test, or a virus scan, can hold a file here for a moment.
    private static void DeleteWhenUnused(string path)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { Directory.Delete(path, recursive: true); return; }
            catch (DirectoryNotFoundException) { return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt >= 20) return; // The folder then stays behind in the temp directory.
                Thread.Sleep(100);
            }
        }
    }
}
