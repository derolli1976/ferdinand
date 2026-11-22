// Anleitungen bauen: docs/anleitung/*.md → artifacts/anleitung/Ferdinand-*.html → Ferdinand-*.pdf
// (Druck über Microsoft Edge, headless; läuft auch auf dem GitHub-Runner windows-latest).
// Der Installer übernimmt die PDFs nach <Programmordner>\Hilfe (installer/Ferdinand.iss).
// Zusätzlich: erste Seite einer PDF als PNG rendern (Beispielrechnungen für die Anleitung).
using System.Diagnostics;
using System.Text;
using Markdig;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

var repo = FindRepoRoot();
var command = args.Length > 0 ? args[0] : "build";

switch (command)
{
    case "render" when args.Length >= 3:
        await RenderPng(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]), args.Length > 3 ? uint.Parse(args[3]) : 1100,
            args.Length > 4 ? uint.Parse(args[4]) - 1 : 0);
        Console.WriteLine(args[2]);
        return 0;
    case "build":
        try
        {
            return Build(repo);
        }
        catch (DocBuildException ex)
        {
            Console.Error.WriteLine($"Fehler: {ex.Message}");
            return 2;
        }
    default:
        Console.Error.WriteLine("Aufruf: DocBuild [build | render <pdf> <png> [breitePx] [seite]]");
        return 1;
}

/// <summary>Dateiname (ohne Endung) und Dokumenttitel der PDF je Markdown-Datei.</summary>
static (string Name, string Title) Target(string mdPath, string? heading)
{
    var stem = Path.GetFileNameWithoutExtension(mdPath).ToLowerInvariant();
    return stem switch
    {
        "bedienung" => ("Ferdinand-Bedienung", "Ferdinand – Bedienungsanleitung"),
        "einrichtung" => ("Ferdinand-Einrichtung", "Ferdinand – Einrichtung"),
        _ => ("Ferdinand-" + char.ToUpperInvariant(stem[0]) + stem[1..], heading ?? "Ferdinand"),
    };
}

static int Build(string repo)
{
    var source = Path.Combine(repo, "docs", "anleitung");
    var output = Path.Combine(repo, "artifacts", "anleitung");
    Directory.CreateDirectory(output);
    var edge = FindEdge();
    Console.WriteLine($"Edge: {edge}");
    var pipeline = new MarkdownPipelineBuilder().UseAdvancedExtensions().Build();
    var css = File.ReadAllText(Path.Combine(source, "druck.css"));

    foreach (var md in Directory.GetFiles(source, "*.md").Where(f => !Path.GetFileName(f).Equals("README.md", StringComparison.OrdinalIgnoreCase)))
    {
        var text = File.ReadAllText(md);
        var doc = Markdown.Parse(text, pipeline);
        var heading = doc.Descendants<HeadingBlock>().FirstOrDefault(h => h.Level == 1)?.Inline?.FirstChild?.ToString();
        var (name, title) = Target(md, heading);
        var body = Markdown.ToHtml(doc, pipeline).Replace("<p>[[INHALT]]</p>", Toc(doc));

        var baseUri = new Uri(source + Path.DirectorySeparatorChar).AbsoluteUri;
        var html = $"""
            <!DOCTYPE html>
            <html lang="de"><head><meta charset="utf-8"><base href="{baseUri}"><title>{System.Net.WebUtility.HtmlEncode(title)}</title>
            <style>{css}</style></head>
            <body>{body}</body></html>
            """;
        var htmlPath = Path.Combine(output, name + ".html");
        var pdfPath = Path.Combine(output, name + ".pdf");
        try
        {
            File.WriteAllText(htmlPath, html, Encoding.UTF8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new DocBuildException($"{htmlPath} kann nicht geschrieben werden ({ex.Message}).");
        }
        PrintToPdf(edge, htmlPath, pdfPath);
        Console.WriteLine(pdfPath);
    }

    // Der Installer erwartet genau diese beiden Dateien.
    var missing = new[] { "Ferdinand-Bedienung.pdf", "Ferdinand-Einrichtung.pdf" }
        .Where(f => !File.Exists(Path.Combine(output, f))).ToList();
    if (missing.Count > 0) throw new DocBuildException("Fehlende Anleitung(en): " + string.Join(", ", missing));
    return 0;
}

/// <summary>Inhaltsverzeichnis aus den Überschriften der Ebene 2 (Kapitel).</summary>
static string Toc(MarkdownDocument doc)
{
    var sb = new StringBuilder("<nav class=\"toc\"><h2>Inhalt</h2><ol>");
    foreach (var h in doc.Descendants<HeadingBlock>().Where(h => h.Level == 2))
    {
        var id = h.GetAttributes().Id;
        var text = string.Concat(h.Inline!.Descendants<Markdig.Syntax.Inlines.LiteralInline>().Select(l => l.Content.ToString()));
        sb.Append($"<li><a href=\"#{id}\">{System.Net.WebUtility.HtmlEncode(text)}</a></li>");
    }
    return sb.Append("</ol></nav>").ToString();
}

static void PrintToPdf(string edge, string htmlPath, string pdfPath)
{
    try
    {
        if (File.Exists(pdfPath)) File.Delete(pdfPath);
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
        throw new DocBuildException(
            $"{pdfPath} ist gesperrt (in einem PDF-Betrachter geöffnet?). Bitte schließen und erneut starten. ({ex.Message})");
    }

    // Eigenes, frisches Profil je Lauf: kein Konflikt mit einem offenen Edge-Fenster und kein Erststart-Dialog.
    var profile = Path.Combine(Path.GetTempPath(), "ferdinand-docbuild-edge-" + Guid.NewGuid().ToString("N"));
    var psi = new ProcessStartInfo(edge)
    {
        UseShellExecute = false,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        ArgumentList =
        {
            "--headless=new", "--disable-gpu", "--no-first-run", "--no-default-browser-check", "--disable-extensions",
            "--disable-sync", "--disable-features=msEdgeSidebarV2,msHubApps,msImplicitSignin",
            "--run-all-compositor-stages-before-draw", "--virtual-time-budget=10000",
            $"--user-data-dir={profile}", "--no-pdf-header-footer", $"--print-to-pdf={pdfPath}", new Uri(htmlPath).AbsoluteUri,
        },
    };
    try
    {
        using var p = Process.Start(psi) ?? throw new DocBuildException($"Edge konnte nicht gestartet werden: {edge}");
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(TimeSpan.FromMinutes(2)))
        {
            p.Kill(true);
            throw new DocBuildException($"Edge hat {Path.GetFileName(pdfPath)} nicht innerhalb von 2 Minuten erzeugt.");
        }
        p.WaitForExit();
        if (!File.Exists(pdfPath) || new FileInfo(pdfPath).Length == 0)
        {
            throw new DocBuildException(
                $"Edge hat keine PDF erzeugt: {pdfPath} (Exitcode {p.ExitCode}).{Environment.NewLine}{stdout.Result}{stderr.Result}".TrimEnd());
        }
    }
    finally
    {
        try { Directory.Delete(profile, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>
/// msedge.exe suchen: Umgebungsvariable EDGE_PATH, dann die üblichen Installationsorte (GitHub-Runner: Program Files (x86)),
/// dann App Paths in der Registry.
/// </summary>
static string FindEdge()
{
    var candidates = new List<string>();
    if (Environment.GetEnvironmentVariable("EDGE_PATH") is { Length: > 0 } fromEnv) candidates.Add(fromEnv);
    foreach (var root in new[]
             {
                 Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                 Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                 Environment.GetEnvironmentVariable("ProgramW6432") ?? "",
                 Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
             })
    {
        if (root.Length > 0) candidates.Add(Path.Combine(root, "Microsoft", "Edge", "Application", "msedge.exe"));
    }
    foreach (var hive in new[] { Microsoft.Win32.Registry.LocalMachine, Microsoft.Win32.Registry.CurrentUser })
    {
        using var key = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe");
        if (key?.GetValue(null) is string fromRegistry && fromRegistry.Length > 0) candidates.Add(fromRegistry.Trim('"'));
    }

    return candidates.FirstOrDefault(File.Exists)
        ?? throw new DocBuildException("Microsoft Edge (msedge.exe) wurde nicht gefunden. Gesucht: "
            + string.Join(", ", candidates.Distinct()) + ". Pfad notfalls über die Umgebungsvariable EDGE_PATH angeben.");
}

static async Task RenderPng(string pdfPath, string pngPath, uint width, uint pageIndex)
{
    var file = await StorageFile.GetFileFromPathAsync(pdfPath);
    var doc = await PdfDocument.LoadFromFileAsync(file);
    if (pageIndex >= doc.PageCount) throw new ArgumentOutOfRangeException(nameof(pageIndex), $"Die PDF hat {doc.PageCount} Seiten.");
    using var page = doc.GetPage(pageIndex);
    using var stream = new InMemoryRandomAccessStream();
    await page.RenderToStreamAsync(stream, new PdfPageRenderOptions { DestinationWidth = width });
    var bytes = new byte[stream.Size];
    using (var reader = new DataReader(stream.GetInputStreamAt(0)))
    {
        await reader.LoadAsync((uint)stream.Size);
        reader.ReadBytes(bytes);
    }
    Directory.CreateDirectory(Path.GetDirectoryName(pngPath)!);
    await File.WriteAllBytesAsync(pngPath, bytes);
}

static string FindRepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ERechnung.slnx"))) dir = dir.Parent;
    return dir?.FullName ?? throw new InvalidOperationException("Repository nicht gefunden.");
}

/// <summary>Erwarteter Fehler mit verständlicher Meldung (ohne Stacktrace).</summary>
sealed class DocBuildException(string message) : Exception(message);
