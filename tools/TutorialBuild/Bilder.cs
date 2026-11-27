// Bilder für das Video: Größe lesen, Ausschnitt einpassen und Titelkarten zeichnen. Jedes Bild wird hier fertig
// auf das Videoformat gebracht (Hintergrund, Rand, höchstens leichte Vergrößerung), ffmpeg kodiert es nur noch.
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace TutorialBuild;

static class Bilder
{
    public static (int Breite, int Hoehe) Groesse(string datei)
    {
        using var bild = Image.FromFile(datei);
        return (bild.Width, bild.Height);
    }

    static Color Farbe(string hex) => ColorTranslator.FromHtml(hex);

    /// <summary>Bild (ggf. Ausschnitt) mittig auf den Hintergrund setzen, mit Rand und weichem Schatten.</summary>
    public static void Einpassen(string quelle, List<int>? ausschnitt, VideoEinstellung v, string ziel)
    {
        using var bild = (Bitmap)Image.FromFile(quelle);
        var src = ausschnitt is { Count: 4 } a ? new Rectangle(a[0], a[1], a[2], a[3]) : new Rectangle(0, 0, bild.Width, bild.Height);
        var maxB = v.Breite - 2 * v.Rand;
        var maxH = v.Hoehe - 2 * v.Rand;
        var faktor = Math.Min(Math.Min(maxB / (double)src.Width, maxH / (double)src.Height), ausschnitt is null ? v.MaxVergroesserung : 4.0);
        var b = (int)Math.Round(src.Width * faktor);
        var h = (int)Math.Round(src.Height * faktor);
        var dst = new Rectangle((v.Breite - b) / 2, (v.Hoehe - h) / 2, b, h);

        using var leinwand = Leinwand(v, dst);
        using (var g = Graphics.FromImage(leinwand))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(bild, dst, src, GraphicsUnit.Pixel);
        }
        leinwand.Save(ziel, ImageFormat.Png);
    }

    /// <summary>Hintergrund mit weichem Schatten für ein Bild an der Stelle <paramref name="dst"/>.</summary>
    static Bitmap Leinwand(VideoEinstellung v, Rectangle dst)
    {
        var leinwand = new Bitmap(v.Breite, v.Hoehe, PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(leinwand);
        g.Clear(Farbe(v.Hintergrund));
        for (var i = 12; i >= 1; i--)          // Schatten: mehrere halbdurchsichtige Rahmen
        {
            using var pinsel = new SolidBrush(Color.FromArgb(6, 0, 0, 0));
            g.FillRectangle(pinsel, dst.X - i + 2, dst.Y - i + 4, dst.Width + 2 * i, dst.Height + 2 * i);
        }
        return leinwand;
    }

    /// <summary>Rahmen für eine Aufnahme: Position und Größe des (ggf. vergrößerten) Ausschnitts im Video.</summary>
    public static Rectangle AufnahmeZiel(VideoEinstellung v, List<int>? ausschnitt)
    {
        var b = v.AufnahmeBereich;
        var (w, h) = ausschnitt is { Count: 4 } a ? (a[2], a[3]) : (b[2], b[3]);
        var faktor = Math.Min((v.Breite - 2 * v.Rand) / (double)w, (v.Hoehe - 2 * v.Rand) / (double)h);
        if (ausschnitt is null) faktor = Math.Min(faktor, 1.0);
        var zb = (int)Math.Round(w * faktor / 2) * 2;
        var zh = (int)Math.Round(h * faktor / 2) * 2;
        return new Rectangle((v.Breite - zb) / 2 / 2 * 2, (v.Hoehe - zh) / 2 / 2 * 2, zb, zh);
    }

    public static void Rahmen(VideoEinstellung v, Rectangle ziel, string datei)
    {
        using var leinwand = Leinwand(v, ziel);
        leinwand.Save(datei, ImageFormat.Png);
    }

    /// <summary>Titelkarte: Zeilen mit „|“ getrennt, erste Zeile groß, die übrigen kleiner darunter.</summary>
    public static void Titelkarte(string text, VideoEinstellung v, string ziel)
    {
        var zeilen = text.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        using var leinwand = new Bitmap(v.Breite, v.Hoehe, PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(leinwand);
        g.Clear(Color.FromArgb(0x1F, 0x3A, 0x5F));
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        var skala = v.Hoehe / 1080.0;
        using var gross = new Font("Segoe UI Semibold", (float)(64 * skala), GraphicsUnit.Pixel);
        using var klein = new Font("Segoe UI", (float)(34 * skala), GraphicsUnit.Pixel);
        using var weiss = new SolidBrush(Color.White);
        using var hell = new SolidBrush(Color.FromArgb(0xC9, 0xD6, 0xE6));
        var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Near };
        var hoehen = zeilen.Select((z, i) => (i == 0 ? gross : klein).GetHeight(g) * (i == 0 ? 1.4f : 1.3f)).ToList();
        var y = (v.Hoehe - hoehen.Sum()) / 2f;
        for (var i = 0; i < zeilen.Length; i++)
        {
            g.DrawString(zeilen[i], i == 0 ? gross : klein, i == 0 ? weiss : hell, new RectangleF(0, y, v.Breite, hoehen[i]), format);
            y += hoehen[i];
        }
        leinwand.Save(ziel, ImageFormat.Png);
    }
}
