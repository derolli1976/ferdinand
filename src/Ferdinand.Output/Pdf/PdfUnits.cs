namespace Ferdinand.Output.Pdf;

/// <summary>Umrechnung zwischen Millimetern (Layout) und Punkten (PDF, 1 pt = 1/72 Zoll).</summary>
internal static class PdfUnits
{
    public const double PtPerMm = 72.0 / 25.4;

    public static double Mm(double mm) => mm * PtPerMm;
}
