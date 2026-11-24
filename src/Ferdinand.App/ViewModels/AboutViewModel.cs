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
    public string DataDirectory => settings.DataDirectory;
    public string ArchiveDirectory => settings.EffectiveArchiveDirectory;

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
