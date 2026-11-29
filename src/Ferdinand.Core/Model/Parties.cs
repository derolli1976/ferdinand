using System.Text.Json.Serialization;

namespace Ferdinand.Core.Model;

/// <summary>Postanschrift. Ländercode nach ISO 3166-1 alpha-2 (z. B. "DE").</summary>
public sealed record Address
{
    public string Name { get; init; } = "";
    /// <summary>Zusatzzeile, z. B. Abteilung oder c/o.</summary>
    public string? Line2 { get; init; }
    public string Street { get; init; } = "";
    public string Postcode { get; init; } = "";
    public string City { get; init; } = "";
    public string CountryCode { get; init; } = "DE";
}

/// <summary>Absendefirma der Gruppe (Rechnungssteller).</summary>
public sealed record SenderCompany
{
    public long Id { get; init; }
    /// <summary>Kurzname für Auswahllisten.</summary>
    public string ShortName { get; init; } = "";
    public Address Address { get; init; } = new();
    /// <summary>USt-IdNr. (BT-31).</summary>
    public string? VatId { get; init; }
    /// <summary>Steuernummer (BT-32).</summary>
    public string? TaxNumber { get; init; }
    /// <summary>Handelsregister, z. B. "HRB 12345 AG Musterstadt" (BT-30).</summary>
    public string? CommercialRegister { get; init; }
    public string Iban { get; init; } = "";
    public string? Bic { get; init; }
    public string? BankName { get; init; }
    public string? ContactName { get; init; }
    public string? ContactPhone { get; init; }
    public string? ContactEmail { get; init; }
    /// <summary>Elektronische Adresse des Verkäufers (BT-34), i. d. R. Rechnungs-E-Mail.</summary>
    public string? ElectronicAddress { get; init; }
    /// <summary>Preisart neuer Rechnungen dieser Firma (Brutto- oder Nettoeinzelpreise).</summary>
    public PriceMode PriceMode { get; init; } = PriceMode.Gross;
    /// <summary>
    /// Rechnungen (auch Korrekturen und Stornos) vor dem Finalisieren prüfen lassen (Vier-Augen-Prinzip): Finalisieren
    /// nur aus dem freigegebenen Stand.
    /// </summary>
    public bool RequireReview { get; init; }
    /// <summary>
    /// Bearbeitungsstand des Stammsatzes (Spalte <c>updated_at</c>) für die Konfliktprüfung beim Speichern: wird beim
    /// Lesen gesetzt und beim Speichern verglichen. Nicht Teil der gespeicherten Daten (kein JSON, kein Fingerprint).
    /// </summary>
    [JsonIgnore]
    public string? RowVersion { get; init; }
}

/// <summary>Wiederverwendbarer Rechnungsempfänger.</summary>
public sealed record Recipient
{
    public long Id { get; init; }
    /// <summary>
    /// Kundennummer (Käuferkennung BT-46), eindeutig ohne Groß-/Kleinschreibung. Im Stamm maßgeblich ist die Spalte
    /// <c>recipients.customer_number</c>; in Rechnungen steht sie im Empfänger-Stand der Rechnung.
    /// </summary>
    public string? CustomerNumber { get; init; }
    public Address Address { get; init; } = new();
    /// <summary>USt-IdNr. des Käufers (BT-48).</summary>
    public string? VatId { get; init; }
    public string? DefaultContact { get; init; }
    /// <summary>Elektronische Adresse des Käufers (BT-49), i. d. R. E-Mail.</summary>
    public string? ElectronicAddress { get; init; }
    /// <summary>
    /// Bearbeitungsstand des Stammsatzes (Spalte <c>updated_at</c>) für die Konfliktprüfung beim Speichern: wird beim
    /// Lesen gesetzt und beim Speichern verglichen. Nicht Teil der gespeicherten Daten (kein JSON, kein Fingerprint).
    /// </summary>
    [JsonIgnore]
    public string? RowVersion { get; init; }
}
