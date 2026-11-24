using Ferdinand.Output.Layout;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace Ferdinand.Output.Pdf;

/// <summary>Schräg gestellte Wasserzeichen „DEMO“ (Demo-Modus) und „ENTWURF“ (Vorschau).</summary>
internal static class Watermarks
{
    /// <summary>Text des Demo-Wasserzeichens.</summary>
    public const string DemoText = "DEMO";

    /// <summary>Deckendes helles Orange: unter dem Inhalt gezeichnet bleibt der Text lesbar, ohne Transparenz (PDF/A).</summary>
    private static readonly XColor DemoColor = XColor.FromArgb(255, 252, 226, 205);
    private static readonly XColor DemoCaptionColor = XColor.FromArgb(255, 240, 190, 160);
    /// <summary>Halbtransparentes Rot über dem Inhalt (nur Vorschau, kein PDF/A).</summary>
    private static readonly XColor DraftColor = XColor.FromArgb(70, 200, 0, 0);

    /// <summary>
    /// „DEMO“ um <paramref name="angle"/> Grad gedreht, zentriert auf halber Breite und dem Anteil
    /// <paramref name="centerHeight"/> der Seitenhöhe. Vor dem Inhalt zeichnen, damit es darunter liegt.
    /// </summary>
    /// <param name="boxHeight">Höhe des Textrahmens in pt (vertikal um die Mitte).</param>
    /// <param name="caption">Optionale Unterzeile (16 pt) unter dem Schriftzug.</param>
    public static void DrawDemo(XGraphics g, PdfPage page, double angle, double centerHeight, double fontSize, double boxHeight,
        string? caption = null)
    {
        var state = g.Save();
        var center = new XPoint(page.Width.Point / 2, page.Height.Point * centerHeight);
        g.RotateAtTransform(angle, center);
        g.DrawString(DemoText, new XFont(LayoutConfig.DefaultFontFamily, fontSize, XFontStyleEx.Bold), new XSolidBrush(DemoColor),
            new XRect(center.X - 400, center.Y - boxHeight / 2, 800, boxHeight), XStringFormats.Center);
        if (caption is not null)
            g.DrawString(caption, new XFont(LayoutConfig.DefaultFontFamily, 16, XFontStyleEx.Bold), new XSolidBrush(DemoCaptionColor),
                new XRect(center.X - 400, center.Y + 70, 800, 30), XStringFormats.Center);
        g.Restore(state);
    }

    /// <summary>„ENTWURF“ quer über die Seitenmitte; nach dem Inhalt zeichnen.</summary>
    public static void DrawDraft(XGraphics g, PdfPage page)
    {
        var state = g.Save();
        var center = new XPoint(page.Width.Point / 2, page.Height.Point / 2);
        g.RotateAtTransform(-40, center);
        var font = new XFont(LayoutConfig.DefaultFontFamily, 96, XFontStyleEx.Bold);
        g.DrawString("ENTWURF", font, new XSolidBrush(DraftColor),
            new XRect(center.X - 400, center.Y - 60, 800, 120), XStringFormats.Center);
        g.Restore(state);
    }
}
