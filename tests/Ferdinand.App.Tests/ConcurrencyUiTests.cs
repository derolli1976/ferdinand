using Ferdinand.App.Services;
using Ferdinand.App.ViewModels;
using Ferdinand.Application;
using Ferdinand.Core.Model;
using Ferdinand.Data;
using Ferdinand.Output.Layout;
using Ferdinand.TestSupport;

namespace Ferdinand.App.Tests;

/// <summary>
/// Mehrbenutzerbetrieb in den Stammdaten-Fenstern: Konflikt beim Speichern (neu laden / weiter bearbeiten, nie
/// überschreiben), gelöschte Datensätze, kein Fehlkonflikt nach eigenen Änderungen. Die „andere Sitzung“ arbeitet mit
/// eigenen Diensten auf derselben Datenbank.
/// </summary>
public sealed class ConcurrencyUiTests : AppTestContext
{
    private readonly AppServices _other;

    public ConcurrencyUiTests() => _other = new AppServices(new AppSettings { DataDirectory = Dir });

    private const string ConflictText = "wurde inzwischen in einer anderen Sitzung geändert";
    private const string DeletedText = "wurde inzwischen in einer anderen Sitzung gelöscht";

    private bool AskedConflict => Ui.Messages.Any(m => m.StartsWith("CONFIRM:") && m.Contains(ConflictText));

    private long AddRecipient(string name = "Kunde AG") => Services.Recipients.Insert(
        new Recipient { Address = new Address { Name = name, Street = "Weg 1", Postcode = "11111", City = "Ort" } });

    private RecipientsViewModel Recipients(long select)
    {
        var vm = new RecipientsViewModel(Services, Ui);
        vm.Selected = vm.Items.Single(r => r.Id == select);
        return vm;
    }

    /// <summary>Die andere Sitzung ändert die Stammdaten der Firma.</summary>
    private void OtherChangesSender(string city = "Anderswo")
    {
        var s = _other.Senders.Get(SenderId)!;
        _other.Senders.Update(s with { Address = s.Address with { City = city } });
    }

    // ------------------------------------------------------------------ Empfänger

    [Fact]
    public void Recipients_SaveTwice_NoFalseConflict()
    {
        var vm = Recipients(AddRecipient());
        vm.Street = "Weg 2";
        Assert.True(vm.TrySave());
        vm.Street = "Weg 3";
        Assert.True(vm.TrySave());

        Assert.Equal("Weg 3", Services.Recipients.Search(null).Single().Address.Street);
        Assert.False(AskedConflict);
    }

    [Fact]
    public void Recipients_Conflict_Reload_DiscardsOwnChanges()
    {
        var id = AddRecipient();
        var vm = Recipients(id);
        var r = _other.Recipients.Get(id)!;
        _other.Recipients.Update(r with { Address = r.Address with { City = "Anderswo" } });

        vm.Street = "Mein Weg";
        Ui.ConfirmAnswer = true; // Ja = neu laden
        Assert.False(vm.TrySave());

        Assert.True(AskedConflict);
        Assert.Contains(Ui.Messages, m => m.Contains("Der Empfänger „Kunde AG“") && m.Contains("Ja = neu laden") && m.Contains("Nein = weiter bearbeiten"));
        var stored = Services.Recipients.Get(id)!;
        Assert.Equal(("Weg 1", "Anderswo"), (stored.Address.Street, stored.Address.City)); // nichts überschrieben
        Assert.Equal(("Weg 1", "Anderswo"), (vm.Street, vm.City));                         // neu geladen
        Assert.False(vm.IsDirty);

        // nach dem Neuladen gilt der neue Stand – Speichern klappt
        vm.Street = "Mein Weg";
        Assert.True(vm.TrySave());
        Assert.Equal("Mein Weg", Services.Recipients.Get(id)!.Address.Street);
    }

    [Fact]
    public void Recipients_Conflict_ContinueEditing_KeepsInput_NeverOverwrites()
    {
        var id = AddRecipient();
        var vm = Recipients(id);
        var r = _other.Recipients.Get(id)!;
        _other.Recipients.Update(r with { Address = r.Address with { City = "Anderswo" } });

        vm.Street = "Mein Weg";
        Ui.ConfirmAnswer = false; // Nein = weiter bearbeiten
        Assert.False(vm.TrySave());
        Assert.Equal("Mein Weg", vm.Street);
        Assert.True(vm.IsDirty);

        // auch ein zweiter Versuch überschreibt nicht
        Assert.False(vm.TrySave());
        Assert.Equal(2, Ui.Messages.Count(m => m.Contains(ConflictText)));
        Assert.Equal(("Weg 1", "Anderswo"), (Services.Recipients.Get(id)!.Address.Street, Services.Recipients.Get(id)!.Address.City));
    }

    [Fact]
    public void Recipients_Conflict_WhenSwitchingRecord_ReloadStaysOnRecord()
    {
        var first = AddRecipient("Erster");
        var second = AddRecipient("Zweiter");
        var vm = Recipients(first);
        var r = _other.Recipients.Get(first)!;
        _other.Recipients.Update(r with { Address = r.Address with { City = "Anderswo" } });

        vm.Street = "Mein Weg";
        Ui.AskAnswer = true;      // ungespeicherte Änderungen: speichern
        Ui.ConfirmAnswer = true;  // Konflikt: neu laden
        vm.Selected = vm.Items.Single(i => i.Id == second);

        Assert.True(AskedConflict);
        Assert.Equal(first, vm.Selected!.Id);
        Assert.Equal("Anderswo", vm.City);
        Assert.False(vm.IsDirty);
        Assert.Equal("Weg 1", Services.Recipients.Get(first)!.Address.Street);
    }

    [Fact]
    public void Recipients_DeletedInOtherSession_ShowsHint_AndReloadsList()
    {
        var id = AddRecipient();
        var vm = Recipients(id);
        _other.Recipients.Delete(id);

        vm.Street = "Mein Weg";
        Assert.False(vm.TrySave());

        Assert.Contains(Ui.Messages, m => m.StartsWith("ERROR:") && m.Contains("Der Empfänger „Kunde AG“") && m.Contains(DeletedText));
        Assert.Empty(vm.Items);
        Assert.Null(vm.Selected);
        Assert.False(vm.IsDirty);
        Assert.Empty(Services.Recipients.Search(null)); // nicht wieder angelegt
    }

    // ------------------------------------------------------------------ Absendefirmen: Stammdaten

    [Fact]
    public void Senders_SaveTwice_NoFalseConflict()
    {
        var vm = new SendersViewModel(Services, Ui);
        vm.City = "Erste Stadt";
        Assert.True(vm.TrySave());
        vm.City = "Zweite Stadt";
        Assert.True(vm.TrySave());

        Assert.Equal("Zweite Stadt", Services.Senders.Get(SenderId)!.Address.City);
        Assert.False(AskedConflict);
    }

    [Fact]
    public void Senders_Conflict_Reload_DiscardsOwnChanges()
    {
        var vm = new SendersViewModel(Services, Ui);
        OtherChangesSender();

        vm.Street = "Mein Weg 1";
        Ui.ConfirmAnswer = true;
        Assert.False(vm.TrySave());

        Assert.Contains(Ui.Messages, m => m.StartsWith("CONFIRM: Die Absendefirma „Etiketten“") && m.Contains(ConflictText));
        var stored = Services.Senders.Get(SenderId)!;
        Assert.Equal("Anderswo", stored.Address.City);
        Assert.Equal("Industriestraße 12", stored.Address.Street);
        Assert.Equal(("Industriestraße 12", "Anderswo"), (vm.Street, vm.City));
        Assert.False(vm.IsDirty);

        vm.Street = "Mein Weg 1";
        Assert.True(vm.TrySave());
        Assert.Equal(("Mein Weg 1", "Anderswo"), (Services.Senders.Get(SenderId)!.Address.Street, Services.Senders.Get(SenderId)!.Address.City));
    }

    [Fact]
    public void Senders_Conflict_ContinueEditing_KeepsInput()
    {
        var vm = new SendersViewModel(Services, Ui);
        OtherChangesSender();

        vm.Street = "Mein Weg 1";
        Ui.ConfirmAnswer = false;
        Assert.False(vm.TrySave());

        Assert.True(AskedConflict);
        Assert.Equal("Mein Weg 1", vm.Street);
        Assert.True(vm.IsDirty);
        Assert.Equal("Industriestraße 12", Services.Senders.Get(SenderId)!.Address.Street);
    }

    [Fact]
    public void Senders_DeletedInOtherSession_ShowsHint_AndReloadsList()
    {
        var second = AddSender(Samples.Sender() with { ShortName = "Zweite" });
        var vm = new SendersViewModel(Services, Ui);
        vm.Selected = vm.Items.Single(s => s.Id == second);
        using (var c = _other.Database.Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = $"DELETE FROM senders WHERE id = {second};";
            cmd.ExecuteNonQuery();
        }

        vm.City = "Neu";
        Assert.False(vm.TrySave());

        Assert.Contains(Ui.Messages, m => m.StartsWith("ERROR: Die Absendefirma „Zweite“") && m.Contains(DeletedText));
        Assert.Equal(SenderId, Assert.Single(vm.Items).Id);
        Assert.Equal(SenderId, vm.Selected!.Id);
        Assert.False(vm.IsDirty);
    }

    // ------------------------------------------------------------------ Absendefirmen: Briefbogen und Layout

    [Fact]
    public void Senders_UploadTemplate_ThenSaveMasterData_NoFalseConflict()
    {
        var vm = new SendersViewModel(Services, Ui);
        vm.City = "Neue Stadt"; // ungespeicherte Eingabe bleibt beim Hochladen stehen
        Ui.PickFile = RepoPaths.Letterhead("service");
        vm.UploadTemplateCommand.Execute(null);
        Assert.NotNull(Services.Senders.GetTemplate(SenderId));

        Assert.True(vm.TrySave());
        Assert.Equal("Neue Stadt", Services.Senders.Get(SenderId)!.Address.City);

        vm.RemoveTemplateCommand.Execute(null); // Bestätigung: Ui.ConfirmAnswer = true
        Assert.Null(Services.Senders.GetTemplate(SenderId));
        vm.City = "Dritte Stadt";
        Assert.True(vm.TrySave());
        Assert.False(AskedConflict);
    }

    [Fact]
    public void Senders_UploadTemplate_SwitchAndBack_Save_NoFalseConflict()
    {
        var second = AddSender(Samples.Sender() with { ShortName = "Zweite" });
        var vm = new SendersViewModel(Services, Ui);
        vm.Selected = vm.Items.Single(s => s.Id == SenderId);
        Ui.PickFile = RepoPaths.Letterhead("service");
        vm.UploadTemplateCommand.Execute(null);

        vm.Selected = vm.Items.Single(s => s.Id == second);
        vm.Selected = vm.Items.Single(s => s.Id == SenderId); // Listeneintrag trägt noch den alten Stand
        vm.City = "Neue Stadt";
        Assert.True(vm.TrySave());
        Assert.False(AskedConflict);
    }

    [Fact]
    public void Senders_UploadTemplate_Conflict_NothingStored()
    {
        var vm = new SendersViewModel(Services, Ui);
        OtherChangesSender();

        Ui.PickFile = RepoPaths.Letterhead("service");
        Ui.ConfirmAnswer = false;
        vm.UploadTemplateCommand.Execute(null);

        Assert.True(AskedConflict);
        Assert.Null(Services.Senders.GetTemplate(SenderId));
        Assert.DoesNotContain(Ui.Messages, m => m.StartsWith("INFO: Briefbogen gespeichert"));
    }

    [Fact]
    public void Senders_UploadTemplate_ThenLayoutEditor_ThenMasterData_NoFalseConflict()
    {
        var vm = new SendersViewModel(Services, Ui);
        Ui.PickFile = RepoPaths.Letterhead("service");
        vm.UploadTemplateCommand.Execute(null);

        vm.EditLayoutCommand.Execute(null);
        var editor = Assert.Single(Ui.OpenedLayoutEditors);
        Assert.True(editor.HasTemplate);
        editor.AddressY = 60;
        Assert.True(editor.TrySave());
        Assert.Equal(60, Services.Workflow.LoadTemplate(SenderId).Layout.Address.Y);

        vm.City = "Neue Stadt";
        Assert.True(vm.TrySave());
        Assert.False(AskedConflict);
    }

    [Fact]
    public void LayoutEditor_SaveTwice_NoFalseConflict()
    {
        var editor = new LayoutEditorViewModel(Services, Ui, Services.Senders.Get(SenderId)!);
        editor.AddressY = 60;
        Assert.True(editor.TrySave());
        editor.AddressY = 62;
        Assert.True(editor.TrySave());
        Assert.Equal(62, Services.Workflow.LoadTemplate(SenderId).Layout.Address.Y);
        Assert.False(AskedConflict);
    }

    [Fact]
    public void LayoutEditor_Conflict_Reload_ShowsOtherLayout_AndSendersKeepOldState()
    {
        var vm = new SendersViewModel(Services, Ui);
        vm.EditLayoutCommand.Execute(null);
        var editor = Assert.Single(Ui.OpenedLayoutEditors);
        _other.Workflow.SaveLayout(SenderId, LayoutConfig.Default with { Info = new Block(120, 45, 70) });

        editor.AddressY = 60;
        Ui.ConfirmAnswer = true;
        Assert.False(editor.TrySave());

        Assert.True(AskedConflict);
        Assert.True(editor.ReloadedAfterConflict);
        Assert.False(editor.IsDirty);
        Assert.Equal((120, LayoutConfig.Default.Address.Y), (editor.InfoX, editor.AddressY));
        Assert.Equal(120, Services.Workflow.LoadTemplate(SenderId).Layout.Info.X);

        // mit dem neu geladenen Stand lässt sich speichern
        editor.AddressY = 60;
        Assert.True(editor.TrySave());
        var layout = Services.Workflow.LoadTemplate(SenderId).Layout;
        Assert.Equal((120, 60), (layout.Info.X, layout.Address.Y));

        // Das Firmenfenster übernimmt den fremden Stand nicht: sein Speichern meldet den Konflikt
        Ui.Messages.Clear();
        Ui.ConfirmAnswer = false;
        vm.City = "Neue Stadt";
        Assert.False(vm.TrySave());
        Assert.True(AskedConflict);
    }

    [Fact]
    public void LayoutEditor_Conflict_ContinueEditing_KeepsInput()
    {
        var editor = new LayoutEditorViewModel(Services, Ui, Services.Senders.Get(SenderId)!);
        OtherChangesSender(); // Stammdaten, Briefbogen und Layout teilen sich einen Stand

        editor.AddressY = 60;
        Ui.ConfirmAnswer = false;
        Assert.False(editor.TrySave());

        Assert.True(AskedConflict);
        Assert.False(editor.ReloadedAfterConflict);
        Assert.True(editor.IsDirty);
        Assert.Equal(60, editor.AddressY);
        Assert.Equal(LayoutConfig.Default.Address.Y, Services.Workflow.LoadTemplate(SenderId).Layout.Address.Y);
    }

    [Fact]
    public void LayoutEditor_SenderDeleted_ShowsHint()
    {
        var second = AddSender(Samples.Sender() with { ShortName = "Zweite" });
        var editor = new LayoutEditorViewModel(Services, Ui, Services.Senders.Get(second)!);
        using (var c = _other.Database.Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = $"DELETE FROM senders WHERE id = {second};";
            cmd.ExecuteNonQuery();
        }

        editor.AddressY = 60;
        Assert.False(editor.TrySave());
        Assert.Contains(Ui.Messages, m => m.StartsWith("ERROR: Die Absendefirma „Zweite“") && m.Contains(DeletedText));
        Assert.False(editor.IsDirty); // Schließen ohne weitere Rückfrage
    }

    // ------------------------------------------------------------------ Datenstand beim Start

    [Fact]
    public void Start_RecordsDataLevel()
    {
        // Datenstand ist eingetragen: ein Programm mit niedrigerem Stand würde abgelehnt
        Assert.Throws<IncompatibleDatabaseException>(() => DataLevel.Ensure(Services.Database, DataLevel.Current - 1));
    }

    [Fact]
    public void Start_NewerProgramUsedDatabase_IsRejected()
    {
        DataLevel.Ensure(_other.Database, DataLevel.Current + 1); // eine neuere Version hat die Datenbank genutzt

        var ex = Assert.Throws<IncompatibleDatabaseException>(() => new AppServices(new AppSettings { DataDirectory = Dir }));
        Assert.Contains("Bitte Ferdinand aktualisieren", ex.Message);
        Assert.IsAssignableFrom<IOException>(ex); // auch der Demo-Start fängt sie ab und meldet sie
    }
}
