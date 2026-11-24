using Ferdinand.App.ViewModels;
using Ferdinand.Application;

namespace Ferdinand.App.Tests;

/// <summary>Admin-PIN: sperrt Absendefirmen und Layout, Entsperren je Sitzung, PIN festlegen/ändern/entfernen über das Menü.</summary>
public sealed class AdminPinUiTests : AppTestContext
{
    private void SetPinInOtherSession(string pin) =>
        new AdminLock(new Ferdinand.Data.SettingsRepository(Services.Database)).SetPin(pin);

    [Fact]
    public void Senders_WithoutPin_AreEditable()
    {
        var page = new SendersViewModel(Services, Ui);
        Assert.False(page.IsLocked);
        Assert.True(page.SaveCommand.CanExecute(null));
        Assert.True(page.EditLayoutCommand.CanExecute(null));
    }

    [Fact]
    public void Senders_WithPin_AreLocked_UntilUnlocked()
    {
        SetPinInOtherSession("4711");
        var page = new SendersViewModel(Services, Ui);

        Assert.True(page.IsLocked);
        Assert.False(page.CanEdit);
        foreach (var command in new[] { page.NewCommand, page.SaveCommand, page.UploadTemplateCommand, page.RemoveTemplateCommand, page.EditLayoutCommand })
            Assert.False(command.CanExecute(null));

        // Auch am Befehl vorbei (z. B. Rückfrage beim Schließen) wird nichts gespeichert
        Assert.False(page.TrySave());
        Assert.Contains(Ui.Messages, m => m.Contains("durch die Admin-PIN gesperrt"));

        Ui.PinAnswers.Enqueue("0000");
        page.UnlockCommand.Execute(null);
        Assert.True(page.IsLocked);
        Assert.Contains(Ui.Messages, m => m == "ERROR: Die PIN ist falsch.");

        Ui.PinAnswers.Enqueue("4711");
        page.UnlockCommand.Execute(null);
        Assert.False(page.IsLocked);
        Assert.True(page.SaveCommand.CanExecute(null));
        Assert.True(page.TrySave());

        Assert.False(new SendersViewModel(Services, Ui).IsLocked); // gilt für die ganze Sitzung
    }

    [Fact]
    public void LayoutEditor_RefusesSave_WhenLocked()
    {
        var sender = Services.Senders.List().First();
        var editor = new LayoutEditorViewModel(Services, Ui, sender);
        SetPinInOtherSession("4711");

        Assert.False(editor.TrySave());
        Assert.Contains(Ui.Messages, m => m.Contains("durch die Admin-PIN gesperrt"));
        Assert.Null(Services.Senders.GetLayout(sender.Id));
    }

    [Fact]
    public void AdminPin_SetChangeRemove_ViaMenu()
    {
        var main = new MainViewModel(Services, Ui, new SettingsStore(Dir, Dir, Dir));

        // festlegen (zu kurz → Fehler)
        Ui.PinAnswers.Enqueue("12");
        main.EditAdminPinCommand.Execute(null);
        Assert.False(Services.AdminLock.IsPinSet);
        Assert.Contains(Ui.Messages, m => m.Contains("mindestens 4 Zeichen"));

        Ui.PinAnswers.Enqueue("4711");
        main.EditAdminPinCommand.Execute(null);
        Assert.True(Services.AdminLock.IsPinSet);
        Assert.True(Services.AdminLock.IsUnlocked); // wer die PIN setzt, bleibt in dieser Sitzung entsperrt

        // ändern: falsche bisherige PIN
        Ui.PinAnswers.Enqueue("0000");
        main.EditAdminPinCommand.Execute(null);
        Assert.Contains(Ui.Messages, m => m.Contains("Die PIN ist falsch.") && m.Contains("pin-reset"));

        // ändern
        Ui.PinAnswers.Enqueue("4711");
        Ui.PinAnswers.Enqueue("neu-123");
        main.EditAdminPinCommand.Execute(null);
        Assert.True(Services.AdminLock.Verify("neu-123"));

        // entfernen (leere neue PIN, Rückfrage bestätigt)
        Ui.PinAnswers.Enqueue("neu-123");
        Ui.PinAnswers.Enqueue("");
        main.EditAdminPinCommand.Execute(null);
        Assert.False(Services.AdminLock.IsPinSet);
        Assert.Contains(Ui.Messages, m => m.StartsWith("CONFIRM: Admin-PIN entfernen?"));
    }
}
