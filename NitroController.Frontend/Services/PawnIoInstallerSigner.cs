using System.Security.Cryptography.X509Certificates;

namespace NitroController.Frontend.Services;

/// <summary>
/// A valid signature only says that someone signed the file. The PawnIO installer runs as administrator,
/// so it must be signed by the author of PawnIO.
/// </summary>
internal static class PawnIoInstallerSigner
{
    private const string OrganizationOid = "2.5.4.10";
    private const string ExpectedOrganization = "namazso";

    internal static bool IsExpected(string? certificateSubject)
    {
        if (string.IsNullOrWhiteSpace(certificateSubject)) return false;
        try
        {
            return new X500DistinguishedName(certificateSubject).EnumerateRelativeDistinguishedNames()
                .Any(part => !part.HasMultipleElements
                    && part.GetSingleElementType().Value == OrganizationOid
                    && part.GetSingleElementValue() == ExpectedOrganization);
        }
        catch (System.Security.Cryptography.CryptographicException) { return false; }
    }
}
