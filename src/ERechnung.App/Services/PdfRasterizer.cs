using System.Windows.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace ERechnung.App.Services;

/// <summary>
/// Rendert die erste Seite einer PDF als Bild (Windows-eigene PDF-Engine, keine Zusatzbibliothek).
/// Grundlage für den Layout-Editor, in dem Blöcke per Maus verschoben werden.
/// </summary>
public static class PdfRasterizer
{
    /// <summary>Rendert Seite 1 mit der angegebenen Breite in Pixeln. Wirft bei unlesbarer PDF.</summary>
    public static async Task<BitmapSource> RenderFirstPageAsync(byte[] pdf, uint widthPx)
    {
        using var input = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(input.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(pdf);
            await writer.StoreAsync();
            await writer.FlushAsync();
            writer.DetachStream();
        }

        var doc = await PdfDocument.LoadFromStreamAsync(input);
        using var page = doc.GetPage(0);
        using var output = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(output, new PdfPageRenderOptions
        {
            DestinationWidth = widthPx,
            BackgroundColor = Windows.UI.Color.FromArgb(255, 255, 255, 255),
        });

        var bytes = new byte[output.Size];
        using (var reader = new DataReader(output.GetInputStreamAt(0)))
        {
            await reader.LoadAsync((uint)output.Size);
            reader.ReadBytes(bytes);
        }

        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = new MemoryStream(bytes);
        image.EndInit();
        image.Freeze();
        return image;
    }
}
