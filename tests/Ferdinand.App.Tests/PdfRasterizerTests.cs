using Ferdinand.App.Services;
using Ferdinand.TestSupport;

namespace Ferdinand.App.Tests;

public sealed class PdfRasterizerTests
{
    [Fact]
    public async Task RendersFirstPageOfLetterhead()
    {
        var pdf = File.ReadAllBytes(RepoPaths.Letterhead("etiketten"));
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
