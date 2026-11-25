using Ferdinand.App.Services;
using Ferdinand.Application;

namespace Ferdinand.App.ViewModels;

/// <summary>
/// Admin-PIN festlegen, ändern oder entfernen (Sperre für Firmenstammdaten, Briefbogen und Layout). Ist schon eine
/// PIN festgelegt, muss sie zuerst eingegeben werden; eine leere neue PIN entfernt sie.
/// </summary>
internal sealed class AdminPinFlow(AdminLock adminLock, IUiService ui)
{
    internal const string PinResetHint =
        "Bei vergessener PIN: im Datenordner eine leere Datei „pin-reset“ anlegen und FERDInAND neu starten – die PIN wird dann entfernt.";

    public void Run()
    {
        var hadPin = adminLock.IsPinSet;
        if (hadPin)
        {
            var current = ui.AskPin("Admin-PIN ändern", "Bitte zuerst die bisherige Admin-PIN eingeben.");
            if (current is null) return;
            if (!adminLock.TryUnlock(current)) { ui.Error("Die PIN ist falsch.\n\n" + PinResetHint); return; }
        }

        var message = hadPin
            ? "Neue Admin-PIN eingeben. Beide Felder leer lassen, um die PIN zu entfernen – dann ist nichts mehr gesperrt."
            : $"Mit einer Admin-PIN lassen sich Firmenstammdaten, Briefbogen und Layout nur noch nach Eingabe der PIN ändern. " +
              $"Sie gilt für alle Benutzer dieses Datenordners. Mindestens {AdminLock.MinLength} Zeichen.";
        var pin = ui.AskPin(hadPin ? "Admin-PIN ändern" : "Admin-PIN festlegen", message, confirm: true);
        if (pin is null) return;

        if (pin.Length == 0 && hadPin)
        {
            if (!ui.Confirm("Admin-PIN entfernen?\n\nDanach kann jeder Benutzer Firmenstammdaten, Briefbogen und Layout ändern.")) return;
            adminLock.RemovePin();
            ui.Info("Die Admin-PIN wurde entfernt.");
            return;
        }
        if (AdminLock.Problem(pin) is { } problem) { ui.Error(problem); return; }
        adminLock.SetPin(pin);
        ui.Info((hadPin ? "Die Admin-PIN wurde geändert." : "Die Admin-PIN ist festgelegt.") +
                " In dieser Sitzung bleibt die Bearbeitung freigegeben; nach dem nächsten Start ist sie gesperrt.\n\n" + PinResetHint);
    }
}
