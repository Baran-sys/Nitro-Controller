using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;

namespace NitroController.Frontend.Services;

/// <summary>
/// Files and folders that programs without administrator rights cannot change. This app runs elevated, so
/// anything it executes or hands to an elevated tool must come from such a place.
/// </summary>
internal static class AdminOnlyPath
{
    /// <summary>Full path of a Windows tool. A bare name would be searched next to this exe first.</summary>
    internal static string SystemTool(string fileName) => Path.Combine(Environment.SystemDirectory, fileName);

    /// <summary>True when the file and every folder up to <paramref name="root"/> can only be changed by administrators.</summary>
    internal static bool IsProtected(string filePath, string root)
    {
        try
        {
            root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            var file = new FileInfo(filePath);
            if (!file.Exists || !IsProtected(file, file.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner)))
                return false;
            for (DirectoryInfo? folder = file.Directory; folder is not null; folder = folder.Parent)
            {
                if (!IsProtected(folder, folder.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner)))
                    return false;
                if (string.Equals(Path.TrimEndingDirectorySeparator(folder.FullName), root, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }
        catch (Exception ex)
        {
            AppLogger.Ignored(ex);
            return false;
        }
    }

    /// <summary>True when the folder is a real folder that only administrators can change. Its parents are not checked.</summary>
    internal static bool IsProtectedFolder(string path)
    {
        try
        {
            var folder = new DirectoryInfo(path);
            return folder.Exists && IsProtected(folder, folder.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return false; // Not logged: this runs before the place of the log is known.
        }
    }

    private static bool IsProtected(FileSystemInfo item, FileSystemSecurity security)
    {
        // A link's own rules say nothing about the place it leads to.
        if ((item.Attributes & FileAttributes.ReparsePoint) != 0) return false;
        var entries = security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .Select(rule => new PathAccessEntry(rule.IdentityReference.Value, (int)rule.FileSystemRights,
                rule.AccessControlType == AccessControlType.Allow,
                (rule.PropagationFlags & PropagationFlags.InheritOnly) != 0));
        return PathAccessRules.OnlyAdministratorsCanChange(security.GetOwner(typeof(SecurityIdentifier))?.Value, entries);
    }

    /// <summary>
    /// Creates a new folder that only administrators can open. The user's own temp folder is not enough:
    /// a file there can be swapped between writing or checking it and using it.
    /// </summary>
    internal static TemporaryFolder CreateTemporaryFolder()
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        Allow(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null));

        using var identity = WindowsIdentity.GetCurrent();
        var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        if (new WindowsPrincipal(identity).IsInRole(administrators))
        {
            Allow(administrators);
            security.SetOwner(administrators);
        }
        else
        {
            Allow(identity.User!); // Not elevated, as in the tests: there is no higher right to protect.
        }

        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            $"Nitro-Controller-{Guid.NewGuid():N}");
        new DirectoryInfo(path).Create(security); // Created with these rules, never open even for a moment.
        return new TemporaryFolder(path);

        void Allow(SecurityIdentifier sid) => security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
    }

    internal sealed class TemporaryFolder(string path) : IDisposable
    {
        internal string Combine(string fileName) => Path.Combine(path, fileName);

        public void Dispose()
        {
            try { Directory.Delete(path, recursive: true); }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
        }
    }
}
