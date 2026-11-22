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
$exe = Join-Path $app 'ERechnung.exe'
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
function Tab($parent, $name) { (Find $parent $name $CT::TabItem).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Milliseconds 700 }
function Shot($el, $file) {
    Start-Sleep -Milliseconds 400
    $rc = New-Object Native+RECT
    [Native]::DwmGetWindowAttribute([IntPtr]$el.Current.NativeWindowHandle, 9, [ref]$rc, 16) | Out-Null
    $w = $rc.Right - $rc.Left; $h = $rc.Bottom - $rc.Top
    $bmp = New-Object System.Drawing.Bitmap($w, $h)
    [System.Drawing.Graphics]::FromImage($bmp).CopyFromScreen($rc.Left, $rc.Top, 0, 0, $bmp.Size)
    $bmp.Save((Join-Path $out $file), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-Host "  $file"
}
function Resize($el, $w, $h) {
    $tp = $el.GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern)
    $tp.Resize($w, $h); $tp.Move(40, 40); Start-Sleep -Milliseconds 500
}
function CloseWin($el) { $el.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); Start-Sleep -Milliseconds 800 }
function SelectRow($main, $cellText) {
    $cell = Find $main $cellText
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    $row = $cell
    while ($row -and $row.Current.ControlType -ne $CT::DataItem) { $row = $walker.GetParent($row) }
    $row.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 400
}
# Rückfrage (MessageBox) mit der Vorgabe „Ja“ bestätigen – die Schaltflächen sind per UIA nicht erreichbar
function ConfirmYes($main) {
    $box = Find $main 'E-Rechnung' $CT::Window
    [Native]::SetForegroundWindow([IntPtr]$box.Current.NativeWindowHandle) | Out-Null
    Start-Sleep -Milliseconds 400
    [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')
}
function MainWindow() {
    $p = Get-Process ERechnung
    $A::RootElement.FindFirst($T::Children, (Cond $A::ProcessIdProperty $p.Id))
}
function StopApp() { Get-Process ERechnung -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep -Seconds 1 }

# ---------------------------------------------------------------- Vorbereitung
StopApp
if ($Publish) {
    Write-Host "Veröffentlichen …"
    & dotnet publish (Join-Path $Repo 'src\ERechnung.App') -c Release -r win-x64 --self-contained -o $app | Out-Null
}
if (Test-Path $data) { Remove-Item -Recurse -Force $data }
Write-Host "Demodaten …"
& dotnet run --project (Join-Path $Repo 'tools\DemoData') -- $data | Out-Null
$settingsFile = Join-Path $app 'erechnung.settings.json'
if (Test-Path $settingsFile) { Remove-Item $settingsFile }
$userSettings = Join-Path $env:APPDATA 'ERechnung\settings.json'
if (Test-Path $userSettings) { throw "Benutzereinstellungen vorhanden ($userSettings) – der Startdialog würde nicht erscheinen." }

# ---------------------------------------------------------------- Einrichtung: Startdialog
Write-Host "Bildschirmfotos:"
Start-Process $exe
$dlg = Find $A::RootElement 'E-Rechnung – Speicherorte' $CT::Window 30
Shot $dlg 'e01-speicherorte.png'
StopApp
Set-Content $settingsFile (@{ DataDirectory = $data } | ConvertTo-Json) -Encoding UTF8

Start-Process $exe
Start-Sleep -Seconds 4
$main = MainWindow
Resize $main 1800 1100

# ---------------------------------------------------------------- Bedienung: Liste, Empfänger
Shot $main 'b01-rechnungsliste.png'
Tab $main 'Empfänger'
$list = $main.FindFirst($T::Descendants, (Cond $A::ControlTypeProperty $CT::List))
if ($list) { $first = $list.FindFirst($T::Children, (Cond $A::ControlTypeProperty $CT::ListItem)); if ($first) { $first.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select() } }
Shot $main 'b02-empfaenger.png'

# ---------------------------------------------------------------- Einrichtung: Absendefirmen, Layout-Editor
Tab $main 'Absendefirmen'
Shot $main 'e02-absendefirmen.png'
Click $main 'Layout bearbeiten…'
$layout = Find $A::RootElement 'Layout – Etiketten' $CT::Window
Resize $layout 1900 1300
Start-Sleep -Seconds 5
Shot $layout 'e03-layout-editor.png'
CloseWin $layout

# ---------------------------------------------------------------- Bedienung: Rechnungsmaske
Tab $main 'Rechnungen'
SelectRow $main 'RE-2026-0105'
Click $main 'Öffnen'
$editor = Find $A::RootElement 'Rechnung RE-2026-0105 (Entwurf)' $CT::Window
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

# ---------------------------------------------------------------- Bedienung: Storno, Korrektur, Altrechnung
SelectRow $main 'RE-2026-0102'
Click $main 'Stornieren'
ConfirmYes $main
$editor = Find $A::RootElement 'Stornorechnung (Entwurf)' $CT::Window
Resize $editor 1900 1250
Start-Sleep -Seconds 6
Shot $editor 'b06-storno.png'
CloseWin $editor

SelectRow $main 'SV-2026-0040'
Click $main 'Rechnungskorrektur'
ConfirmYes $main
$editor = Find $A::RootElement 'Rechnungskorrektur (Entwurf)' $CT::Window
Resize $editor 1900 1250
Start-Sleep -Seconds 6
Shot $editor 'b07-teilkorrektur.png'
CloseWin $editor

Click $main 'Korrektur Altrechnung…'
ConfirmYes $main
$editor = Find $A::RootElement 'Rechnungskorrektur (Entwurf)' $CT::Window
Resize $editor 1900 1250
Start-Sleep -Seconds 5
Shot $editor 'b08-altrechnung.png'
CloseWin $editor
StopApp

# ---------------------------------------------------------------- Beispiel-PDFs als Bild
$ablage = Join-Path $data 'Ablage'
foreach ($pair in @(@('RE-2026-0101.pdf', 'b05-rechnung-pdf.png'), @('ST-2026-0001.pdf', 'b09-storno-pdf.png'), @('KO-2026-0001.pdf', 'b10-korrektur-pdf.png'))) {
    $pdf = Get-ChildItem -Recurse $ablage -Filter $pair[0] | Select-Object -First 1
    & dotnet run --project (Join-Path $Repo 'tools\DocBuild') -- render $pdf.FullName (Join-Path $out $pair[1]) 1100 | Out-Null
    Write-Host "  $($pair[1])"
}
Write-Host "Fertig: $out"
