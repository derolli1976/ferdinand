using Ferdinand.App.Services;
using Ferdinand.Application;

namespace Ferdinand.App.ViewModels;

/// <summary>Eine verwendete Bibliothek mit Lizenz (Fenster „Über Ferdinand“).</summary>
public sealed record LibraryInfo(string Name, string Purpose, string License);

/// <summary>Inhalt des Fensters „Über Ferdinand“.</summary>
public sealed class AboutViewModel(AppSettings settings)
{
    public string Name => AppInfo.Name;
    public string Version => $"Version {AppInfo.Version}";
    public string Subtitle => AppInfo.Subtitle;
    /// <summary>„DIN EN 16931“ mit geschützten Leerzeichen, damit die Norm beim Umbruch zusammenbleibt.</summary>
    public string AcronymLine => AppInfo.AcronymLine.Replace("DIN EN 16931", "DIN EN 16931", StringComparison.Ordinal);
    public string FormatLine => AppInfo.FormatLine;
    /// <summary>„Einzelplatz (SQLite)“ bzw. „Mehrbenutzer (SQL Server)“.</summary>
    public string DatabaseKind => settings.DatabaseKind == Application.DatabaseKind.SqlServer ? "Mehrbenutzer (SQL Server)" : "Einzelplatz (SQLite)";
    public bool IsSqlServer => settings.DatabaseKind == Application.DatabaseKind.SqlServer;
    public string DataDirectory => settings.DataDirectory;
    /// <summary>Nur SQL Server: Server und Datenbank, z. B. „sql01 / Buchhaltung“.</summary>
    public string SqlServer => settings.SqlServer?.Display ?? "(Verbindung ungültig)";
    /// <summary>Nur SQL Server: Verschlüsselungsstufe.</summary>
    public string Encryption => settings.SqlServer is { } s ? Data.SqlServerConnection.Describe(s.Encryption) : "";
    public string ArchiveDirectory => ArchiveText(settings);

    /// <summary>Ablageordner bzw. „keine (PDFs nur in der Datenbank)“, wenn bei SQL Server keiner eingestellt ist.</summary>
    public static string ArchiveText(AppSettings settings) =>
        settings.EffectiveArchiveDirectory is { Length: > 0 } archive ? archive : "keine (PDFs nur in der Datenbank)";

    public string Disclaimer =>
        "Für die Korrektheit, Vollständigkeit und rechtliche Zulässigkeit der erzeugten Rechnungen wird keine Garantie " +
        "oder Haftung übernommen – insbesondere für Beträge, Steuerberechnung, Pflichtangaben nach § 14 UStG, die " +
        "Konformität mit EN 16931, ZUGFeRD und PDF/A sowie die Aufbewahrung (GoBD). Das Programm ist keine Steuer- oder " +
        "Rechtsberatung; die eingebauten Prüfungen erkennen nur formale Fehler. Bitte jede Rechnung vor dem Versand " +
        "selbst prüfen. Die Nutzung erfolgt auf eigenes Risiko.";

    public IReadOnlyList<LibraryInfo> Libraries { get; } =
    [
        new("ZUGFeRD-csharp", "ZUGFeRD-XML und PDF/A-3-Einbettung", "Apache-2.0"),
        new("PDFsharp (PDFsharp-extended)", "PDF-Erzeugung", "MIT"),
        new("Open XML SDK", "Excel-Export der Rechnungsliste", "MIT"),
        new("Microsoft.Data.Sqlite", "Datenbank (Einzelplatz)", "MIT"),
        new("Microsoft.Data.SqlClient", "Datenbank (SQL Server)", "MIT"),
        new("Dapper", "Datenbankzugriff", "Apache-2.0"),
        new("CommunityToolkit.Mvvm", "MVVM-Grundlagen der Oberfläche", "MIT"),
        new("Microsoft.Web.WebView2", "eingebettete PDF-Vorschau", "Lizenzbedingungen von Microsoft"),
    ];
}
