using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Ferdinand.Application;

/// <summary>
/// Prüft, ob eine Datei nur von Administratoren stammen und geändert werden kann (Befund 4: Unter
/// <c>%ProgramData%</c> dürfen Benutzer nach Windows-Standard Ordner und Dateien anlegen – eine von dort gelesene
/// Vorgabedatei würde sonst alle Benutzer auf eine fremde Datenbank und Ablage umlenken).
/// </summary>
public static class ProtectedFile
{
    /// <summary>
    /// Grund, warum die Datei nicht als geschützt gilt, oder <c>null</c>: Besitzer muss Administratoren, SYSTEM oder
    /// TrustedInstaller sein, und kein anderes Konto (auch keine Gruppe wie „Benutzer“ oder „Jeder“) darf sie ändern.
    /// Außerhalb von Windows gibt es diese Prüfung nicht (<c>null</c>).
    /// </summary>
    public static string? Problem(string path) => OperatingSystem.IsWindows() ? Windows.Problem(path) : null;

    [SupportedOSPlatform("windows")]
    private static class Windows
    {
        // Administratoren, SYSTEM, TrustedInstaller
        private static readonly SecurityIdentifier[] Trusted =
        [
            new(WellKnownSidType.BuiltinAdministratorsSid, null),
            new(WellKnownSidType.LocalSystemSid, null),
            new("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464"),
        ];

        /// <summary>Rechte, mit denen sich Inhalt, Rechte oder Besitz der Datei ändern ließen.</summary>
        private const FileSystemRights WriteRights =
            FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.Delete | FileSystemRights.ChangePermissions
            | FileSystemRights.TakeOwnership;

        public static string? Problem(string path)
        {
            FileSecurity security;
            try { security = new FileInfo(path).GetAccessControl(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PrivilegeNotHeldException)
            {
                return $"die Rechte der Datei lassen sich nicht lesen ({ex.Message})";
            }
            var owner = security.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
            if (owner is null || !Trusted.Contains(owner))
                return $"Besitzer ist „{Name(owner)}“ statt der Administratoren";
            foreach (FileSystemAccessRule rule in security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)))
            {
                if (rule.AccessControlType != AccessControlType.Allow || (rule.FileSystemRights & WriteRights) == 0) continue;
                if (rule.IdentityReference is SecurityIdentifier sid && Trusted.Contains(sid)) continue;
                return $"„{Name(rule.IdentityReference as SecurityIdentifier)}“ darf die Datei ändern";
            }
            return null;
        }

        private static string Name(SecurityIdentifier? sid)
        {
            if (sid is null) return "unbekannt";
            try { return sid.Translate(typeof(NTAccount)).Value; }
            catch (IdentityNotMappedException) { return sid.Value; }
        }
    }
}
