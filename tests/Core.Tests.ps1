# Einfache Tests ohne Zusatzmodule. Geprüft wird PhotoImport.exe selbst, ein lokaler Ordner spielt das Handy.
$ErrorActionPreference = 'Stop'
$app = Split-Path $PSScriptRoot
$program = [Reflection.Assembly]::LoadFrom("$app\PhotoImport.exe")
. (Join-Path $PSScriptRoot 'Programm.ps1')
[PhotoImport.Texts]::Use('de')      # die Tests vergleichen deutsche Meldungen, auch auf einem englischen Windows
$script:failed = 0
$latin1 = [Text.Encoding]::GetEncoding(28591)
$root = Join-Path ([IO.Path]::GetTempPath()) ('PhotoImportTest-' + [guid]::NewGuid().ToString('N'))
$phone = Join-Path $root 'phone'
$target = Join-Path $root 'Ziel [Fotos] ä'
$null = New-Item -ItemType Directory -Force "$phone\DCIM\100APPLE", "$phone\DCIM\101APPLE"

function Assert-Equal($Expected, $Actual, $Name) {
    if ("$Expected" -eq "$Actual") { "OK      $Name" }
    else { $script:failed++; "FEHLER  $Name - erwartet '$Expected', erhalten '$Actual'" }
}
function BE32([long]$n) { [byte[]]@((($n -shr 24) -band 255), (($n -shr 16) -band 255), (($n -shr 8) -band 255), ($n -band 255)) }
function LE([long]$n, [int]$count) { [byte[]](0..($count - 1) | ForEach-Object { ($n -shr (8 * $_)) -band 255 }) }

function New-Tiff([string]$Date, [bool]$Big) {
    # IFD0 mit Zeiger auf Exif-IFD, darin DateTimeOriginal (0x9003)
    $n = { param($v, $c) $b = LE $v $c; if ($Big) { [array]::Reverse($b) }; $b }
    $bytes = if ($Big) { $latin1.GetBytes("MM`0*") } else { $latin1.GetBytes("II*`0") }
    $bytes += & $n 8 4
    $bytes += (& $n 1 2) + (& $n 0x8769 2) + (& $n 4 2) + (& $n 1 4) + (& $n 26 4) + (& $n 0 4)
    $bytes += (& $n 1 2) + (& $n 0x9003 2) + (& $n 2 2) + (& $n 20 4) + (& $n 44 4) + (& $n 0 4)
    [byte[]]($bytes + $latin1.GetBytes("$Date`0"))
}
function Write-Photo([string]$Path, [string]$Date, [datetime]$FileDate, [bool]$Big = $true, [string]$Prefix = "xxxxExif`0`0`0`0xxExif`0`0") {
    [IO.File]::WriteAllBytes($Path, [byte[]]($latin1.GetBytes($Prefix) + (New-Tiff $Date $Big) + $latin1.GetBytes("Bilddaten $Path")))
    Set-FileDate $Path $FileDate
}
function Set-FileDate($Path, $Date) { [IO.File]::SetCreationTime($Path, $Date); [IO.File]::SetLastWriteTime($Path, $Date) }
function New-Atom([string]$Type, [byte[]]$Body) { [byte[]]((BE32 ($Body.Length + 8)) + $latin1.GetBytes($Type) + $Body) }
function Import([datetime]$Start, [bool]$Videos = $true, [bool]$Live = $false, [string]$Edits = 'Both', [bool]$Months = $false) {
    $state = New-ImportState
    Invoke-PhotoImport -SourcePath $phone -TargetFolder $target -StartDate $Start -IncludeVideos $Videos -IncludeLiveVideos $Live -Edits $Edits -MonthFolders $Months -State $state
    $state.Messages.ToArray() | Write-Host
    $state
}
function Summary($s) { "$($s.Imported)/$($s.AlreadyThere)/$($s.TooOld)/$($s.Failed)" }

try {
    $new = [datetime]'2026-12-20'
    $a = "$phone\DCIM\100APPLE"; $b = "$phone\DCIM\101APPLE"
    Write-Photo "$a\IMG_0002.HEIC" '2026:12:05 09:00:00' $new
    Write-Photo "$a\IMG_0001.JPG" '2026:12:05 18:30:10' $new $false
    Write-Photo "$b\IMG_0001.JPG" '2026:12:05 18:30:10' $new $false          # gleicher Name und Zeit, anderer Inhalt
    Write-Photo "$a\IMG_0003.PNG" '2026:12:06 10:00:00' $new $true 'xxeXIf'
    Write-Photo "$a\IMG_0004.HEIC" '2026:11:01 10:00:00' $new                 # Datei neu, Aufnahme alt
    Write-Photo "$a\IMG_0005.HEIC" '2026:01:01 10:00:00' ([datetime]'2026-01-01')  # beides alt
    [IO.File]::WriteAllText("$a\IMG_0006.PNG", 'Bild ohne Metadaten'); Set-FileDate "$a\IMG_0006.PNG" ([datetime]'2026-12-07 12:00')
    [IO.File]::WriteAllText("$a\IMG_0002.AAE", 'Bearbeitungsdaten')

    $utc = ([datetime]'2026-12-08 15:00').ToUniversalTime()
    $seconds = [long]($utc - [datetime]::SpecifyKind([datetime]'1904-01-01', 'Utc')).TotalSeconds
    $mvhd = New-Atom 'mvhd' ([byte[]]((0, 0, 0, 0) + (BE32 $seconds) + (0, 0, 0, 0)))
    [IO.File]::WriteAllBytes("$a\IMG_0007.MOV", [byte[]]((New-Atom 'mdat' (New-Object byte[] 500)) + (New-Atom 'moov' $mvhd)))
    $meta = New-Atom 'meta' $latin1.GetBytes('com.apple.quicktime.creationdate....2026-12-09T08:15:30+0900')
    [IO.File]::WriteAllBytes("$a\IMG_0008.MOV", (New-Atom 'moov' ([byte[]]($mvhd + $meta))))

    Assert-Equal ([datetime]'2026-12-05 09:00:00') (Get-CaptureDate "$a\IMG_0002.HEIC") 'HEIC-Datum'
    Assert-Equal ([datetime]'2026-12-05 18:30:10') (Get-CaptureDate "$a\IMG_0001.JPG") 'JPG-Datum (Little Endian)'
    Assert-Equal ([datetime]'2026-12-06 10:00:00') (Get-CaptureDate "$a\IMG_0003.PNG") 'PNG-Datum'
    Assert-Equal ([datetime]'2026-12-08 15:00') (Get-CaptureDate "$a\IMG_0007.MOV") 'Video-Datum aus mvhd'
    Assert-Equal ([datetime]'2026-12-09 08:15:30') (Get-CaptureDate "$a\IMG_0008.MOV") 'Video-Ortszeit von Apple'
    Assert-Equal '' (Get-CaptureDate "$a\IMG_0006.PNG") 'Ohne Metadaten kein Datum'

    $s = Import '2026-12-01' $false
    Assert-Equal '' $s.Error 'Import ohne Fehler'
    Assert-Equal '5/0/2/0' (Summary $s) 'Erster Import nur Fotos'
    $s = Import '2026-12-01'
    Assert-Equal '2/5/2/0' (Summary $s) 'Zweiter Import: nur Videos kommen dazu'

    [string[]]$names = (Get-ChildItem -LiteralPath $target | Where-Object Extension -ne '.txt').Name
    [Array]::Sort($names, [StringComparer]::Ordinal)
    $names = $names -join ' '
    Assert-Equal ('2026-12-05_09-00-00_IMG_0002.HEIC 2026-12-05_18-30-10_IMG_0001.JPG 2026-12-05_18-30-10_IMG_0001_2.JPG ' +
        '2026-12-06_10-00-00_IMG_0003.PNG 2026-12-07_12-00-00_IMG_0006.PNG 2026-12-08_15-00-00_IMG_0007.MOV 2026-12-09_08-15-30_IMG_0008.MOV') $names 'Namen chronologisch'
    $copy = Get-Item -LiteralPath "$target\2026-12-05_09-00-00_IMG_0002.HEIC"
    Assert-Equal ([datetime]'2026-12-05 09:00:00') $copy.LastWriteTime 'Änderungsdatum = Aufnahmedatum'
    Assert-Equal (Get-FileHash "$a\IMG_0002.HEIC").Hash (Get-FileHash -LiteralPath $copy.FullName).Hash 'Inhalt identisch'

    $s = Import '2025-12-01'
    Assert-Equal '2/7/0/0' (Summary $s) 'Früheres Startdatum holt ältere nach'
    $null = New-Item -ItemType Directory "$phone\DCIM\202611_a", "$phone\DCIM\202612_a"
    Write-Photo "$phone\DCIM\202611_a\IMG_0010.HEIC" '2026:11:30 10:00:00' ([datetime]'2026-11-30 10:00')
    Write-Photo "$phone\DCIM\202612_a\IMG_0011.HEIC" '2026:12:10 10:00:00' ([datetime]'2026-12-10 10:00')
    $s = Import '2026-12-02'
    Assert-Equal '1 1' "$($s.Imported) $($s.SkippedFolders)" 'Älterer Monatsordner wird übersprungen'
    $s = Import '2026-12-01'
    Assert-Equal 0 $s.SkippedFolders 'Am Monatsersten wird der Vormonat mitgeprüft'
    Remove-Item -LiteralPath "$phone\DCIM\202611_a", "$phone\DCIM\202612_a" -Recurse
    Remove-Item -LiteralPath "$target\PhotoImport-Protokoll.txt"
    $s = Import '2025-12-01'
    Assert-Equal '0/9/0/0' (Summary $s) 'Ohne Protokoll keine Duplikate'
    Assert-Equal 9 @(Get-ChildItem $phone -Recurse -File | Where-Object Extension -ne '.AAE').Count 'Quelle unverändert'
    Assert-Equal 0 @(Get-ChildItem -LiteralPath $target -Directory -Force).Count 'Zwischenordner aufgeräumt'

    # Live Photos, Bearbeitungen, Monatsordner, Einzelauswahl
    Get-ChildItem "$phone\DCIM" -Recurse -File | Remove-Item
    Get-ChildItem -LiteralPath $target | Remove-Item -Recurse
    $live = [datetime]'2026-12-10 10:00'; $other = [datetime]'2026-11-20 08:00'
    Write-Photo "$a\IMG_0100.HEIC" '2026:12:10 10:00:00' $live
    Write-Photo "$a\IMG_E0100.JPG" '2026:12:10 10:00:00' $live
    foreach ($name in 'IMG_0100.MOV', 'IMG_E0100.MOV') { [IO.File]::WriteAllText("$a\$name", "Live $name"); Set-FileDate "$a\$name" $live.AddSeconds(2) }
    Write-Photo "$a\IMG_0101.HEIC" '2026:11:20 08:00:00' $other
    [IO.File]::WriteAllText("$a\IMG_0101.MOV", 'echtes Video, zufällig gleiche Nummer'); Set-FileDate "$a\IMG_0101.MOV" $other.AddHours(3)
    Write-Photo "$b\IMG_0100.HEIC" '2026:12:11 10:00:00' ([datetime]'2026-12-11 10:00')   # anderer Ordner, keine Bearbeitung
    function Files { (Get-ChildItem -LiteralPath $target -Recurse -File | Where-Object Extension -ne '.txt' | ForEach-Object { $_.FullName.Substring($target.Length + 1) } | Sort-Object) -join ' ' }

    $s = Import '2026-11-01' $true $false 'EditedOnly' $true
    Assert-Equal '2 1' "$($s.LiveSkipped) $($s.OriginalsSkipped)" 'Live-Videos und Originale ausgelassen'
    Assert-Equal ('2026-11\2026-11-20_08-00-00_IMG_0101.HEIC 2026-11\2026-11-20_11-00-00_IMG_0101.MOV ' +
        '2026-12\2026-12-10_10-00-00_IMG_E0100.JPG 2026-12\2026-12-11_10-00-00_IMG_0100.HEIC') (Files) 'Monatsordner, nur bearbeitete Fassung'
    $s = Import '2026-11-01' $false $true 'Both' $true
    Assert-Equal '3/3/0/0' (Summary $s) 'Häkchen später gesetzt: Live-Videos und Original kommen nach'

    # Liegt die andere Fassung schon im Zielordner, wird sie gemeldet: auch ohne Protokoll, aber nicht mehr, wenn sie gelöscht ist.
    function Others([string]$Edits) {
        $state = New-ImportState
        $found = @(Find-ImportEntry -SourcePath $phone -TargetFolder $target -StartDate '2026-12-01' -Exact -State $state -Edits $Edits)
        "$(@($found | Where-Object OtherThere | ForEach-Object { $_.Group.Substring(6) + $(if ($_.Edited) { ' E' }) }) -join ',') $($state.EditThere) $($state.OriginalThere)"
    }
    Get-ChildItem -LiteralPath $target | Remove-Item -Recurse
    $null = Import '2026-12-01' $true $false 'EditedOnly' $true
    Assert-Equal '100APPLE/IMG_0100 1 0' (Others 'OriginalOnly') 'Bearbeitete Fassung im Monatsordner erkannt, gleiche Nummer vom nächsten Tag nicht'
    Assert-Equal ' 0 0' (Others 'Both') 'Kein Hinweis, wenn beide Fassungen gewünscht sind'
    Remove-Item -LiteralPath "$target\PhotoImport-Protokoll.txt"
    Assert-Equal '100APPLE/IMG_0100 1 0' (Others 'OriginalOnly') 'Bearbeitete Fassung ohne Protokoll erkannt'
    Get-ChildItem -LiteralPath $target | Remove-Item -Recurse
    $null = Import '2026-12-01' $true $false 'OriginalOnly'
    Assert-Equal '100APPLE/IMG_0100 E 0 1' (Others 'EditedOnly') 'Original im Zielordner erkannt'
    Get-ChildItem -LiteralPath $target -Filter *.HEIC | Remove-Item
    Assert-Equal ' 0 0' (Others 'EditedOnly') 'Gelöschtes Original wird nicht gemeldet'
    Copy-Item "$a\IMG_0100.HEIC" $target
    Assert-Equal '100APPLE/IMG_0100 E 0 1' (Others 'EditedOnly') 'Von Hand kopiertes Original erkannt'

    # Nur Originale. Eine Bearbeitung ohne Original auf dem Gerät bleibt, sonst fehlte das Bild ganz.
    Get-ChildItem -LiteralPath $target | Remove-Item -Recurse
    Write-Photo "$a\IMG_E0150.JPG" '2026:12:10 11:00:00' $live                                      # Original fehlt
    Write-Photo "$a\IMG_0160.HEIC" '2026:05:01 10:00:00' ([datetime]'2026-05-01 10:00')             # Original vor dem Zeitraum
    Write-Photo "$a\IMG_E0160.JPG" '2026:12:10 12:00:00' $live
    $s = Import '2026-12-01' $true $true 'OriginalOnly'
    Assert-Equal '2026-12-10_10-00-00_IMG_0100.HEIC 2026-12-10_10-00-02_IMG_0100.MOV 2026-12-10_11-00-00_IMG_E0150.JPG 2026-12-11_10-00-00_IMG_0100.HEIC' (Files) 'Nur Originale'
    Assert-Equal '3 0' "$($s.EditsSkipped) $($s.OriginalsSkipped)" 'Ausgelassene Bearbeitungen gezählt'
    Remove-Item "$a\IMG_E0150.JPG", "$a\IMG_0160.HEIC", "$a\IMG_E0160.JPG"

    Get-ChildItem -LiteralPath $target | Remove-Item -Recurse
    $state = New-ImportState
    $found = @(Find-ImportEntry -SourcePath $phone -TargetFolder $target -StartDate '2026-12-11' -Exact -State $state)
    Assert-Equal 'IMG_0100.HEIC' ($found.Name -join ' ') 'Vorschau hält das Startdatum genau ein'
    $found = @(Find-ImportEntry -SourcePath $phone -TargetFolder $target -StartDate '2026-11-01' -Exact -State (New-ImportState))
    Import-Entry @($found | Where-Object Name -eq 'IMG_0101.HEIC') $target ([datetime]::MinValue) $true $state
    Assert-Equal '2026-11\2026-11-20_08-00-00_IMG_0101.HEIC' (Files) 'Nur die Auswahl wird importiert'
    Assert-Equal 1 $state.Handled.Count 'Fertige Datei wird gemeldet'

    $state = New-ImportState
    Invoke-PhotoImport -SourcePath 'gibt-es-nicht' -TargetFolder $target -StartDate $new -State $state
    Assert-Equal 'True' ($state.Done -and $state.Error -like '*nicht gefunden*') 'Fehlendes Handy wird gemeldet'

    $null = New-Item -ItemType Directory "$root\gesperrt\DCIM"
    Assert-Equal 'False False True' "$(Test-DeviceReady 'gibt-es-nicht') $(Test-DeviceReady "$root\gesperrt") $(Test-DeviceReady $phone)" 'Gesperrtes Gerät wird erkannt'

    Assert-Equal (& "$app\Erstellen.ps1" -Stand) ([Diagnostics.FileVersionInfo]::GetVersionInfo("$app\PhotoImport.exe").ProductVersion) 'PhotoImport.exe ist aktuell (sonst Erstellen.ps1 ausführen)'
    Assert-Equal '' ($program.GetReferencedAssemblies().Name -like 'System.Management*') 'Programm kommt ohne PowerShell aus'

    # Zeitraum mit Enddatum, letzter Import, große Ansicht
    Assert-Equal ([datetime]'2026-11-20 08:00') (Get-LastImportDate $target) 'Datum des letzten Imports'
    Assert-Equal '' (Get-LastImportDate "$root\leer") 'Ordner ohne Import hat kein letztes Datum'
    Get-ChildItem -LiteralPath $target | Remove-Item -Recurse
    $edited = "$a\IMG_0101.HEIC"; [IO.File]::SetLastWriteTime($edited, [datetime]'2026-12-15 10:00')     # später bearbeitet, trotzdem alt
    $state = New-ImportState
    $found = @(Find-ImportEntry -SourcePath $phone -TargetFolder $target -StartDate '2026-11-01' -EndDate '2026-12-10' -Exact -State $state)
    Assert-Equal 'IMG_0101.HEIC IMG_0101.MOV IMG_0100.HEIC IMG_E0100.JPG' ((@($found.Name) | Sort-Object { $_ -replace '0101', '0000' }) -join ' ') 'Enddatum in der Vorschau, letzter Tag zählt mit'
    Assert-Equal 1 $state.TooNew 'Neuere Datei ausgelassen'
    Write-Photo "$a\IMG_0200.HEIC" '2026:12:12 09:00:00' ([datetime]'2026-12-11 09:00')     # Dateidatum in Reserve, Aufnahme zu neu
    $null = New-Item -ItemType Directory "$phone\DCIM\202702_a"
    Write-Photo "$phone\DCIM\202702_a\IMG_0300.HEIC" '2027:02:01 09:00:00' ([datetime]'2027-02-01 09:00')
    $state = New-ImportState
    Invoke-PhotoImport -SourcePath $phone -TargetFolder $target -StartDate '2026-11-01' -EndDate '2026-12-10' -State $state
    Assert-Equal '4/0/0/0 2 1' "$(Summary $state) $($state.TooNew) $($state.SkippedFolders)" 'Import mit Enddatum'
    $s = Import '2026-11-01'
    Assert-Equal '3/4/0/0' (Summary $s) 'Ohne Enddatum kommt der Rest nach'

    $entry = @(Find-ImportEntry -SourcePath $phone -TargetFolder "$root\leer" -StartDate '2026-12-12' -Exact -State (New-ImportState))[0]
    $progress = New-Object PhotoImport.CopyProgress
    $path = Get-EntryView $entry "$root\ansicht" $progress
    Assert-Equal (Get-FileHash $entry.SourceId).Hash (Get-FileHash $path).Hash 'Große Ansicht bekommt die ganze Datei'
    Assert-Equal "$($entry.Size) 0" "$($progress.BytesDone) $($null = Get-EntryView $entry "$root\ansicht" $progress; $progress.BytesDone)" 'Zweites Öffnen ohne neues Laden'

    $matrix = (BE32 0) + (BE32 65536) + (BE32 0) + (BE32 4294901760) + (BE32 0) + (BE32 0) + (BE32 0) + (BE32 0) + (BE32 1073741824)
    $tkhd = New-Atom 'tkhd' ([byte[]]((New-Object byte[] 40) + $matrix + (BE32 125829120) + (BE32 70778880)))
    [IO.File]::WriteAllBytes("$root\hochkant.mov", [byte[]]((New-Atom 'mdat' (New-Object byte[] 50)) + (New-Atom 'moov' (New-Atom 'trak' ([byte[]]($tkhd + (New-Object byte[] 40)))))))
    Assert-Equal 90 ([PhotoImport.LocalFile]::GetVideoRotation("$root\hochkant.mov")) 'Drehung eines Hochkant-Videos'
    # Neuestes Foto einer nach Jahren sortierten Sammlung
    $archive = "$root\Sammlung [alt]"
    $null = New-Item -ItemType Directory -Force "$archive\2025\2025-12 Fest", "$archive\2026\2026-06 See", "$archive\2027", "$archive\Import"
    Write-Photo "$archive\2025\2025-12 Fest\a.JPG" '2025:12:31 23:00:00' ([datetime]'2026-12-15')
    Write-Photo "$archive\2026\2026-06 See\b.HEIC" '2026:06:12 18:00:00' ([datetime]'2026-06-13')
    Write-Photo "$archive\2026\c.JPG" '2026:02:01 10:00:00' ([datetime]'2026-12-15')         # später kopiert, trotzdem älter
    Write-Photo "$archive\2026\d.JPG" '2090:01:01 10:00:00' ([datetime]'2026-06-14')         # Kamera-Uhr falsch
    [IO.File]::WriteAllText("$archive\2026\e.JPG", 'ohne Aufnahmedatum'); Set-FileDate "$archive\2026\e.JPG" ([datetime]'2026-12-16')
    Write-Photo "$archive\Import\f.JPG" '2026:12:01 10:00:00' ([datetime]'2026-12-01')
    $newest = Get-NewestPhoto $archive
    Assert-Equal "$archive\2026\2026-06 See\b.HEIC $([datetime]'2026-06-12 18:00')" "$($newest.Path) $($newest.Date)" 'Neuestes Foto aus dem neuesten Jahresordner mit Fotos'
    Assert-Equal 'f.JPG' (Split-Path (Get-NewestPhoto "$archive\Import").Path -Leaf) 'Sammlung ohne Jahresordner'
    Assert-Equal '' (Get-NewestPhoto "$archive\2027") 'Leere Sammlung'
    Write-Photo "$root\spaet.HEIC" '2026:05:05 10:00:00' $new $true (('x' * 300KB) + "Exif`0`0")
    Assert-Equal ([datetime]'2026-05-05 10:00') (Get-CaptureDate "$root\spaet.HEIC") 'Datum weit hinten in der Datei'

    # Android: ganzer Speicher sichtbar, nur die Fotoordner zählen
    $droid = "$root\Pixel"; $store = "$droid\Interner Speicher"
    $null = New-Item -ItemType Directory "$store\Android\media\WhatsApp", "$store\DCIM\Camera", "$store\DCIM\.thumbnails", "$store\DCIM\202611_Urlaub", "$store\Pictures\Screenshots", "$store\Movies", "$store\Music", "$droid\SD-Karte\DCIM"
    $day = [datetime]'2026-12-12 10:00'
    foreach ($name in 'Android\media\WhatsApp\x.jpg', 'DCIM\.thumbnails\x.jpg', 'DCIM\Camera\.trashed-1-x.jpg', 'Music\cover.jpg', 'DCIM\Camera\PXL_20261212_090000123.jpg',
        'DCIM\202611_Urlaub\a.jpg', 'Pictures\Screenshots\b.png', 'Movies\c.3gp') { [IO.File]::WriteAllText("$store\$name", $name); Set-FileDate "$store\$name" $day }
    [IO.File]::WriteAllText("$droid\SD-Karte\DCIM\d.mp4", 'd'); Set-FileDate "$droid\SD-Karte\DCIM\d.mp4" $day
    $found = @(Find-ImportEntry -SourcePath $droid -TargetFolder "$root\leer" -StartDate '2026-12-01' -Exact -State (New-ImportState))
    Assert-Equal 'a.jpg b.png c.3gp d.mp4 PXL_20261212_090000123.jpg' (($found.Name | Sort-Object) -join ' ') 'Android: nur Fotoordner, ohne Papierkorb und App-Daten'
    $dates = 'IMG_20261205_183010.jpg', 'PXL_20261205_183010123.jpg', 'IMG-20261205-WA0001.jpg', '20269999_1.jpg', 'IMG_1234.JPG' | ForEach-Object { $d = [PhotoImport.CaptureDate]::FromName($_); if ($d) { $d.ToString('MMdd-HHmmss') } else { '-' } }
    Assert-Equal '1205-183010 1205-183010 1205-000000 - -' ($dates -join ' ') 'Datum aus Android-Dateinamen'

    Write-Photo "$root\ohne.HEIC" '2026:12:05 09:00:00' $new $true 'ftypheic'
    Assert-Equal ([datetime]'2026-12-05 09:00:00') (Get-CaptureDate "$root\ohne.HEIC") 'HEIC ohne Exif-Kennung'
    $message = try { Import-Entry @(New-Object PhotoImport.MediaEntry -Property @{ Id = 1; Name = 'x.jpg'; Size = 1PB }) "$root\voll" ([datetime]::MinValue) $false (New-ImportState); '' } catch { $_.Exception.Message }
    Assert-Equal 'True' ($message -like 'Zu wenig Platz*') 'Zu wenig Speicherplatz wird vorher gemeldet'

    $null = New-Item -ItemType Directory "$root\app"
    [IO.File]::WriteAllText("$root\app\settings.json", 'alt')
    $moved = Get-SettingsPath "$root\app" "$root\daten"
    Assert-Equal "$root\daten\PhotoImport\settings.json alt" "$moved $([IO.File]::ReadAllText($moved))" 'Einstellungen aus dem Programmordner übernommen'
    [IO.File]::WriteAllText($moved, 'neu')
    Assert-Equal 'neu' ([IO.File]::ReadAllText((Get-SettingsPath "$root\app" "$root\daten"))) 'Spätere Einstellungen bleiben erhalten'

    $file = "$root\neu\settings.json"
    Save-ImportSettings $file @{ TargetFolder = $target; StartDate = [datetime]'2026-12-01'; IncludeVideos = $false; IncludeLiveVideos = $true; Theme = 'Kosmos'; OpenFolder = $true; ArchiveFolder = $archive }
    $r = Read-ImportSettings $file
    Assert-Equal "$target|2026-12-01|False|True|True|Kosmos|True|$archive" "$($r.TargetFolder)|$($r.StartDate.ToString('yyyy-MM-dd'))|$($r.IncludeVideos)|$($r.IncludeLiveVideos)|$($r.MonthFolders)|$($r.Theme)|$($r.OpenFolder)|$($r.ArchiveFolder)" 'Einstellungen gemerkt'
    # Bis 1.0.1 schrieb PowerShell die Datei. Beide Fassungen müssen die Einstellungen der anderen lesen können.
    @{ TargetFolder = $target; StartDate = '2026-12-01'; OnlyEdited = $true; MonthFolders = $false; Theme = 'Sand' } | ConvertTo-Json | Set-Content -LiteralPath $file -Encoding UTF8
    $r = Read-ImportSettings $file
    Assert-Equal "$target|2026-12-01|True|False|True|Sand" "$($r.TargetFolder)|$($r.StartDate.ToString('yyyy-MM-dd'))|$($r.Edits -eq 'EditedOnly')|$($r.MonthFolders)|$($r.IncludeVideos)|$($r.Theme)" 'Einstellungen aus Version 1.0 gelesen'
    $r.Save($file)
    $json = Get-Content -LiteralPath $file -Raw -Encoding UTF8 | ConvertFrom-Json
    Assert-Equal "$target|2026-12-01|True" "$($json.TargetFolder)|$($json.StartDate)|$($json.OnlyEdited)" 'Einstellungen bleiben für Version 1.0 lesbar'
    Save-ImportSettings $file @{ Edits = 'OriginalOnly'; Language = 'en'; Cosmo = 'calm'; Layout = 'plain' }
    $r = Read-ImportSettings $file
    Assert-Equal 'OriginalOnly|en|calm|plain' "$($r.Edits)|$($r.Language)|$($r.Cosmo)|$($r.Layout)" 'Fassung, Sprache, Cosmo und Layout gemerkt'

    # Jedes Bedienelement soll auch im Layout "Sachlich" einen Platz haben. Nur die Cosmo-Auswahl fehlt dort mit Absicht.
    $controls = [regex]::Matches([IO.File]::ReadAllText("$app\PhotoImport.xaml"), '<(?:Button|ComboBox|CheckBox|TextBox|DatePicker|ProgressBar) x:Name="([A-Z]\w+)"').ForEach({ $_.Groups[1].Value }) | Where-Object { $_ -notmatch '^(PART_|View|Zoom$|Day$|CosmoBox$)' }
    $slots = [regex]::Matches([IO.File]::ReadAllText("$app\PhotoImport.Plain.xaml"), 'Tag="(\w+)"').ForEach({ $_.Groups[1].Value })
    Assert-Equal '' (($controls | Where-Object { $slots -notcontains $_ }) -join ' ') 'Layout Sachlich: kein Bedienelement vergessen'
    Assert-Equal @($slots | Select-Object -Unique).Count @($slots).Count 'Layout Sachlich: kein Platz doppelt'
    [IO.File]::WriteAllText($file, '{ kaputt')
    Assert-Equal 'True' (Read-ImportSettings $file).IncludeVideos 'Beschädigte Einstellungen: Standardwerte'

    # Sprache
    $reader = New-Object IO.StreamReader ($program.GetManifestResourceStream('PhotoImport.xaml'))
    $xaml = $reader.ReadToEnd(); $reader.Dispose()
    $german = [PhotoImport.Texts]::TranslateXaml($xaml)
    Get-ChildItem -LiteralPath $target | Remove-Item -Recurse
    $first = Import '2026-12-10'
    [PhotoImport.Texts]::Use('en')
    $english = [PhotoImport.Texts]::TranslateXaml($xaml)
    $body = { param($x) ($x -replace '(?s)<!--.*?-->') }
    Assert-Equal 'True True False' "$($german.Contains('"Vorschau laden"')) $($english.Contains('"Load preview"')) $((& $body $german).Contains('|') -or (& $body $english).Contains('|'))" 'Fenstertexte in beiden Sprachen'
    Assert-Equal '' (([regex]::Matches((& $body $english), '"[^"]*[äöüßÄÖÜ][^"]*"') | ForEach-Object Value) -join ' ') 'Keine deutschen Reste im englischen Fenster'
    $s = Import '2026-12-10'
    Assert-Equal "0/$($first.Imported)/0/0" ((Summary $s) -replace '/\d+/(\d+)$', '/0/$1') 'Protokoll gilt in beiden Sprachen'
    $state = New-ImportState
    Invoke-PhotoImport -SourcePath 'gibt-es-nicht' -TargetFolder $target -StartDate $new -State $state
    Assert-Equal 'True' ($state.Error -like '*not found*') 'Englische Fehlermeldung'
    Assert-Equal 'True' ([PhotoImport.Texts]::FullDate([datetime]'2026-12-24') -match '^Thursday, (24 December|December 24,) 2026$') 'Englisches Datum'
    [PhotoImport.Texts]::Use('de')
    Assert-Equal 'Donnerstag, 24. Dezember 2026' ([PhotoImport.Texts]::FullDate([datetime]'2026-12-24')) 'Deutsches Datum'
}
finally { Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue }

if ($script:failed) { "`n$($script:failed) Test(s) fehlgeschlagen"; exit 1 } else { "`nAlle Tests bestanden" }
