using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Ferdinand.Integration.Tests;

/// <summary>Ergebnis des Mustang-Validators (veraPDF für PDF/A + EN-16931-Schematron für das XML).</summary>
public sealed record MustangResult(bool PdfACompliant, bool XmlValid, IReadOnlyList<string> Messages, string Raw)
{
    /// <summary>
    /// Bestanden nur, wenn PDF/A konform UND das XML gültig ist UND keine Fehler/Warnungen vorliegen.
    /// (Phase-0-Befund: Der Gesamtstatus von Mustang ist auch bei verletztem PDF/A „valid“.)
    /// </summary>
    public bool Passed => PdfACompliant && XmlValid && Messages.Count == 0;
}

public static partial class Mustang
{
    public static string RepoRoot { get; } = FindRepoRoot();

    public static string Jar =>
        Directory.GetFiles(Path.Combine(RepoRoot, "tools", "validator"), "Mustang-CLI-*.jar").OrderDescending().FirstOrDefault()
        ?? throw new FileNotFoundException(
            "Mustang-Validator fehlt. Bitte einmalig ausführen: tools\\validator\\get-mustang.ps1 (benötigt Java 17+).");

    public static MustangResult Validate(string pdfPath)
    {
        var psi = new ProcessStartInfo("java", ["-jar", Jar, "--disable-file-logging", "--action", "validate", "--source", pdfPath])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Java konnte nicht gestartet werden.");
        var stdout = p.StandardOutput.ReadToEndAsync();
        _ = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(TimeSpan.FromMinutes(2))) { p.Kill(true); throw new TimeoutException("Mustang reagiert nicht."); }
        var raw = stdout.Result;

        var pdfA = PdfACompliant().Match(raw) is { Success: true } m && m.Groups["c"].Value == "true";
        var xmlSection = XmlSection().Match(raw);
        // XML-Teil gültig UND Gesamtstatus (letzter <summary>) gültig
        var xmlValid = xmlSection.Success && xmlSection.Value.Contains("<summary status=\"valid\"/>")
                       && Summaries().Matches(raw).LastOrDefault()?.Groups["s"].Value == "valid";
        // Fehler/Warnungen im GESAMTEN Bericht zählen – auch im Block <messages> außerhalb von <xml>
        var messages = Messages().Matches(raw).Select(m => m.Groups["text"].Value.Trim()).ToList();
        return new MustangResult(pdfA, xmlValid, messages, raw);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Ferdinand.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Repo-Wurzel (Ferdinand.slnx) nicht gefunden.");
    }

    [GeneratedRegex(@"<pdf>ValidationResult.*?isCompliant=(?<c>true|false)", RegexOptions.Singleline)]
    private static partial Regex PdfACompliant();

    [GeneratedRegex(@"<xml>.*?</xml>", RegexOptions.Singleline)]
    private static partial Regex XmlSection();

    [GeneratedRegex("<summary status=\"(?<s>[a-z]+)\"")]
    private static partial Regex Summaries();

    [GeneratedRegex(@"<(?:error|warning)[^>]*>(?<text>[^<]*)", RegexOptions.Singleline)]
    private static partial Regex Messages();
}
