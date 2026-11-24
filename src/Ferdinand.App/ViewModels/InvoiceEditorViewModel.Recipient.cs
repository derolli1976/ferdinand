using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ferdinand.App.Services;
using Ferdinand.Core.Model;
using Ferdinand.Data;

namespace Ferdinand.App.ViewModels;

/// <summary>
/// Rechnungsmaske – Empfänger: Felder, Verknüpfung mit dem Empfänger-Stamm über die Kundennummer, Übernahme aus
/// dem Stamm und Speichern in den Stamm.
/// </summary>
public sealed partial class InvoiceEditorViewModel
{
    [ObservableProperty] public partial Recipient? SelectedRecipient { get; set; }
    /// <summary>Verknüpfter Stammsatz – maßgeblich für „aktualisieren oder neu anlegen“ (nicht der Name).</summary>
    public long? RecipientId { get; private set; }
    /// <summary>
    /// Bearbeitungsstand (<see cref="Recipient.RowVersion"/>) des verknüpften Stammsatzes, dessen Angaben die Maske
    /// übernommen hat – beim Aktualisieren des Stamms verglichen, damit keine Änderung einer anderen Sitzung verloren geht.
    /// </summary>
    private string? _recipientRowVersion;

    /// <summary>
    /// Empfängerangaben, mit denen die Maske zuletzt gefüllt bzw. gespeichert wurde. Der Stamm wird nur aktualisiert,
    /// wenn die Maske davon abweicht – sonst meldete eine Änderung des Stamms in einer anderen Sitzung einen Konflikt,
    /// obwohl hier niemand den Empfänger angefasst hat (und ein älterer Stand würde den Stamm überschreiben).
    /// </summary>
    private Recipient? _recipientBaseline;

    /// <summary>Gleiche Empfängerangaben (ohne Id, Kundennummer und Bearbeitungsstand).</summary>
    private static bool SameRecipientData(Recipient? a, Recipient? b) =>
        a is not null && b is not null
        && a with { Id = 0, CustomerNumber = null, RowVersion = null } == b with { Id = 0, CustomerNumber = null, RowVersion = null };
    /// <summary>
    /// Kundennummer. Bei einem verknüpften Kunden dessen Nummer; eine eingetippte vorhandene Nummer übernimmt diesen
    /// Kunden (die Maske bindet beim Verlassen des Feldes). Ohne Verknüpfung: eigene Nummer für den neuen Kunden,
    /// leer = automatisch beim Speichern.
    /// </summary>
    [ObservableProperty] public partial string RecipientCustomerNumber { get; set; } = "";
    [ObservableProperty] public partial string RecipientName { get; set; } = "";
    [ObservableProperty] public partial string RecipientLine2 { get; set; } = "";
    [ObservableProperty] public partial string RecipientStreet { get; set; } = "";
    [ObservableProperty] public partial string RecipientPostcode { get; set; } = "";
    [ObservableProperty] public partial string RecipientCity { get; set; } = "";
    [ObservableProperty] public partial string RecipientCountry { get; set; } = "DE";
    [ObservableProperty] public partial string RecipientVatId { get; set; } = "";
    [ObservableProperty] public partial string RecipientEmail { get; set; } = "";
    /// <summary>Empfänger beim Speichern im Stamm anlegen bzw. aktualisieren.</summary>
    [ObservableProperty] public partial bool SaveRecipient { get; set; } = true;

    [ObservableProperty] public partial bool HasDeliveryAddress { get; set; }
    [ObservableProperty] public partial string DeliveryName { get; set; } = "";
    [ObservableProperty] public partial string DeliveryStreet { get; set; } = "";
    [ObservableProperty] public partial string DeliveryPostcode { get; set; } = "";
    [ObservableProperty] public partial string DeliveryCity { get; set; } = "";
    [ObservableProperty] public partial string DeliveryCountry { get; set; } = "DE";

    partial void OnSelectedRecipientChanged(Recipient? oldValue, Recipient? newValue)
    {
        if (newValue is null || _loading || _syncingSelection) return;
        // Bisheriger Kunde ist der verknüpfte (die Auswahl kann z. B. nach dem Öffnen noch leer sein)
        ApplyRecipient(Recipients.FirstOrDefault(r => r.Id == RecipientId) ?? oldValue, newValue);
    }

    /// <summary>Auswahl „Aus Stamm“ nur nachführen (nach Speichern/Nummerneingabe), ohne Felder zu überschreiben.</summary>
    private void SyncSelection(Recipient? item)
    {
        _syncingSelection = true;
        try { SelectedRecipient = item; }
        finally { _syncingSelection = false; }
    }

    /// <summary>Übernimmt einen Stammkunden in die Empfängerfelder und verknüpft die Rechnung mit ihm.</summary>
    private void ApplyRecipient(Recipient? previous, Recipient value)
    {
        if (previous is null || previous.Id != value.Id)
        {
            // Ansprechpartner und Lieferanschrift gehören zum bisherigen Kunden – nicht auf den neuen übertragen.
            // Ein eigener (abweichender) Ansprechpartner bleibt stehen.
            if (string.IsNullOrWhiteSpace(ContactPerson) || ContactPerson.Trim() == (previous?.DefaultContact ?? "").Trim())
                ContactPerson = value.DefaultContact ?? "";
            ClearDeliveryAddress();
        }

        RecipientId = value.Id;
        _recipientRowVersion = value.RowVersion;
        _recipientBaseline = value;
        SetCustomerNumber(value.CustomerNumber);
        FillRecipientFields(value);
    }

    private void FillRecipientFields(Recipient value)
    {
        var a = value.Address;
        RecipientName = a.Name;
        RecipientLine2 = a.Line2 ?? "";
        RecipientStreet = a.Street;
        RecipientPostcode = a.Postcode;
        RecipientCity = a.City;
        RecipientCountry = a.CountryCode;
        RecipientVatId = value.VatId ?? "";
        RecipientEmail = value.ElectronicAddress ?? "";
    }

    private void ClearDeliveryAddress()
    {
        HasDeliveryAddress = false;
        DeliveryName = DeliveryStreet = DeliveryPostcode = DeliveryCity = "";
        DeliveryCountry = "DE";
    }

    private void SetCustomerNumber(string? number)
    {
        _settingNumber = true;
        try { RecipientCustomerNumber = number ?? ""; }
        finally { _settingNumber = false; }
    }

    internal const string UnknownNumberWhileLinked =
        "Die Kundennummer „{0}“ gibt es noch nicht. Die Nummer eines vorhandenen Kunden lässt sich unter „Stammdaten → Empfänger…“ ändern; " +
        "für einen anderen, neuen Kunden bitte „Neuer Kunde“ wählen.";

    partial void OnRecipientCustomerNumberChanged(string value)
    {
        if (_loading || _settingNumber) return;
        var number = CustomerNumbers.Normalize(value);
        var linked = RecipientId is long id ? _services.Recipients.Get(id) : null;
        if (linked is not null && (number is null || CustomerNumbers.Same(number, linked.CustomerNumber)))
        {
            SetCustomerNumber(linked.CustomerNumber); // geleert oder unverändert: bleibt beim verknüpften Kunden
            return;
        }
        if (number is null) return;

        if (_services.Recipients.GetByCustomerNumber(number) is { } match)
        {
            // Vorhandene Nummer: diesen Kunden übernehmen (wie die Auswahl aus dem Stamm) – direkt, denn ist er in der
            // Auswahl schon markiert, löst das Setzen der Auswahl nichts aus
            ApplyRecipient(linked is null ? null : Recipients.FirstOrDefault(r => r.Id == linked.Id) ?? linked, match);
            SyncSelection(ShowInList(match));
        }
        else if (linked is not null)
        {
            _ui.Info(string.Format(De.Culture, UnknownNumberWhileLinked, number));
            SetCustomerNumber(linked.CustomerNumber);
        }
        // sonst: eigene Nummer für den neuen Kunden (geprüft beim Speichern)
    }

    /// <summary>Stand des Kunden in der Auswahlliste aktualisieren bzw. einfügen; liefert den Listeneintrag.</summary>
    private Recipient ShowInList(Recipient recipient)
    {
        _syncingSelection = true; // ersetzt die Liste den markierten Eintrag, setzt WPF die Auswahl kurz auf null
        try
        {
            var index = Recipients.ToList().FindIndex(r => r.Id == recipient.Id);
            if (index < 0) Recipients.Insert(0, recipient);
            else if (!Equals(Recipients[index], recipient)) Recipients[index] = recipient;
            return Recipients[Math.Max(index, 0)];
        }
        finally { _syncingSelection = false; }
    }

    /// <summary>Löst die Verknüpfung zum bisherigen Kunden und leert die Empfängerfelder (neuer Kunde).</summary>
    [RelayCommand(CanExecute = nameof(CanChangeRecipient))]
    private void NewRecipient()
    {
        if (!CanChangeRecipient) return;
        RecipientId = null;
        _recipientRowVersion = null;
        _recipientBaseline = null;
        SelectedRecipient = null;
        SetCustomerNumber(null);
        RecipientName = RecipientLine2 = RecipientStreet = RecipientPostcode = RecipientCity = RecipientVatId = RecipientEmail = "";
        RecipientCountry = "DE";
        ContactPerson = "";
        ClearDeliveryAddress();
    }

    /// <summary>
    /// Legt den Empfänger im Stamm an bzw. aktualisiert den verknüpften (<see cref="RecipientId"/>). Hat sich der Name
    /// eines verknüpften Kunden deutlich geändert, wird gefragt: umbenennen, als neuen Kunden anlegen oder abbrechen.
    /// Mehrbenutzerbetrieb: Wurde der verknüpfte Kunde seit der Übernahme in einer anderen Sitzung geändert oder
    /// gelöscht, wird nichts gespeichert (Meldung).
    /// </summary>
    /// <returns>Gespeicherter Stammsatz (mit Kundennummer) oder <c>null</c> bei Abbruch/Fehler.</returns>
    private Recipient? SaveToRecipientMaster(Recipient recipient)
    {
        var linked = RecipientId is long id ? _services.Recipients.Get(id) : null;
        if (linked is null && RecipientId is not null && _recipientRowVersion is not null)
        {
            // Der Kunde war beim Übernehmen noch im Stamm – nicht still unter derselben Nummer neu anlegen
            RecipientDeletedElsewhere();
            return null;
        }
        // Nur fragen, wenn hier der Name geändert wurde – nicht, wenn eine andere Sitzung den Kunden umbenannt hat
        if (linked is not null && !SameRecipientData(recipient, _recipientBaseline)
            && CustomerNumbers.NameChangedSignificantly(linked.Address.Name, recipient.Address.Name))
        {
            var answer = _ui.AskYesNoCancel(
                $"Der Name von Kunde {linked.CustomerNumber} wurde geändert:\n„{linked.Address.Name}“ → „{recipient.Address.Name}“\n\n" +
                $"Ja – Kunde {linked.CustomerNumber} umbenennen (der Stammsatz wird geändert)\n" +
                "Nein – als neuen Kunden mit eigener Kundennummer anlegen\n" +
                "Abbrechen – nicht speichern");
            if (answer is null) return null;
            if (answer == false) { linked = null; recipient = recipient with { CustomerNumber = null }; }
        }

        try
        {
            long savedId;
            if (linked is not null)
            {
                // Die Nummer eines vorhandenen Kunden ändert sich nur im Empfänger-Stamm. Nur speichern, wenn die Maske
                // gegenüber ihrem Ausgangsstand geändert wurde (und vom Stamm abweicht) – mit Konfliktprüfung
                var update = recipient with { Id = linked.Id, CustomerNumber = linked.CustomerNumber, RowVersion = _recipientRowVersion };
                if (!SameRecipientData(recipient, _recipientBaseline) && !SameRecipientData(recipient, linked))
                    _services.Recipients.Update(update);
                savedId = linked.Id;
            }
            else
            {
                var number = CustomerNumbers.Normalize(recipient.CustomerNumber);
                if (CustomerNumbers.Problem(number) is { } problem) { _ui.Error(problem); return null; }
                if (_services.Recipients.GetByCustomerNumber(number) is { } owner)
                {
                    _ui.Error($"Die Kundennummer „{number}“ gehört schon zu „{owner.Address.Name}“. Diesen Kunden über die Auswahl " +
                              "übernehmen oder das Feld Kundennummer leeren (dann wird eine neue Nummer vergeben).");
                    return null;
                }
                savedId = _services.Recipients.Insert(recipient with { Id = 0, CustomerNumber = number });
            }
            var saved = _services.Recipients.Get(savedId)!;
            RecipientId = saved.Id;
            _recipientRowVersion = saved.RowVersion;
            _recipientBaseline = recipient;
            SetCustomerNumber(saved.CustomerNumber);
            SyncSelection(ShowInList(saved)); // Auswahl zeigt den tatsächlich verknüpften Kunden (neu oder umbenannt)
            return saved;
        }
        catch (CustomerNumberInUseException ex)
        {
            _ui.Error(ex.Message);
            return null;
        }
        catch (ConcurrencyConflictException)
        {
            _ui.Error($"Der Kunde {linked!.CustomerNumber} „{linked.Address.Name}“ wurde inzwischen in einer anderen Sitzung im " +
                      "Empfänger-Stamm geändert. Es wurde nichts gespeichert.\n\n" +
                      "Um nur die Rechnung zu speichern, „Im Empfänger-Stamm speichern/aktualisieren“ abwählen. Um die aktuellen " +
                      "Angaben des Kunden zu übernehmen, ihn unter „Aus Stamm“ erneut wählen.");
            ShowInList(linked); // „Aus Stamm“ bietet den aktuellen Stand an
            return null;
        }
        catch (RecordDeletedException)
        {
            RecipientDeletedElsewhere();
            return null;
        }
    }

    /// <summary>
    /// Der verknüpfte Kunde wurde in einer anderen Sitzung aus dem Stamm gelöscht: Meldung, Verknüpfung lösen (die
    /// Empfängerfelder bleiben). Beim nächsten Speichern wird er als neuer Kunde angelegt.
    /// </summary>
    private void RecipientDeletedElsewhere()
    {
        var number = RecipientCustomerNumber.Trim();
        var name = RecipientName.Trim();
        _ui.Error($"Der Kunde {number} „{name}“ wurde inzwischen in einer anderen Sitzung aus dem Empfänger-Stamm gelöscht. Es wurde nichts gespeichert.\n\n" +
                  "Beim nächsten Speichern wird der Empfänger als neuer Kunde angelegt. Soll er nicht wieder in den Stamm, " +
                  "„Im Empfänger-Stamm speichern/aktualisieren“ abwählen.");
        if (RecipientId is long id && Recipients.FirstOrDefault(r => r.Id == id) is { } entry)
        {
            _syncingSelection = true;
            try
            {
                if (ReferenceEquals(SelectedRecipient, entry)) SelectedRecipient = null;
                Recipients.Remove(entry);
            }
            finally { _syncingSelection = false; }
        }
        RecipientId = null;
        _recipientRowVersion = null;
        _recipientBaseline = null;
    }

    /// <summary>Empfänger und Lieferanschrift einer gespeicherten Rechnung laden.</summary>
    private void LoadRecipient(Invoice inv)
    {
        RecipientId = inv.RecipientId;
        // Kundennummer: beim verknüpften Kunden die aktuelle aus dem Stamm (sie ist seine Kennung); Korrekturen behalten
        // den Stand der Ursprungsrechnung. Ohne (gültige) Verknüpfung, aber mit Nummer eines Stammkunden: mit diesem
        // verknüpfen – sonst würde das Speichern die Nummer als „schon vergeben“ ablehnen.
        Recipient? linked = null;
        if (!IsCorrection)
        {
            linked = inv.RecipientId is long rid ? _services.Recipients.Get(rid) : null;
            linked ??= _services.Recipients.GetByCustomerNumber(inv.Recipient.CustomerNumber);
            if (linked is not null) RecipientId = linked.Id;
        }
        _recipientRowVersion = linked?.RowVersion;
        _recipientBaseline = inv.Recipient;
        SetCustomerNumber(linked?.CustomerNumber ?? inv.Recipient.CustomerNumber);
        // Verknüpften Kunden in der Auswahl zeigen (ohne die Felder zu überschreiben – beim Laden greift der Handler nicht)
        if (linked is not null) SelectedRecipient = Recipients.FirstOrDefault(r => r.Id == linked.Id);
        FillRecipientFields(inv.Recipient);

        if (inv.DeliveryAddress is { } d)
        {
            HasDeliveryAddress = true;
            DeliveryName = d.Name; DeliveryStreet = d.Street; DeliveryPostcode = d.Postcode; DeliveryCity = d.City; DeliveryCountry = d.CountryCode;
        }
    }
}
