<#
  Erzeugt die Bildschirmfotos der Anleitungen (docs/anleitung/bilder) mit fiktiven Demodaten.
  Voraussetzungen: veröffentlichte App unter artifacts/app (siehe docs/anleitung/README.md),
  Windows PowerShell 5.1, Bildschirm nicht gesperrt. Das Skript startet und beendet die App selbst.
  Aufruf:  powershell -NoProfile -ExecutionPolicy Bypass -File tools/DocBuild/screenshots.ps1
#>
param([string]$Repo = (Resolve-Path "$PSScriptRoot\..\.."), [switch]$Publish)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class Native {
  [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
  // Sichtbare Fenstergrenzen ohne die unsichtbaren Ränder von Windows 10/11 (DWMWA_EXTENDED_FRAME_BOUNDS)
  [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);
}
"@
[Native]::SetProcessDpiAwarenessContext([IntPtr]::new(-4)) | Out-Null   # Per-Monitor-V2: Koordinaten = Pixel

$A = [System.Windows.Automation.AutomationElement]
$T = [System.Windows.Automation.TreeScope]
$CT = [System.Windows.Automation.ControlType]
$app = Join-Path $Repo 'artifacts\app'
$exe = Join-Path $app 'Ferdinand.exe'
$data = Join-Path $Repo 'artifacts\demo-anleitung'
$out = Join-Path $Repo 'docs\anleitung\bilder'
New-Item -ItemType Directory -Force $out | Out-Null

function Cond($prop, $value) { New-Object System.Windows.Automation.PropertyCondition($prop, $value) }
function Find($parent, $name, $type = $null, [int]$timeout = 15) {
    $c = Cond $A::NameProperty $name
    if ($type) { $c = New-Object System.Windows.Automation.AndCondition($c, (Cond $A::ControlTypeProperty $type)) }
    $until = (Get-Date).AddSeconds($timeout)
    do {
        $el = $parent.FindFirst($T::Descendants, $c)
        if ($el) { return $el }
        Start-Sleep -Milliseconds 300
    } while ((Get-Date) -lt $until)
    throw "Element nicht gefunden: $name"
}
function Invoke($el) { $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
function Click($parent, $name) { Invoke (Find $parent $name $CT::Button) }
# Menüpunkt aufrufen, z. B. Menu $main 'Stammdaten' 'Absendefirmen…' (Invoke kehrt auch bei modalen Fenstern zurück)
function Menu($main, $top, $item) {
    (Find $main $top $CT::MenuItem).GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    Start-Sleep -Milliseconds 500
    Invoke (Find $A::RootElement $item $CT::MenuItem)
    Start-Sleep -Milliseconds 700
}
# Arbeitsbereich des Bildschirms mit dem Fenster (ohne Taskleiste)
function WorkArea($el) { [System.Windows.Forms.Screen]::FromHandle([IntPtr]$el.Current.NativeWindowHandle).WorkingArea }
function Shot($el, $file) {
    Start-Sleep -Milliseconds 400
    $rc = New-Object Native+RECT
    [Native]::DwmGetWindowAttribute([IntPtr]$el.Current.NativeWindowHandle, 9, [ref]$rc, 16) | Out-Null
    # Nie über den Arbeitsbereich hinaus aufnehmen – die Taskleiste (und alles darunter) darf nie ins Bild
    $wa = WorkArea $el
    $left = [Math]::Max($rc.Left, $wa.Left); $top = [Math]::Max($rc.Top, $wa.Top)
    $w = [Math]::Min($rc.Right, $wa.Right) - $left; $h = [Math]::Min($rc.Bottom, $wa.Bottom) - $top
    if ($w -le 0 -or $h -le 0) { throw "Fenster für $file liegt außerhalb des Arbeitsbereichs." }
    $bmp = New-Object System.Drawing.Bitmap($w, $h)
    [System.Drawing.Graphics]::FromImage($bmp).CopyFromScreen($left, $top, 0, 0, $bmp.Size)
    $bmp.Save((Join-Path $out $file), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-Host "  $file"
}
# Größe setzen, aber höchstens so groß, dass das Fenster in den Arbeitsbereich passt (nicht hinter die Taskleiste)
function Resize($el, $w, $h) {
    $wa = WorkArea $el
    $tp = $el.GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern)
    $tp.Move($wa.Left + 20, $wa.Top + 20)
    $tp.Resize([Math]::Min($w, $wa.Width - 40), [Math]::Min($h, $wa.Height - 40)); Start-Sleep -Milliseconds 500
}
function CloseWin($el) { $el.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); Start-Sleep -Milliseconds 800 }
function SelectRow($main, $cellText) {
    # Nach modalen Fenstern liefert die UI-Automation der WPF-DataGrid die Zellen manchmal nicht mehr – dann die
    # Zeile über den Namen des DataItems suchen (Text der Zeile, enthält „Number = …“ und „Amount = …“).
    $row = $null
    $c = Cond $A::NameProperty $cellText
    $cell = $main.FindFirst($T::Descendants, $c)
    if ($cell) {
        $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
        $row = $cell
        while ($row -and $row.Current.ControlType -ne $CT::DataItem) { $row = $walker.GetParent($row) }
    }
    if (-not $row) {
        $pattern = '[ ,{](Number|Amount) = ' + [regex]::Escape($cellText) + '[,}]'
        $until = (Get-Date).AddSeconds(15)
        do {
            $row = $main.FindAll($T::Descendants, (Cond $A::ControlTypeProperty $CT::DataItem)) |
                Where-Object { $_.Current.Name -match $pattern } | Select-Object -First 1
            if (-not $row) { Start-Sleep -Milliseconds 300 }
        } while (-not $row -and (Get-Date) -lt $until)
        if (-not $row) { throw "Zeile nicht gefunden: $cellText" }
    }
    $row.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 400
}
# Rückfrage (MessageBox) mit der Vorgabe „Ja“ bestätigen – die Schaltflächen sind per UIA nicht erreichbar
function ConfirmYes($main) {
    $box = Find $main 'Ferdinand' $CT::Window
    [Native]::SetForegroundWindow([IntPtr]$box.Current.NativeWindowHandle) | Out-Null
    Start-Sleep -Milliseconds 400
    [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
}
# Hauptfenster am Titel „Ferdinand <Version>“ erkennen (Stammdaten-Fenster gehören zum selben Prozess)
function MainWindow() {
    $p = Get-Process Ferdinand
    $c = New-Object System.Windows.Automation.AndCondition((Cond $A::ProcessIdProperty $p.Id), (Cond $A::ControlTypeProperty $CT::Window))
    $A::RootElement.FindAll($T::Children, $c) | Where-Object { $_.Current.Name -match '^Ferdinand \d' } | Select-Object -First 1
}
function StopApp() { Get-Process Ferdinand -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep -Seconds 1 }

# Rechnungsnummern der Demodaten enthalten das aktuelle Jahr (DemoSeeder)
$y = (Get-Date).Year

# ---------------------------------------------------------------- Vorbereitung
StopApp
if ($Publish) {
    Write-Host "Veröffentlichen …"
    & dotnet publish (Join-Path $Repo 'src\Ferdinand.App') -c Release -r win-x64 --self-contained -o $app | Out-Null
}
if (Test-Path $data) { Remove-Item -Recurse -Force $data }
Write-Host "Demodaten …"
& dotnet run --project (Join-Path $Repo 'tools\DemoData') -- $data | Out-Null
$settingsFile = Join-Path $app 'ferdinand.settings.json'
if (Test-Path $settingsFile) { Remove-Item $settingsFile }
$userSettings = Join-Path $env:APPDATA 'Ferdinand\settings.json'
# Vorhandene Benutzereinstellungen (echte Speicherorte!) beiseitelegen, damit der Startdialog erscheint;
# sie werden am Ende – auch bei einem Fehler – wiederhergestellt.
$parked = @()
foreach ($file in @($userSettings)) {
    $backup = "$file.screenshots-backup"
    if (Test-Path $backup) { throw "Sicherung $backup existiert schon – bitte zuerst prüfen und ggf. als settings.json zurückbenennen." }
    if (Test-Path $file) { Move-Item $file $backup; $parked += $file; Write-Host "Benutzereinstellungen vorübergehend verschoben: $backup" }
}
try {

# ---------------------------------------------------------------- Einrichtung: Startdialog
Write-Host "Bildschirmfotos:"
Start-Process $exe
$dlg = Find $A::RootElement 'Ferdinand – Speicherorte' $CT::Window 30
Shot $dlg 'e01-speicherorte.png'
StopApp
Set-Content $settingsFile (@{ DataDirectory = $data } | ConvertTo-Json) -Encoding UTF8

Start-Process $exe
Start-Sleep -Seconds 4
$main = MainWindow
Resize $main 1800 1100

# ---------------------------------------------------------------- Bedienung: Liste, Empfänger
Shot $main 'b01-rechnungsliste.png'
Menu $main 'Stammdaten' 'Empfänger…'
$recipients = Find $A::RootElement 'Empfänger' $CT::Window
$list = $recipients.FindFirst($T::Descendants, (Cond $A::ControlTypeProperty $CT::List))
if ($list) { $first = $list.FindFirst($T::Children, (Cond $A::ControlTypeProperty $CT::ListItem)); if ($first) { $first.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() } }
Shot $recipients 'b02-empfaenger.png'
CloseWin $recipients

# ---------------------------------------------------------------- Einrichtung: Absendefirmen, Layout-Editor, Über
Menu $main 'Stammdaten' 'Absendefirmen…'
$senders = Find $A::RootElement 'Absendefirmen' $CT::Window
Resize $senders 1600 1250
Shot $senders 'e02-absendefirmen.png'
Click $senders 'Layout bearbeiten…'
$layout = Find $A::RootElement 'Layout – Etiketten' $CT::Window
Resize $layout 1900 1300
Start-Sleep -Seconds 5
Shot $layout 'e03-layout-editor.png'
CloseWin $layout
CloseWin $senders

Menu $main 'Hilfe' 'Über Ferdinand…'
$about = Find $A::RootElement 'Über Ferdinand' $CT::Window
Shot $about 'e04-ueber.png'
CloseWin $about

# ---------------------------------------------------------------- Bedienung: Rechnungsmaske
SelectRow $main "RE-$y-0105"
Click $main 'Öffnen'
$editor = Find $A::RootElement "Rechnung RE-$y-0105 (Entwurf)" $CT::Window
Resize $editor 1900 1250
Start-Sleep -Seconds 6
Shot $editor 'b03-rechnungsmaske.png'
CloseWin $editor

SelectRow $main '1.500,00 €'          # Entwurf ohne Rechnungsnummer (Reverse Charge)
Click $main 'Öffnen'
$editor = Find $A::RootElement 'Rechnung (Entwurf)' $CT::Window
Resize $editor 1900 1250
Start-Sleep -Seconds 6
Shot $editor 'b04-hinweise.png'
CloseWin $editor

SelectRow $main "SV-$y-0041"         # Entwurf der Service GmbH mit Nettopreisen
Click $main 'Öffnen'
$editor = Find $A::RootElement "Rechnung SV-$y-0041 (Entwurf)" $CT::Window
Resize $editor 1900 1250
Start-Sleep -Seconds 6
Shot $editor 'b11-nettopreise.png'
CloseWin $editor

# ---------------------------------------------------------------- Bedienung: Storno, Korrektur, Altrechnung
SelectRow $main "RE-$y-0102"
Click $main 'Stornieren'
ConfirmYes $main
$editor = Find $A::RootElement 'Stornorechnung (Entwurf)' $CT::Window
Resize $editor 1900 1250
Start-Sleep -Seconds 6
Shot $editor 'b06-storno.png'
CloseWin $editor

SelectRow $main "SV-$y-0040"
Click $main 'Rechnungskorrektur'
ConfirmYes $main
$editor = Find $A::RootElement 'Rechnungskorrektur (Entwurf)' $CT::Window
Resize $editor 1900 1250
Start-Sleep -Seconds 6
Shot $editor 'b07-teilkorrektur.png'
CloseWin $editor

Menu $main 'Rechnung' 'Korrektur Altrechnung…'
ConfirmYes $main
$editor = Find $A::RootElement 'Rechnungskorrektur (Entwurf)' $CT::Window
Resize $editor 1900 1250
Start-Sleep -Seconds 5
Shot $editor 'b08-altrechnung.png'
CloseWin $editor

# ---------------------------------------------------------------- Einrichtung: Admin-PIN, gesperrte Absendefirmen
Menu $main 'Stammdaten' 'Admin-PIN…'
$pin = Find $A::RootElement 'Admin-PIN festlegen' $CT::Window
foreach ($field in @('PIN', 'PIN wiederholen')) {
    $box = Find $pin $field $CT::Edit
    $box.SetFocus()
    [System.Windows.Forms.SendKeys]::SendWait('4711')
}
Shot $pin 'e05-admin-pin.png'
Click $pin 'OK'
Start-Sleep -Milliseconds 800
ConfirmYes $main                       # Hinweis „Admin-PIN ist festgelegt“ bestätigen
StopApp

Start-Process $exe                     # neue Sitzung: jetzt gesperrt
Start-Sleep -Seconds 4
$main = MainWindow
Menu $main 'Stammdaten' 'Absendefirmen…'
$senders = Find $A::RootElement 'Absendefirmen' $CT::Window
Resize $senders 1600 1250
Shot $senders 'e06-absendefirmen-gesperrt.png'
CloseWin $senders
StopApp

# ---------------------------------------------------------------- Bedienung: Demo-Modus (eigener, temporärer Datenbestand)
Start-Process $exe -ArgumentList '--demo'
Start-Sleep -Seconds 6
$main = MainWindow
$box = Find $main 'Ferdinand (Demo)' $CT::Window
[Native]::SetForegroundWindow([IntPtr]$box.Current.NativeWindowHandle) | Out-Null
Start-Sleep -Milliseconds 400
[System.Windows.Forms.SendKeys]::SendWait('{ENTER}')     # Starthinweis bestätigen
Resize $main 1800 1100
Shot $main 'b13-demo-modus.png'
CloseWin $main                         # regulär beenden: der Demo-Ordner wird gelöscht
Start-Sleep -Seconds 2
}
finally {
    StopApp
    # Vorgabe der Speicherorte für diesen Lauf wieder entfernen – sie darf nie in einen Installer gelangen
    if (Test-Path $settingsFile) { Remove-Item $settingsFile }
    if (Test-Path $userSettings) { Remove-Item $userSettings }   # vom Startdialog-Lauf angelegt
    foreach ($file in $parked) {
        if (Test-Path $file) { Remove-Item $file }
        Move-Item "$file.screenshots-backup" $file; Write-Host "Benutzereinstellungen wiederhergestellt: $file"
    }
}

# ---------------------------------------------------------------- Beispiel-PDFs als Bild
$ablage = Join-Path $data 'Ablage'
foreach ($pair in @(@("RE-$y-0101.pdf", 'b05-rechnung-pdf.png'), @("ST-$y-0001.pdf", 'b09-storno-pdf.png'), @("KO-$y-0001.pdf", 'b10-korrektur-pdf.png'), @("SV-$y-0040.pdf", 'b12-netto-pdf.png'))) {
    $pdf = Get-ChildItem -Recurse $ablage -Filter $pair[0] | Select-Object -First 1
    & dotnet run --project (Join-Path $Repo 'tools\DocBuild') -- render $pdf.FullName (Join-Path $out $pair[1]) 1100 | Out-Null
    Write-Host "  $($pair[1])"
}
Write-Host "Fertig: $out"
