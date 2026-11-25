using System.Reflection;

namespace Ferdinand.App.Services;

/// <summary>Programmname und Version (aus der Assembly; im Release-Build aus dem Git-Tag gesetzt).</summary>
public static class AppInfo
{
    /// <summary>Sichtbarer Programmname „FERDInAND“ (technische Namen wie Ferdinand.exe und Ordner bleiben „Ferdinand“).</summary>
    public const string Name = Acronym;

    public const string Subtitle = "E-Rechnungen für kleine Firmengruppen";

    /// <summary>Name als Akronym: Großbuchstaben = Anfangsbuchstaben von <see cref="AcronymMeaning"/>, das kleine „n“ zählt nicht mit.</summary>
    public const string Acronym = "FERDInAND";

    public const string AcronymMeaning = "Fakturierung Elektronischer Rechnungen Durch Integrierte Ausgabe Nach DIN EN 16931";

    /// <summary>Zeile für „Über FERDInAND“, z. B. „FERDInAND – Fakturierung …“.</summary>
    public const string AcronymLine = Acronym + " – " + AcronymMeaning;

    public const string FormatLine = "ZUGFeRD / EN 16931 · PDF/A-3";

    /// <summary>Version ohne Build-Metadaten, z. B. „0.1.0“ oder „0.2.0-rc1“ (nicht „0.1.0+abc123“).</summary>
    public static string Version { get; } = Clean(typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    /// <summary>Titel des Hauptfensters, z. B. „FERDInAND 0.1.0“.</summary>
    public static string Title => $"{Name} {Version}";

    /// <summary>Ordner der mitinstallierten PDF-Anleitungen (vom Installer befüllt).</summary>
    public static string HelpDirectory => Path.Combine(AppContext.BaseDirectory, "Hilfe");

    public const string ManualFile = "Ferdinand-Bedienung.pdf";
    public const string SetupGuideFile = "Ferdinand-Einrichtung.pdf";

    internal static string Clean(string? informationalVersion)
    {
        if (string.IsNullOrWhiteSpace(informationalVersion)) return "0.0.0";
        var plus = informationalVersion.IndexOf('+');
        return plus >= 0 ? informationalVersion[..plus] : informationalVersion;
    }
}
