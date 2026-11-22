using System.Security.Cryptography;
using ERechnung.Core.Calculation;
using ERechnung.Core.Model;
using ERechnung.Output.Layout;
using ERechnung.Output.Pdf;
using ERechnung.Output.Xml;

namespace ERechnung.Output;

/// <summary>Fertiges Rechnungsdokument (PDF/A-3 mit eingebettetem XML).</summary>
public sealed record FinalDocument(byte[] Pdf, byte[] Xml, string Sha256, IReadOnlyList<string> Warnings);

/// <summary>Das Dokument kann nicht finalisiert werden (z. B. Inhalt passt nicht auf eine Seite, Blöcke überlappen).</summary>
public sealed class DocumentGenerationException(string message) : InvalidOperationException(message);

public sealed class InvoiceDocumentGenerator(IEInvoiceWriter writer)
{
    public InvoiceDocumentGenerator() : this(new ZugferdCsharpWriter()) { }

    /// <summary>Vorschau, standardmäßig mit Wasserzeichen „ENTWURF“ (kein PDF/A, kein XML).</summary>
    public RenderResult Preview(Invoice invoice, SenderCompany sender, byte[]? templatePdf, LayoutConfig layout, bool watermark = true) =>
        InvoicePdfRenderer.Render(new RenderRequest(invoice, sender, InvoiceCalculator.Calculate(invoice.Lines), templatePdf, layout, Draft: watermark));

    /// <summary>
    /// Erzeugt das endgültige Dokument. Vorher muss die Rechnung mit dem <c>InvoiceValidator</c> geprüft sein.
    /// </summary>
    public FinalDocument CreateFinal(Invoice invoice, SenderCompany sender, byte[]? templatePdf, LayoutConfig layout)
    {
        var calc = InvoiceCalculator.Calculate(invoice.Lines);
        var render = InvoicePdfRenderer.Render(new RenderRequest(invoice, sender, calc, templatePdf, layout, Draft: false));
        // Überlappung und Überlauf: Inhalt wäre überdeckt bzw. abgeschnitten – nicht ablegen
        if (render.Blocking.Count > 0)
            throw new DocumentGenerationException(string.Join(Environment.NewLine, render.Blocking));

        var visual = PdfASanitizer.Sanitize(render.Pdf, out _);
        var pdf = writer.CreatePdfA3(visual, invoice, sender, calc);
        var xml = writer.CreateXml(invoice, sender, calc);
        var hash = Convert.ToHexStringLower(SHA256.HashData(pdf));
        return new FinalDocument(pdf, xml, hash, render.Warnings);
    }
}
