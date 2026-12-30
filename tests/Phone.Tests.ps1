# Testet den Gerätezugriff gegen ein simuliertes Android-Handy und iPhone (SimulatedPhone.cs).
$ErrorActionPreference = 'Stop'
# Aus den Quellen übersetzt, weil das simulierte Handy an die Stelle der Windows-Schnittstelle tritt.
$references = if ($PSVersionTable.PSVersion.Major -lt 6) { @{ ReferencedAssemblies = 'System.Core', 'System.Xml', 'System.Runtime.Serialization' } } else { @{} }
Add-Type -Path (Join-Path $PSScriptRoot '..\PhotoImport.Core.cs'), (Join-Path $PSScriptRoot '..\PhotoImport.Native.cs'), (Join-Path $PSScriptRoot 'SimulatedPhone.cs') @references
. (Join-Path $PSScriptRoot 'Programm.ps1')
$sim = [PhotoImport.SimulatedPhone]
$sim::Use()
$script:failed = 0
$root = Join-Path ([IO.Path]::GetTempPath()) ('PhotoImportSim-' + [guid]::NewGuid().ToString('N'))
$usb = '\\?\usb#simuliert'
$target = "$root\Ziel"

function Assert-Equal($Expected, $Actual, $Name) {
    if ("$Expected" -eq "$Actual") { "OK      $Name" }
    else { $script:failed++; "FEHLER  $Name - erwartet '$Expected', erhalten '$Actual'" }
}
function New-File([string]$Path, [datetime]$Date, [int]$Size = 50000) {
    $null = New-Item -ItemType Directory -Force (Split-Path $Path)
    $bytes = New-Object byte[] $Size
    (New-Object Random $Path.GetHashCode()).NextBytes($bytes)
    [IO.File]::WriteAllBytes($Path, $bytes)
    [IO.File]::SetLastWriteTime($Path, $Date)
}
function Import([datetime]$Start = '2026-12-01') {
    $state = New-ImportState
    Invoke-PhotoImport -SourcePath $usb -TargetFolder $target -StartDate $Start -State $state
    $state
}
function Summary($s) { "$($s.Imported)/$($s.AlreadyThere)/$($s.TooOld)/$($s.Failed)" }
function Imported { (Get-ChildItem -LiteralPath $target -Recurse -File | Where-Object Extension -ne '.txt' | ForEach-Object Name | Sort-Object) -join ' ' }

try {
    # ---------- Android ----------
    $sim::Folder = "$root\Android"
    $store = "$root\Android\Interner Speicher"
    $day = [datetime]'2026-12-12 10:00'
    New-File "$store\DCIM\Camera\PXL_1.jpg" $day 300000
    New-File "$store\DCIM\Camera\VID_2.mp4" $day.AddMinutes(1) 700000
    New-File "$store\DCIM\Camera\IMG_20261213_120000_ohne-datum.jpg" $day
    New-File "$store\DCIM\Camera\leer-ohne-datum.png" ([datetime]'2026-12-14') 0
    New-File "$store\DCIM\Camera\alt.jpg" ([datetime]'2026-05-01')
    New-File "$store\DCIM\Camera\.trashed-9-weg.jpg" $day
    New-File "$store\DCIM\.thumbnails\1.jpg" $day
    New-File "$store\Pictures\Screenshots\Screen.png" $day.AddMinutes(2)
    New-File "$store\Android\data\app\cache.jpg" $day
    New-File "$store\WhatsApp\bild.jpg" $day
    New-File "$root\Android\SD-Karte\DCIM\SD.jpg" $day.AddMinutes(3)
    $before = (Get-ChildItem $root -Recurse -File | Get-FileHash).Hash -join ''

    $sim::Mode = 'gesperrt'
    Assert-Equal 'False' (Test-DeviceReady $usb) 'Android ohne Dateiübertragung ist nicht bereit'
    Assert-Equal 'True' ((Import).Error -like 'Keine Fotos gefunden*Dateiübertragung*') 'Hinweis auf Dateiübertragung'
    $sim::Mode = 'weg'
    Assert-Equal 'False' (Test-DeviceReady $usb) 'Abgezogen ist nicht bereit'
    Assert-Equal 'True' ((Import).Error -like '*nicht gefunden*') 'Abgezogenes Gerät wird gemeldet'
    $sim::Mode = 'da'
    Assert-Equal 'True' (Test-DeviceReady $usb) 'Android bereit'
    Assert-Equal 0 $sim::Open 'Verbindungen nach Prüfung und Fehlern geschlossen'

    $state = New-ImportState
    $found = @(Find-ImportEntry -SourcePath $usb -TargetFolder $target -StartDate '2026-12-01' -Exact -State $state)
    Assert-Equal 'IMG_20261213_120000_ohne-datum.jpg leer-ohne-datum.png PXL_1.jpg Screen.png SD.jpg VID_2.mp4' (($found.Name | Sort-Object) -join ' ') 'Vorschau findet nur Fotos und Videos im Zeitraum'
    Assert-Equal ([datetime]'2026-12-13 12:00') ($found | Where-Object Name -like 'IMG_*').Date 'Fehlendes Datum aus dem Namen'
    Assert-Equal 'True True' "$([bool](Get-EntryView ($found | Where-Object Name -eq 'VID_2.mp4') "$root\ansicht" (New-Object PhotoImport.CopyProgress))) $($null -eq (Get-EntryThumbnail ($found | Where-Object Name -eq 'VID_2.mp4')))" 'Große Ansicht geht, Video ohne Vorschaubild stört nicht'
    $found[0].Source.Dispose()

    # Kabel ziehen, während das Video kopiert wird
    $sim::UnplugAfter = 500000
    $s = Import
    Assert-Equal 'True 0' "$($s.Error -like 'Drei Fehler*') $(@(Get-ChildItem -LiteralPath $target -Force -Directory -Filter '.photoimport*').Count)" 'Abziehen beim Kopieren bricht sauber ab'
    $sim::UnplugAfter = -1; $sim::Mode = 'da'
    $s2 = Import
    Assert-Equal 6 ($s.Imported + $s2.Imported) 'Nach dem Anstecken geht es weiter, nichts doppelt'
    Assert-Equal '' $s2.Error 'Zweiter Anlauf ohne Fehler'
    $copies = @{}; Get-ChildItem -LiteralPath $target -Recurse -File | ForEach-Object { $copies[(Get-FileHash -LiteralPath $_.FullName).Hash] = $true }
    Assert-Equal 'True' ($copies[(Get-FileHash "$store\DCIM\Camera\VID_2.mp4").Hash] -and $copies[(Get-FileHash "$store\DCIM\Camera\PXL_1.jpg").Hash]) 'Kopien sind identisch'
    Assert-Equal '0/6/1/0' (Summary (Import)) 'Dritter Import: nichts Neues'
    $sim::BrokenFolder = 'Camera'
    Assert-Equal 'True' ((Import).Messages.ToArray() -join '' -like '*Camera*nicht vollständig*') 'Abgebrochener Ordner wird gemeldet'
    $sim::BrokenFolder = $null
    Assert-Equal $before ((Get-ChildItem "$root\Android" -Recurse -File | Get-FileHash).Hash -join '') 'Handy unverändert'
    Assert-Equal 0 $sim::Open 'Alle Verbindungen geschlossen'

    # ---------- iPhone ----------
    $sim::Folder = "$root\iPhone"
    $target = "$root\Ziel iPhone"
    New-File "$root\iPhone\Internal Storage\202611_a\IMG_0001.HEIC" ([datetime]'2026-11-10 10:00')
    New-File "$root\iPhone\Internal Storage\202612_a\IMG_0002.HEIC" $day
    New-File "$root\iPhone\Internal Storage\202612_a\IMG_0002.MOV" $day.AddSeconds(2)
    New-File "$root\iPhone\Internal Storage\202612_a\ohne-namen.mp4" $day
    New-File "$root\iPhone\Internal Storage\202612__\IMG_0003.JPG" $day.AddDays(1)
    $s = Import '2026-12-05'
    Assert-Equal '2/0/0/0 1 1 1' "$(Summary $s) $($s.SkippedFolders) $($s.Unreadable) $($s.LiveSkipped)" 'iPhone: Monatsordner, unlesbare Datei und Live-Video'
    Assert-Equal '2026-12-12_10-00-00_IMG_0002.HEIC 2026-12-13_10-00-00_IMG_0003.JPG' (Imported) 'iPhone: richtige Dateien'

    # Gerät ohne Datum, mit verbotenen Zeichen im Namen und abgebrochener Auflistung
    $state = New-ImportState
    $item = New-Object 'Collections.Generic.List[PhotoImport.MediaEntry]'
    [PhotoImport.Importer]::ListItems((New-Object PhotoImport.BrokenSource), 'DEVICE', '', [datetime]::MinValue, [datetime]::MaxValue, $state, $item, 0)
    Assert-Equal "a_b__20261205_183010.jpg $([datetime]'2026-12-05 18:30:10')" "$($item[0].Name) $($item[0].Date)" 'Name für Windows bereinigt, Datum aus dem Namen'
    Assert-Equal 'True' ($state.Messages.ToArray()[0] -like 'ACHTUNG*nicht vollständig*') 'Unvollständige Auflistung wird gemeldet'
}
finally { Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue }

if ($script:failed) { "`n$($script:failed) Test(s) fehlgeschlagen"; exit 1 } else { "`nAlle Tests bestanden" }