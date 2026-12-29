using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using NitroController.Core.Configuration;

namespace NitroController.Frontend.Services;

/// <summary>
/// Prepares C:\ProgramData\Nitro-Controller. The boot lighting task runs as SYSTEM and writes its log there, so only
/// administrators may change the folder: otherwise a link placed in it could send those writes to any file.
/// </summary>
internal static class DataFolderSetup
{
    internal const string FolderName = "Nitro-Controller";

    /// <summary>Must run before the first log line, because the log path is fixed from then on.</summary>
    internal static void UseSharedFolder()
    {
        string root = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        DataFolder.Current = Prepare(root, out string? note);
        if (note is not null) AppLogger.Error($"[Startup] {note}");
    }

    /// <summary>Returns the folder, or null when it cannot be made safe; files then stay next to the exe.</summary>
    internal static string? Prepare(string root, out string? note)
    {
        note = null;
        string path = Path.Combine(root, FolderName);
        try
        {
            if ((Directory.Exists(path) || File.Exists(path)) && !AdminOnlyPath.IsProtectedFolder(path))
            {
                // Every user can create folders in ProgramData, so this one may have been put there by anyone.
                string aside = $"{path}.untrusted-{Guid.NewGuid():N}";
                Directory.Move(path, aside);
                note = $"'{path}' could be changed without administrator rights; it was renamed to '{aside}'.";
            }
            if (!Directory.Exists(path)) new DirectoryInfo(path).Create(Rules());
            // Creating a folder that has just appeared succeeds without applying the rules, so look again.
            if (AdminOnlyPath.IsProtectedFolder(path)) return path;
            note = $"'{path}' is not protected; settings and logs stay next to the app.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or System.Security.SecurityException or PrivilegeNotHeldException)
        {
            note = $"'{path}' cannot be used, settings and logs stay next to the app: {ex.Message}";
        }
        return null;
    }

    private static DirectorySecurity Rules()
    {
        var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.SetOwner(administrators);
        Allow(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl);
        Allow(administrators, FileSystemRights.FullControl);
        Allow(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.ReadAndExecute);
        return security;

        void Allow(SecurityIdentifier sid, FileSystemRights rights) => security.AddAccessRule(new FileSystemAccessRule(sid, rights,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
    }
}
