using System.Security.Cryptography;
using Ferdinand.Core.Calculation;
using Ferdinand.Core.Model;
using Ferdinand.Output.Layout;
using Ferdinand.Output.Pdf;
using Ferdinand.Output.Xml;

namespace Ferdinand.Output;

/// <summary>
/// Fertiges Dokument: Rechnung als PDF/A-3 mit eingebettetem XML, Angebot als PDF/A-3 ohne XML
/// (<paramref name="Xml"/> ist dann leer).
/// </summary>
public sealed record FinalDocument(byte[] Pdf, byte[] Xml, string Sha256, IReadOnlyList<string> Warnings);

/// <summary>Das Dokument kann nicht finalisiert werden (z. B. Inhalt passt nicht auf eine Seite, Blöcke überlappen).</summary>
public sealed class DocumentGenerationException(string message) : InvalidOperationException(message);

public sealed class InvoiceDocumentGenerator(IEInvoiceWriter writer)
{
    public InvoiceDocumentGenerator() : this(new ZugferdCsharpWriter()) { }

    /// <summary>Demo-Modus: Alle erzeugten PDFs (Vorschau und endgültig) tragen das Wasserzeichen „DEMO“.</summary>
    public bool Demo { get; init; }

    /// <summary>Zahlungsbedingung, wenn weder Fälligkeit noch Zahlungsbedingung angegeben sind (BR-CO-25).</summary>
    public const string DefaultPaymentTerms = "Zahlbar sofort ohne Abzug.";

    /// <summary>
    /// Vorschau, standardmäßig mit Wasserzeichen „ENTWURF“ (kein PDF/A, kein XML). Wie das endgültige Dokument
    /// bereinigt (keine Links/Aktionen des Briefbogens) und mit Standard-Zahlungsbedingung.
    /// </summary>
    public RenderResult Preview(Invoice invoice, SenderCompany sender, byte[]? templatePdf, LayoutConfig layout, bool watermark = true)
    {
        var calc = InvoiceCalculator.Calculate(invoice);
        var render = InvoicePdfRenderer.Render(new RenderRequest(WithPaymentTerms(invoice, calc), sender, calc, templatePdf, layout, Draft: watermark, Demo));
        return render with { Pdf = PdfASanitizer.Sanitize(render.Pdf) };
    }

    /// <summary>
    /// BR-CO-25: Bei einem Zahlbetrag &gt; 0 muss eine Fälligkeit (BT-9) oder eine Zahlungsbedingung (BT-20) angegeben
    /// sein. Fehlt beides, wird „Zahlbar sofort ohne Abzug.“ bzw. bei Korrekturen der Erstattungshinweis gedruckt
    /// und ins XML geschrieben. Die gespeicherte Rechnung bleibt unverändert.
    /// </summary>
    public static Invoice WithPaymentTerms(Invoice invoice, InvoiceCalculation calc)
    {
        // ein Angebot fordert keine Zahlung
        if (invoice.DocumentType == DocumentType.Offer) return invoice;
        if (calc.DuePayable <= 0m || invoice.DueDate is not null || !string.IsNullOrWhiteSpace(invoice.PaymentTerms)) return invoice;
        return invoice with { PaymentTerms = invoice.Kind == InvoiceKind.Correction ? CorrectionTexts.RefundNote : DefaultPaymentTerms };
    }

    /// <summary>
    /// Erzeugt das endgültige Dokument. Vorher muss die Rechnung mit dem <c>InvoiceValidator</c> geprüft sein.
    /// </summary>
    public FinalDocument CreateFinal(Invoice invoice, SenderCompany sender, byte[]? templatePdf, LayoutConfig layout)
    {
        var calc = InvoiceCalculator.Calculate(invoice);
        invoice = WithPaymentTerms(invoice, calc); // PDF und XML mit derselben Zahlungsbedingung
        var render = InvoicePdfRenderer.Render(new RenderRequest(invoice, sender, calc, templatePdf, layout, Draft: false, Demo));
        // Überlappung und Überlauf: Inhalt wäre überdeckt bzw. abgeschnitten – nicht ablegen
        if (render.Blocking.Count > 0)
            throw new DocumentGenerationException(string.Join(Environment.NewLine, render.Blocking));

        var visual = PdfASanitizer.Sanitize(render.Pdf);
        byte[] pdf, xml;
        if (invoice.DocumentType == DocumentType.Offer)
        {
            // Angebot: keine E-Rechnung – PDF/A-3 ohne eingebettetes XML
            pdf = PdfADocument.Create(visual, $"{CorrectionTexts.Title(invoice)} {invoice.Number}".Trim(), sender.Address.Name, DateTimeOffset.Now);
            xml = [];
        }
        else
        {
            pdf = writer.CreatePdfA3(visual, invoice, sender, calc);
            xml = writer.CreateXml(invoice, sender, calc);
        }
        var hash = Convert.ToHexStringLower(SHA256.HashData(pdf));
        return new FinalDocument(pdf, xml, hash, render.Warnings);
    }
}
