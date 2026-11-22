using System.Reflection;

namespace ERechnung.App.Services;

/// <summary>Programmname und Version (aus der Assembly; im Release-Build aus dem Git-Tag gesetzt).</summary>
public static class AppInfo
{
    public const string Name = "E-Rechnung";

    /// <summary>Version ohne Build-Metadaten, z. B. „0.1.0“ oder „0.2.0-rc1“ (nicht „0.1.0+abc123“).</summary>
    public static string Version { get; } = Clean(typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    internal static string Clean(string? informationalVersion)
    {
        if (string.IsNullOrWhiteSpace(informationalVersion)) return "0.0.0";
        var plus = informationalVersion.IndexOf('+');
        return plus >= 0 ? informationalVersion[..plus] : informationalVersion;
    }
}
