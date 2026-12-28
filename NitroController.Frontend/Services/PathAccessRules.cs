namespace NitroController.Frontend.Services;

/// <summary>One access rule of a file or folder, without any Windows types so the policy can be tested anywhere.</summary>
internal readonly record struct PathAccessEntry(string Sid, int AccessMask, bool Allow, bool InheritOnly);

/// <summary>Decides from the owner and access rules whether only administrators and Windows can change a path.</summary>
internal static class PathAccessRules
{
    internal const string SystemSid = "S-1-5-18";
    internal const string AdministratorsSid = "S-1-5-32-544";
    internal const string TrustedInstallerSid = "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";
    private const string CreatorOwnerSid = "S-1-3-0";

    // Only bits that change something. FileSystemRights.Modify and FullControl must not be used here: they
    // also contain the read bits that every user has on Program Files, so every folder would look unsafe.
    private const int WriteData = 0x2, AppendData = 0x4, WriteExtendedAttributes = 0x10, DeleteChildren = 0x40,
        WriteAttributes = 0x100, Delete = 0x10000, ChangePermissions = 0x40000, TakeOwnership = 0x80000,
        GenericAll = 0x10000000, GenericWrite = 0x40000000;
    private const int ChangeMask = WriteData | AppendData | WriteExtendedAttributes | DeleteChildren | WriteAttributes
        | Delete | ChangePermissions | TakeOwnership | GenericAll | GenericWrite;

    internal static bool OnlyAdministratorsCanChange(string? ownerSid, IEnumerable<PathAccessEntry> entries)
    {
        // The owner can always rewrite the access rules.
        if (!IsAdministrative(ownerSid)) return false;
        foreach (PathAccessEntry entry in entries)
        {
            if (!entry.Allow || (entry.AccessMask & ChangeMask) == 0 || IsAdministrative(entry.Sid)) continue;
            // Applies to whoever creates a child here, and only administrators can.
            if (entry.InheritOnly && entry.Sid == CreatorOwnerSid) continue;
            return false;
        }
        return true;
    }

    private static bool IsAdministrative(string? sid) => sid is SystemSid or AdministratorsSid or TrustedInstallerSid;
}
