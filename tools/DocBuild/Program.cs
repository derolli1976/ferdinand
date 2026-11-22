// Anleitungen bauen: docs/anleitung/*.md → artifacts/anleitung/*.html → *.pdf (Druck über Microsoft Edge, headless).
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
        return Build(repo);
    default:
        Console.Error.WriteLine("Aufruf: DocBuild [build | render <pdf> <png> [breitePx] [seite]]");
        return 1;
}

static int Build(string repo)
{
    var source = Path.Combine(repo, "docs", "anleitung");
    var output = Path.Combine(repo, "artifacts", "anleitung");
    Directory.CreateDirectory(output);
    var edge = FindEdge();
    var pipeline = new MarkdownPipelineBuilder().UseAdvancedExtensions().Build();
    var css = File.ReadAllText(Path.Combine(source, "druck.css"));

    foreach (var md in Directory.GetFiles(source, "*.md").Where(f => !Path.GetFileName(f).Equals("README.md", StringComparison.OrdinalIgnoreCase)))
    {
        var text = File.ReadAllText(md);
        var doc = Markdown.Parse(text, pipeline);
        var title = doc.Descendants<HeadingBlock>().FirstOrDefault(h => h.Level == 1)?.Inline?.FirstChild?.ToString() ?? "E-Rechnung";
        var body = Markdown.ToHtml(doc, pipeline).Replace("<p>[[INHALT]]</p>", Toc(doc));

        var baseUri = new Uri(source + Path.DirectorySeparatorChar).AbsoluteUri;
        var html = $"""
            <!DOCTYPE html>
            <html lang="de"><head><meta charset="utf-8"><base href="{baseUri}"><title>{title}</title>
            <style>{css}</style></head>
            <body>{body}</body></html>
            """;
        var name = "E-Rechnung-" + char.ToUpperInvariant(Path.GetFileNameWithoutExtension(md)[0]) + Path.GetFileNameWithoutExtension(md)[1..];
        var htmlPath = Path.Combine(output, name + ".html");
        var pdfPath = Path.Combine(output, name + ".pdf");
        File.WriteAllText(htmlPath, html, Encoding.UTF8);
        PrintToPdf(edge, htmlPath, pdfPath);
        Console.WriteLine(pdfPath);
    }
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
    if (File.Exists(pdfPath)) File.Delete(pdfPath);
    var profile = Path.Combine(Path.GetTempPath(), "erechnung-docbuild-edge");
    var psi = new ProcessStartInfo(edge)
    {
        UseShellExecute = false,
        ArgumentList =
        {
            "--headless=new", "--disable-gpu", "--no-first-run", $"--user-data-dir={profile}",
            "--no-pdf-header-footer", $"--print-to-pdf={pdfPath}", new Uri(htmlPath).AbsoluteUri,
        },
    };
    using var p = Process.Start(psi)!;
    if (!p.WaitForExit(TimeSpan.FromMinutes(2))) { p.Kill(true); throw new TimeoutException("Edge hat die PDF nicht rechtzeitig erzeugt."); }
    if (!File.Exists(pdfPath)) throw new InvalidOperationException($"Edge hat keine PDF erzeugt: {pdfPath}");
}

static string FindEdge()
{
    foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) })
    {
        var path = Path.Combine(root, "Microsoft", "Edge", "Application", "msedge.exe");
        if (File.Exists(path)) return path;
    }
    throw new FileNotFoundException("Microsoft Edge (msedge.exe) wurde nicht gefunden.");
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
