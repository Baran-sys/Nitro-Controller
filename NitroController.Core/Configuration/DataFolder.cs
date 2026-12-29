namespace NitroController.Core.Configuration;

/// <summary>
/// The folder for settings and logs, the same one wherever the app is started from. The app chooses it before
/// anything else runs. While it is not set, as in the tests, files stay next to the exe as in older versions.
/// </summary>
public static class DataFolder
{
    public static string? Current { get; set; }
}
