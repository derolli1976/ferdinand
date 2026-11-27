// Bedient FERDInAND für die Aufnahmen wie ein Mensch: Mauszeiger gleitet zum Element, echter Klick, Tippen Zeichen für
// Zeichen (SendInput, Unicode – unabhängig vom Tastaturlayout). Elemente findet die UI-Automation über ihren Namen oder
// über eine Beschriftung links davon (viele Felder der Rechnungsmaske haben keinen eigenen Namen).
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using WRect = System.Windows.Rect;

namespace TutorialBuild;

sealed partial class Bediener(int prozessId, VideoEinstellung v)
{
    static readonly TimeSpan Wartezeit = TimeSpan.FromSeconds(15);

    // ---------------------------------------------------------------- Fenster

    /// <summary>Alle Fenster der App (auch Dialoge, die im UIA-Baum unter dem Hauptfenster hängen), aktives zuerst.</summary>
    List<AutomationElement> Fenster()
    {
        var bedingung = new PropertyCondition(AutomationElement.ProcessIdProperty, prozessId);
        var liste = new List<AutomationElement>();
        foreach (AutomationElement oben in AutomationElement.RootElement.FindAll(TreeScope.Children, bedingung))
        {
            liste.Add(oben);
            foreach (AutomationElement f in oben.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window)))
                liste.Add(f);
        }
        var aktiv = Win32.GetForegroundWindow();
        // Zuerst das aktive Fenster, dann Dialoge (später geöffnet = weiter hinten im Baum) vor dem Hauptfenster
        return liste.OrderByDescending(f => f.Current.NativeWindowHandle == (int)aktiv).ThenByDescending(liste.IndexOf).ToList();
    }

    /// <summary>Wartet auf ein Fenster, dessen Titel so beginnt (oder mit <paramref name="regulaer"/> zum Muster passt).</summary>
    public AutomationElement FensterSuchen(string titelAnfang, bool regulaer = false)
    {
        var bis = DateTime.Now + Wartezeit;
        while (DateTime.Now < bis)
        {
            var f = Fenster().FirstOrDefault(x => regulaer
                ? Regex.IsMatch(x.Current.Name, titelAnfang)
                : x.Current.Name.StartsWith(titelAnfang, StringComparison.Ordinal));
            if (f is not null) return f;
            Thread.Sleep(250);
        }
        throw new TutorialException($"Fenster „{titelAnfang}…“ nicht gefunden. Offen: " + string.Join(", ", Fenster().Select(f => $"„{f.Current.Name}“")));
    }

    /// <summary>Legt ein Fenster genau auf den Aufnahmebereich (sichtbarer Rahmen ohne die unsichtbaren Ränder) und holt es nach vorn.</summary>
    public void FensterLegen(AutomationElement fenster)
    {
        var hwnd = (IntPtr)fenster.Current.NativeWindowHandle;
        Win32.ShowWindow(hwnd, 9);                       // SW_RESTORE (falls maximiert)
        var b = v.AufnahmeBereich;
        for (var versuch = 0; versuch < 3; versuch++)
        {
            Win32.GetWindowRect(hwnd, out var aussen);
            Win32.DwmGetWindowAttribute(hwnd, 9, out var sichtbar, Marshal.SizeOf<Win32.RECT>());
            int l = sichtbar.Left - aussen.Left, o = sichtbar.Top - aussen.Top, r = aussen.Right - sichtbar.Right, u = aussen.Bottom - sichtbar.Bottom;
            Win32.MoveWindow(hwnd, b[0] - l, b[1] - o, b[2] + l + r, b[3] + o + u, true);
            Thread.Sleep(200);
            Win32.DwmGetWindowAttribute(hwnd, 9, out sichtbar, Marshal.SizeOf<Win32.RECT>());
            if (sichtbar.Left == b[0] && sichtbar.Top == b[1] && sichtbar.Right - sichtbar.Left == b[2] && sichtbar.Bottom - sichtbar.Top == b[3]) break;
        }
        NachVorn(hwnd);
        Thread.Sleep(300);
    }

    static void NachVorn(IntPtr hwnd)
    {
        if (Win32.GetForegroundWindow() == hwnd) return;
        // Windows erlaubt SetForegroundWindow nur nach einer Eingabe dieses Prozesses. Eine Mausbewegung um 0 Pixel
        // zählt als Eingabe, ohne Nebenwirkung (ALT würde in Dialogen das Systemmenü aktivieren).
        Win32.MausNull();
        Win32.SetForegroundWindow(hwnd);
    }

    /// <summary>Meldung bestätigen: Klick auf „OK“ bzw. „Ja“ (in Windows-Dialogen als Pane sichtbar), sonst Eingabetaste.</summary>
    void Bestaetigen(string titel)
    {
        var fenster = FensterSuchen(titel);
        var hwnd = fenster.Current.NativeWindowHandle;
        var knopf = new[] { "OK", "Ja", "&Ja" }
            .Select(n => fenster.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, n)))
            .FirstOrDefault(e => e is not null && !e.Current.BoundingRectangle.IsEmpty);
        if (knopf is not null) Klicken(knopf, pause: false);
        else
        {
            NachVorn((IntPtr)hwnd);
            Thread.Sleep(300);
            Win32.Tasten([new(0x0D, false), new(0x0D, true)]);
        }
        var bis = DateTime.Now + TimeSpan.FromSeconds(5);
        while (Fenster().Any(f => f.Current.NativeWindowHandle == hwnd))
        {
            if (DateTime.Now > bis) throw new TutorialException($"Meldung „{titel}“ ließ sich nicht bestätigen.");
            Thread.Sleep(200);
        }
        Pause();
    }

    // ---------------------------------------------------------------- Elemente

    static readonly Condition Bedienbar = new OrCondition(
        new[] { ControlType.Button, ControlType.Edit, ControlType.ComboBox, ControlType.CheckBox, ControlType.RadioButton, ControlType.MenuItem,
                ControlType.ListItem, ControlType.DataItem, ControlType.Hyperlink, ControlType.TabItem, ControlType.Custom, ControlType.Group }
        .Select(t => (Condition)new PropertyCondition(AutomationElement.ControlTypeProperty, t)).ToArray());

    static readonly Condition Eingaben = new OrCondition(
        new[] { ControlType.Edit, ControlType.ComboBox, ControlType.Button, ControlType.CheckBox, ControlType.Custom }
        .Select(t => (Condition)new PropertyCondition(AutomationElement.ControlTypeProperty, t)).ToArray());

    /// <summary>„Name“, „Beschriftung#2“ (zweite Beschriftung) und „Beschriftung&gt;3“ (drittes Element rechts davon).</summary>
    public AutomationElement Finden(string angabe)
    {
        var m = Regex.Match(angabe, @"^(?<name>.+?)(#(?<nr>\d+))?(>(?<rechts>\d+))?$");
        var name = m.Groups["name"].Value.Trim();
        var nr = m.Groups["nr"].Success ? int.Parse(m.Groups["nr"].Value) : 1;
        var rechts = m.Groups["rechts"].Success ? int.Parse(m.Groups["rechts"].Value) : 0;
        var nurBeschriftung = m.Groups["nr"].Success || rechts > 0;
        var bis = DateTime.Now + Wartezeit;
        while (DateTime.Now < bis)
        {
            foreach (var fenster in Fenster())
            {
                if (!nurBeschriftung)
                {
                    var el = fenster.FindFirst(TreeScope.Descendants, new AndCondition(new PropertyCondition(AutomationElement.NameProperty, name), Bedienbar));
                    if (el is not null) return el;
                }
                var treffer = RechtsVonBeschriftung(fenster, name, nr, Math.Max(rechts, 1));
                if (treffer is not null) return treffer;
            }
            Thread.Sleep(300);
        }
        throw new TutorialException($"Element „{angabe}“ nicht gefunden.");
    }

    static AutomationElement? RechtsVonBeschriftung(AutomationElement fenster, string beschriftung, int nr, int rechts)
    {
        var texte = fenster.FindAll(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.NameProperty, beschriftung), new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text)));
        if (texte.Count < nr) return null;
        var lab = texte[nr - 1].Current.BoundingRectangle;
        var mitte = lab.Top + lab.Height / 2;
        var kandidaten = fenster.FindAll(TreeScope.Descendants, Eingaben).Cast<AutomationElement>()
            .Select(e => (E: e, R: e.Current.BoundingRectangle))
            .Where(k => !k.R.IsEmpty && k.R.Width > 0 && k.R.Left >= lab.Right - 4 && Math.Abs(k.R.Top + k.R.Height / 2 - mitte) <= Math.Max(lab.Height, 14))
            .Where(k => k.E.Current.ControlType != ControlType.Custom || k.E.Current.ClassName == "DatePicker")
            .ToList();
        // Teile zusammengesetzter Elemente (Textfeld in Auswahlliste oder Datumsfeld) nicht doppelt zählen
        kandidaten = kandidaten.Where(k => !kandidaten.Any(a => a.E != k.E && a.R.Contains(k.R) && a.R != k.R)).OrderBy(k => k.R.Left).ToList();
        return kandidaten.Count >= rechts ? kandidaten[rechts - 1].E : null;
    }

    /// <summary>Scrollt mit dem Mausrad, bis das Element im Fenster sichtbar ist.</summary>
    void SichtbarMachen(AutomationElement el)
    {
        var fenster = Fenster().FirstOrDefault(f => f.Current.BoundingRectangle.Contains(Mitte(el.Current.BoundingRectangle)) || f.Current.NativeWindowHandle == (int)Win32.GetForegroundWindow());
        if (fenster is null) return;
        var w = fenster.Current.BoundingRectangle;
        var vorher = WRect.Empty;
        for (var i = 0; i < 40; i++)
        {
            var r = el.Current.BoundingRectangle;
            if (r.Top >= w.Top + 40 && r.Bottom <= w.Bottom - 70) return;
            if (r == vorher) return;                    // lässt sich nicht weiter scrollen
            vorher = r;
            var x = Math.Clamp(r.Left + 20, w.Left + 20, w.Right - 20);
            Bewegen(x, w.Top + w.Height / 2);
            Win32.Rad(r.Top < w.Top + 40 ? 120 : -120);
            Thread.Sleep(120);
        }
    }

    static System.Windows.Point Mitte(WRect r) => new(r.Left + r.Width / 2, r.Top + r.Height / 2);

    // ---------------------------------------------------------------- Maus und Tastatur

    /// <summary>Gleitende Bewegung mit sanftem Anfahren und Abbremsen.</summary>
    public static void Bewegen(double x, double y)
    {
        Win32.GetCursorPos(out var p);
        var dx = x - p.X; var dy = y - p.Y;
        var weg = Math.Sqrt(dx * dx + dy * dy);
        if (weg < 2) return;
        var dauer = Math.Clamp(weg / 1400.0, 0.25, 0.8);
        var schritte = (int)(dauer * 100);
        var uhr = Stopwatch.StartNew();
        for (var i = 1; i <= schritte; i++)
        {
            var t = i / (double)schritte;
            var s = t < 0.5 ? 2 * t * t : 1 - Math.Pow(-2 * t + 2, 2) / 2;
            Win32.SetCursorPos((int)Math.Round(p.X + dx * s), (int)Math.Round(p.Y + dy * s));
            var soll = dauer * 1000 * i / schritte;
            var rest = soll - uhr.Elapsed.TotalMilliseconds;
            if (rest > 0) Thread.Sleep((int)rest);
        }
    }

    void Pause() => Thread.Sleep((int)(v.AktionPause * 1000));

    void Klicken(AutomationElement el, bool pause = true)
    {
        SichtbarMachen(el);
        var m = Mitte(el.Current.BoundingRectangle);
        Bewegen(m.X, m.Y);
        Thread.Sleep(150);
        Win32.Klick();
        if (pause) Pause();
    }

    void Schreiben(string text)
    {
        var abstand = 1000.0 / v.TippenProSekunde;
        foreach (var z in text)
        {
            if (z == '\n') Win32.Tasten([new(0x0D, false), new(0x0D, true)]);
            else if (z != '\r') Win32.Zeichen(z);
            Thread.Sleep((int)abstand);
        }
    }

    // ---------------------------------------------------------------- Aktionen

    public void Ausfuehren(Aktion a)
    {
        if (a.Klick is { } k) Klicken(Finden(k));
        else if (a.Tippen is { } t)
        {
            if (t.Feld is not null)
            {
                var el = Finden(t.Feld);
                // Datumsfeld: in seinen Textteil klicken
                if (el.Current.ControlType == ControlType.Custom)
                    el = el.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit)) ?? el;
                Klicken(el, pause: false);
            }
            Win32.Tasten([new(0x11, false), new(0x41, false), new(0x41, true), new(0x11, true)]);   // Strg+A: vorhandenen Inhalt ersetzen
            Thread.Sleep(100);
            Schreiben(t.Text!);
            Pause();
        }
        else if (a.Waehlen is { } w) Waehlen(w.Feld!, w.Wert!);
        else if (a.Menue is { } pfad)
        {
            Klicken(Finden(pfad[0]), pause: false);
            Thread.Sleep(300);
            foreach (var eintrag in pfad.Skip(1)) { Klicken(Finden(eintrag), pause: false); Thread.Sleep(300); }
            Pause();
        }
        else if (a.Zeigen is { } z)
        {
            var el = Finden(z);
            SichtbarMachen(el);
            var m = Mitte(el.Current.BoundingRectangle);
            Bewegen(m.X, m.Y);
            Pause();
        }
        else if (a.Fenster is { } f) FensterLegen(FensterSuchen(f));
        else if (a.Bestaetigen is { } b) Bestaetigen(b);
        else if (a.Taste is { } taste)
        {
            var vks = TastenCodes(taste)!;
            Win32.Tasten([.. vks.Select(c => new Win32.Taste(c, false)), .. vks.AsEnumerable().Reverse().Select(c => new Win32.Taste(c, true))]);
            Pause();
        }
        else if (a.Warten is { } s) Thread.Sleep((int)(s * 1000));
    }

    void Waehlen(string feld, string wert)
    {
        var liste = Finden(feld);
        Klicken(liste, pause: false);
        Thread.Sleep(400);
        if (liste.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var ec)
            && ((ExpandCollapsePattern)ec).Current.ExpandCollapseState == ExpandCollapseState.Collapsed)
        {
            ((ExpandCollapsePattern)ec).Expand();             // bearbeitbare Liste: Klick ins Textfeld öffnet sie nicht
            Thread.Sleep(400);
        }
        var bis = DateTime.Now + Wartezeit;
        while (DateTime.Now < bis)
        {
            foreach (AutomationElement eintrag in liste.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem)))
            {
                if (!Passt(eintrag, wert)) continue;
                if (eintrag.Current.IsOffscreen && eintrag.TryGetCurrentPattern(ScrollItemPattern.Pattern, out var si))
                {
                    ((ScrollItemPattern)si).ScrollIntoView();
                    Thread.Sleep(200);
                }
                var m = Mitte(eintrag.Current.BoundingRectangle);
                Bewegen(m.X, m.Y);
                Thread.Sleep(200);
                Win32.Klick();
                Pause();
                return;
            }
            Thread.Sleep(300);
        }
        throw new TutorialException($"Eintrag „{wert}“ in „{feld}“ nicht gefunden.");
    }

    /// <summary>Eintrag passt, wenn sein Name oder einer seiner Texte den Wert enthält (Name ist bei Datenobjekten oft der Typname).</summary>
    static bool Passt(AutomationElement eintrag, string wert)
    {
        if (eintrag.Current.Name.Contains(wert, StringComparison.Ordinal)) return true;
        foreach (AutomationElement t in eintrag.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text)))
            if (t.Current.Name.Contains(wert, StringComparison.Ordinal)) return true;
        return false;
    }

    // ---------------------------------------------------------------- Tasten

    static readonly Dictionary<string, ushort> Namen = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ENTER"] = 0x0D, ["TAB"] = 0x09, ["ESC"] = 0x1B, ["LEER"] = 0x20, ["ENTF"] = 0x2E, ["RUECK"] = 0x08,
        ["UP"] = 0x26, ["DOWN"] = 0x28, ["LEFT"] = 0x25, ["RIGHT"] = 0x27, ["POS1"] = 0x24, ["ENDE"] = 0x23,
        ["STRG"] = 0x11, ["ALT"] = 0x12, ["UMSCHALT"] = 0x10,
    };

    static ushort[]? TastenCodes(string taste)
    {
        var codes = new List<ushort>();
        foreach (var teil in taste.Split('+', StringSplitOptions.TrimEntries))
        {
            if (Namen.TryGetValue(teil, out var c)) codes.Add(c);
            else if (Regex.IsMatch(teil, "^F([1-9]|1[0-2])$", RegexOptions.IgnoreCase)) codes.Add((ushort)(0x6F + int.Parse(teil[1..])));
            else if (teil.Length == 1 && char.IsAsciiLetterOrDigit(teil[0])) codes.Add(char.ToUpperInvariant(teil[0]));
            else return null;
        }
        return codes.Count > 0 ? codes.ToArray() : null;
    }

    public static bool TasteGueltig(string taste) => TastenCodes(taste) is not null;
}

static partial class Win32
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)] struct EINGABE_UNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public EINGABE_UNION u; }

    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool SetProcessDpiAwarenessContext(IntPtr wert);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool SetCursorPos(int x, int y);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool GetCursorPos(out POINT p);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool SetForegroundWindow(IntPtr hwnd);
    [LibraryImport("user32.dll")] public static partial IntPtr GetForegroundWindow();
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool ShowWindow(IntPtr hwnd, int befehl);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool GetWindowRect(IntPtr hwnd, out RECT r);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] public static partial bool MoveWindow(IntPtr hwnd, int x, int y, int b, int h, [MarshalAs(UnmanagedType.Bool)] bool neuZeichnen);
    [LibraryImport("dwmapi.dll")] public static partial int DwmGetWindowAttribute(IntPtr hwnd, int attribut, out RECT r, int groesse);
    [LibraryImport("user32.dll")] private static partial uint SendInput(uint anzahl, [In] INPUT[] eingaben, int groesse);

    public readonly record struct Taste(ushort Code, bool Los);

    static void Senden(INPUT[] e)
    {
        if (SendInput((uint)e.Length, e, Marshal.SizeOf<INPUT>()) != e.Length)
            throw new TutorialException("Eingabe wurde von Windows abgelehnt (Bildschirm gesperrt oder Fenster mit höheren Rechten im Vordergrund?).");
    }

    public static void Tasten(IEnumerable<Taste> tasten) =>
        Senden(tasten.Select(t => new INPUT { type = 1, u = new EINGABE_UNION { ki = new KEYBDINPUT { wVk = t.Code, dwFlags = t.Los ? 2u : 0u } } }).ToArray());

    /// <summary>Ein Zeichen als Unicode-Eingabe (KEYEVENTF_UNICODE) – unabhängig vom Tastaturlayout.</summary>
    public static void Zeichen(char z) => Senden(
    [
        new INPUT { type = 1, u = new EINGABE_UNION { ki = new KEYBDINPUT { wScan = z, dwFlags = 4 } } },
        new INPUT { type = 1, u = new EINGABE_UNION { ki = new KEYBDINPUT { wScan = z, dwFlags = 4 | 2 } } },
    ]);

    public static void Klick() => Senden(
    [
        new INPUT { type = 0, u = new EINGABE_UNION { mi = new MOUSEINPUT { dwFlags = 0x0002 } } },
        new INPUT { type = 0, u = new EINGABE_UNION { mi = new MOUSEINPUT { dwFlags = 0x0004 } } },
    ]);

    public static void MausNull() => Senden([new INPUT { type = 0, u = new EINGABE_UNION { mi = new MOUSEINPUT { dwFlags = 0x0001 } } }]);

    public static void Rad(int wert) => Senden([new INPUT { type = 0, u = new EINGABE_UNION { mi = new MOUSEINPUT { dwFlags = 0x0800, mouseData = unchecked((uint)wert) } } }]);
}
