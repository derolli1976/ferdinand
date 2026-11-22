using ERechnung.App.Services;
using ERechnung.Output.Tests;

namespace ERechnung.App.Tests;

public sealed class PdfRasterizerTests
{
    [Fact]
    public async Task RendersFirstPageOfLetterhead()
    {
        var pdf = File.ReadAllBytes(Path.Combine(TestPaths.RepoRoot, "assets", "vorlagen", "briefbogen-muster-etiketten.pdf"));
        var image = await PdfRasterizer.RenderFirstPageAsync(pdf, 800);
        // Die Pixelbreite hängt von der Bildschirmskalierung ab – geprüft wird das A4-Seitenverhältnis.
        Assert.True(image.PixelWidth >= 800);
        Assert.InRange((double)image.PixelHeight / image.PixelWidth, 1.40, 1.43);
    }

    [Fact]
    public async Task InvalidPdf_Throws()
    {
        await Assert.ThrowsAnyAsync<Exception>(() => PdfRasterizer.RenderFirstPageAsync("kein pdf"u8.ToArray(), 400));
    }
}

internal static class TestPaths
{
    public static string RepoRoot { get; } = Find();

    private static string Find()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ERechnung.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository nicht gefunden.");
    }
}
