# Importlogik ohne GUI. Läuft mit Windows PowerShell 5.1 und PowerShell 7.
# Vom Handy wird nur gelesen, dort wird nie etwas geändert oder gelöscht.

if (-not ('PhotoImport.MediaSource' -as [type])) { Add-Type -Path (Join-Path $PSScriptRoot 'PhotoImport.Native.cs') }

$script:PhotoExtensions = '.heic', '.heif', '.jpg', '.jpeg', '.png', '.dng', '.gif', '.webp', '.avif', '.tif', '.tiff'
$script:VideoExtensions = '.mov', '.mp4', '.m4v', '.3gp'
$script:LogName = 'PhotoImport-Protokoll.txt'
$script:Latin1 = [Text.Encoding]::GetEncoding(28591)
$script:Invariant = [Globalization.CultureInfo]::InvariantCulture

# ---------- Aufnahmedatum aus der Datei lesen ----------

function Get-TiffDate {
    # Liest das Aufnahmedatum aus einem EXIF/TIFF-Block, der bei $Base beginnt.
    param([byte[]]$Bytes, [int]$Base)

    $little = $Bytes[$Base] -eq 0x49
    $u16 = {
        param($p)
        if ($little) { [int]$Bytes[$p] + 256 * $Bytes[$p + 1] } else { 256 * $Bytes[$p] + $Bytes[$p + 1] }
    }
    $u32 = {
        param($p)
        if ($little) { [long](& $u16 $p) + 65536L * (& $u16 ($p + 2)) } else { 65536L * (& $u16 $p) + (& $u16 ($p + 2)) }
    }
    $readIfd = {
        param($offset)
        $tags = @{}
        $p = $Base + $offset
        if ($offset -le 0 -or $p + 2 -gt $Bytes.Length) { return $tags }
        $count = & $u16 $p
        for ($i = 0; $i -lt $count; $i++) {
            $entry = $p + 2 + 12 * $i
            if ($entry + 12 -gt $Bytes.Length) { break }
            # Nur die vier Felder auswerten, die gebraucht werden: Das spart den größten Teil der Zeit.
            $tag = if ($little) { $Bytes[$entry] + 256 * $Bytes[$entry + 1] } else { 256 * $Bytes[$entry] + $Bytes[$entry + 1] }
            if ($tag -eq 0x8769 -or $tag -eq 0x9003 -or $tag -eq 0x9004 -or $tag -eq 0x0132) { $tags[$tag] = & $u32 ($entry + 8) }
        }
        $tags
    }
    $readDate = {
        param($offset)
        $p = $Base + $offset
        if ($p + 19 -gt $Bytes.Length) { return $null }
        $date = [datetime]::MinValue
        $text = $script:Latin1.GetString($Bytes, $p, 19)
        if ([datetime]::TryParseExact($text, 'yyyy:MM:dd HH:mm:ss', $script:Invariant, 'None', [ref]$date)) { $date }
    }

    $ifd0 = & $readIfd (& $u32 ($Base + 4))
    if ($ifd0.ContainsKey(0x8769)) {
        $exif = & $readIfd $ifd0[0x8769]
        foreach ($tag in 0x9003, 0x9004) {
            if ($exif.ContainsKey($tag)) {
                $date = & $readDate $exif[$tag]
                if ($date) { return $date }
            }
        }
    }
    if ($ifd0.ContainsKey(0x0132)) { return & $readDate $ifd0[0x0132] }
}

function Get-PhotoDate {
    # -HeadOnly: nur den Dateianfang lesen, dort steht das Datum fast immer.
    param([string]$Path, [switch]$HeadOnly)

    if ($HeadOnly) {
        $stream = [IO.File]::OpenRead($Path)
        try {
            $bytes = New-Object byte[] ([int][Math]::Min(256KB, $stream.Length))
            $null = $stream.Read($bytes, 0, $bytes.Length)
        }
        finally { $stream.Dispose() }
    }
    else { $bytes = [IO.File]::ReadAllBytes($Path) }
    if ($bytes.Length -lt 16) { return $null }
    $text = $script:Latin1.GetString($bytes)
    $headers = "II*`0", "MM`0*"

    foreach ($header in $headers) {
        if ($text.StartsWith($header, [StringComparison]::Ordinal)) { return Get-TiffDate $bytes 0 }   # DNG/TIFF
    }
    foreach ($prefix in "Exif`0`0", 'eXIf') {    # JPG und HEIC, PNG
        foreach ($header in $headers) {
            $at = $text.IndexOf($prefix + $header, [StringComparison]::Ordinal)
            if ($at -ge 0) {
                $date = Get-TiffDate $bytes ($at + $prefix.Length)
                if ($date) { return $date }
            }
        }
    }
    # Manche Android-Handys lassen in HEIC, AVIF und WebP die Kennung "Exif" weg.
    if ([IO.Path]::GetExtension($Path) -in '.heic', '.heif', '.avif', '.webp') {
        foreach ($header in "II*`0$([char]8)`0`0`0", "MM`0*`0`0`0$([char]8)") {
            $at = $text.IndexOf($header, [StringComparison]::Ordinal)
            if ($at -ge 0) {
                $date = Get-TiffDate $bytes $at
                if ($date) { return $date }
            }
        }
    }
}

function Get-VideoDate {
    # Sucht den moov-Block (MOV/MP4), ohne das ganze Video in den Speicher zu laden.
    param([string]$Path)

    $stream = [IO.File]::OpenRead($Path)
    try {
        $head = New-Object byte[] 16
        while ($stream.Position + 8 -le $stream.Length) {
            $start = $stream.Position
            $read = $stream.Read($head, 0, 16)
            $size = [long][Net.IPAddress]::NetworkToHostOrder([BitConverter]::ToInt32($head, 0)) -band 0xFFFFFFFFL
            $type = $script:Latin1.GetString($head, 4, 4)
            if ($size -eq 1 -and $read -eq 16) { $size = [Net.IPAddress]::NetworkToHostOrder([BitConverter]::ToInt64($head, 8)) }
            elseif ($size -eq 0) { $size = $stream.Length - $start }
            if ($size -lt 8 -or $start + $size -gt $stream.Length) { return $null }

            if ($type -eq 'moov') {
                if ($size -gt 200MB) { return $null }
                $moov = New-Object byte[] $size
                $stream.Position = $start
                $done = 0
                while ($done -lt $size) {
                    $n = $stream.Read($moov, $done, $size - $done)
                    if ($n -le 0) { return $null }
                    $done += $n
                }
                $text = $script:Latin1.GetString($moov)
                # Apple speichert die Ortszeit der Aufnahme als Text, z. B. 2026-12-01T14:03:22+0100
                if ($text.Contains('com.apple.quicktime.creationdate') -and
                    $text -match '(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d)[+-]\d\d:?\d\d') {
                    return [datetime]::ParseExact($Matches[1], 'yyyy-MM-ddTHH:mm:ss', $script:Invariant)
                }
                $at = $text.IndexOf('mvhd', [StringComparison]::Ordinal)
                if ($at -lt 0) { return $null }
                if ($moov[$at + 4] -eq 1) { $seconds = [Net.IPAddress]::NetworkToHostOrder([BitConverter]::ToInt64($moov, $at + 8)) }
                else { $seconds = [long][Net.IPAddress]::NetworkToHostOrder([BitConverter]::ToInt32($moov, $at + 8)) -band 0xFFFFFFFFL }
                if ($seconds -le 0) { return $null }
                $date = ([datetime]::SpecifyKind([datetime]'1904-01-01', 'Utc')).AddSeconds($seconds).ToLocalTime()
                if ($date.Year -ge 1990) { return $date }
                return $null
            }
            $stream.Position = $start + $size
        }
    }
    finally { $stream.Dispose() }
}

function Get-CaptureDate {
    # Aufnahmedatum aus den Metadaten; $null, wenn keins vorhanden ist.
    param([Parameter(Mandatory)][string]$Path)
    try {
        if ($script:VideoExtensions -contains [IO.Path]::GetExtension($Path)) { return Get-VideoDate $Path }
        $date = Get-PhotoDate $Path -HeadOnly
        if ($date) { $date } elseif ((Get-Item -LiteralPath $Path -Force).Length -gt 256KB) { Get-PhotoDate $Path }
    }
    catch { $null }
}

# ---------- Zugriff auf das Gerät ----------

function Get-PhoneDevice {
    # Alle per USB angeschlossenen Handys und Kameras, Apple-Geräte zuerst.
    [PhotoImport.DeviceList]::Portable() | ForEach-Object {
        $key = ($_.Substring(4) -split '#')[0..2] -join '\'
        $info = Get-ItemProperty -LiteralPath "HKLM:\SYSTEM\CurrentControlSet\Enum\$key" -ErrorAction SilentlyContinue
        $name = if ($info.FriendlyName) { $info.FriendlyName } elseif ($info.DeviceDesc) { $info.DeviceDesc -replace '^.*;' } else { 'Gerät' }
        [pscustomobject]@{ Name = $name; Path = $_; IsApple = $_ -match 'vid_05ac' }
    } | Sort-Object @{ Expression = 'IsApple'; Descending = $true }, Name
}

function Test-DeviceReady {
    # Ein gesperrtes iPhone ist zwar angeschlossen, zeigt aber keine Ordner.
    param([string]$Path)
    try {
        $source = [PhotoImport.MediaSource]::Open($Path)
        try {
            foreach ($id in $source.GetChildren($source.Root)) {
                if (-not $source.GetItem($id).IsFolder -or $source.GetChildren($id).Count) { return $true }
            }
        }
        finally { $source.Dispose() }
    }
    catch { }
    $false
}

function Get-NameDate([string]$Name) {
    # Android-Dateien tragen das Datum meist im Namen: IMG_20261205_183010.jpg, 20261205_183010.mp4, IMG-20261205-WA0001.jpg
    if ($Name -notmatch '(?<!\d)((?:19|20)\d{6})(?:[_-]?(\d{6}))?(?=\D|\d{3}\D)') { return }
    $date = [datetime]::MinValue
    $time = if ($Matches[2]) { $Matches[2] } else { '000000' }
    foreach ($text in "$($Matches[1])$time", "$($Matches[1])000000") {
        if ([datetime]::TryParseExact($text, 'yyyyMMddHHmmss', $script:Invariant, 'None', [ref]$date)) { return $date }
    }
}

function Get-MediaItem {
    # Listet rekursiv alle Fotos und Videos der Quelle auf.
    param($Source, [string]$Parent, [string]$FolderName, [datetime]$StartDate, [datetime]$EndDate, $State, [int]$Depth = 0)

    $ids = $Source.GetChildren($Parent)
    $label = $FolderName -replace '^.*/'
    if ($Source.Incomplete) { $State.Messages.Enqueue("ACHTUNG: Der Ordner $(if ($label) { $label } else { 'des Geräts' }) ließ sich nicht vollständig lesen, es können Fotos fehlen. Bitte Gerät neu anstecken und noch einmal suchen.") }
    # Android zeigt den ganzen Speicher samt App-Daten. Dort nur die Ordner für Fotos und Videos öffnen.
    $android = $false
    $known = @{}
    if ($Depth -le 1) {
        foreach ($id in $ids) {
            if ($State.Cancel) { return }
            $known[$id] = $Source.GetItem($id)
            if ($known[$id].IsFolder -and $known[$id].Name -eq 'Android') { $android = $true }
        }
    }
    $number = 0
    foreach ($id in $ids) {
        if ($State.Cancel) { return }
        $number++
        $item = if ($known[$id]) { $known[$id] } else { $Source.GetItem($id) }
        # Auf Android sind Zeichen erlaubt, die Windows in Dateinamen ablehnt.
        $name = if ($item.Name) { $item.Name -replace '[\\/:*?"<>|\x00-\x1f]', '_' }
        if ($name -like '.*') { continue }      # versteckt: Papierkorb, Vorschaubilder, halbfertige Aufnahmen

        if ($item.IsFolder) {
            if ($android -and $name -notin 'DCIM', 'Pictures', 'Movies') { continue }
            # iPhone-Ordner heißen nach Monat (202612_a). Das iPhone braucht je Datei etwa 50 ms,
            # deshalb Monate außerhalb des Zeitraums gar nicht erst öffnen (ein Tag Reserve).
            $month = if ($name -match '^(\d{4}(0[1-9]|1[0-2]))_[a-z_]$') { $Matches[1] }
            if ($month -and (
                    ($StartDate -gt [datetime]::MinValue.AddDays(1) -and $month -lt $StartDate.AddDays(-1).ToString('yyyyMM', $script:Invariant)) -or
                    ($EndDate -lt [datetime]::MaxValue.AddDays(-2) -and $month -gt $EndDate.AddDays(1).ToString('yyyyMM', $script:Invariant)))) {
                $State.SkippedFolders++
            }
            else { Get-MediaItem $Source $id "$FolderName/$name" $StartDate $EndDate $State ($Depth + 1) }
            continue
        }
        $State.Status = "Durchsuche ${label}: $number von $($ids.Count)"
        # Einzelne iPhone-Dateien haben keinen Namen und lassen sich nicht lesen.
        if (-not $name) { $State.Unreadable++; continue }
        $extension = [IO.Path]::GetExtension($name).ToLowerInvariant()
        $isVideo = $script:VideoExtensions -contains $extension
        if (-not $isVideo -and $script:PhotoExtensions -notcontains $extension) { continue }

        $stem = [IO.Path]::GetFileNameWithoutExtension($name)
        $State.Found++
        if (-not $item.Date) { $item.Date = $item.First = Get-NameDate $name }
        [pscustomobject]@{
            Id = $State.Found; Source = $Source; SourceId = $id; Name = $name; Size = $item.Size; Date = $item.Date; First = $item.First
            Key = "$name|$($item.Size)|$(if ($item.Date) { $item.Date.ToUniversalTime().ToString('s', $script:Invariant) })"
            Kind = if ($isVideo) { 'Video' } else { 'Foto' }
            # Bearbeitete Fassungen heißen IMG_E1234, das Original IMG_1234.
            Edited = $stem -match '^IMG_E\d+$'
            Group = "$FolderName/$($stem -replace '^IMG_E(\d+)$', 'IMG_$1')"
        }
    }
}
function Select-MediaItem {
    # Erkennt Live-Photo-Videos und wendet die Häkchen für Videos und Bearbeitungen an.
    param([object[]]$Items, [bool]$IncludeVideos, [bool]$IncludeLiveVideos, [bool]$OnlyEdited, $State)

    $photos = @{}
    $edited = @{}
    foreach ($entry in $Items) {
        if ($entry.Kind -eq 'Foto') { $photos[$entry.Group] = @($photos[$entry.Group]) + $entry }
        if ($entry.Edited) { $edited["$($entry.Group)|$($entry.Kind)"] = $true }
    }
    foreach ($entry in $Items) {
        $replaced = -not $entry.Edited -and $edited.ContainsKey("$($entry.Group)|$($entry.Kind)")
        if ($entry.Kind -eq 'Video') {
            # Live Photo: Foto und Video mit gleicher Nummer, praktisch gleichzeitig aufgenommen.
            foreach ($photo in $photos[$entry.Group]) {
                if ($photo -and $photo.Date -and $entry.Date -and [Math]::Abs(($photo.Date - $entry.Date).TotalSeconds) -le 10) { $entry.Kind = 'Live-Video' }
            }
            if ($entry.Kind -eq 'Live-Video' -and -not $IncludeLiveVideos) { $State.LiveSkipped++; continue }
            if ($entry.Kind -eq 'Video' -and -not $IncludeVideos) { continue }
        }
        if ($OnlyEdited -and $replaced) { $State.OriginalsSkipped++; continue }
        $entry
    }
}

function Get-EntryThumbnail {
    # Vorschaubild als JPG-Daten, $null wenn es keins gibt.
    param($Entry)
    try {
        $data = $Entry.Source.GetThumbnail($Entry.SourceId)
        if ($data.Length) { [pscustomobject]@{ Id = $Entry.Id; Data = $data; Rotation = 0 } }
    }
    catch { }
}

function Get-EntryRotation {
    # Nötige Drehung des Vorschaubilds. Liest die ganze Datei, deshalb nur für sichtbare Fotos.
    # Mit -Folder bleibt sie dort liegen und steht der großen Ansicht sofort bereit.
    param($Entry, [string]$Folder)
    # Bearbeitete Fassungen und Videos liegen schon richtig herum.
    if ($Entry.Kind -ne 'Foto' -or $Entry.Edited) { return 0 }
    try {
        if ($Folder) { [PhotoImport.LocalFile]::GetPhotoRotation((Get-EntryView $Entry $Folder @{ BytesDone = [long]0 })) }
        else { $Entry.Source.GetRotation($Entry.SourceId) }
    }
    catch { 0 }
}

function Copy-Entry {
    # Kopiert eine Datei in den Zwischenordner und prüft die Größe.
    param($Entry, [string]$StagingPath, $State)
    $path = Join-Path $StagingPath ('datei' + [IO.Path]::GetExtension($Entry.Name))
    $before = $State.BytesDone
    try {
        $Entry.Source.Copy($Entry.SourceId, $path, $State)
        $file = Get-Item -LiteralPath $path
        # Ab 4 GB melden manche Android-Handys nur den Höchstwert 4294967295.
        if ($file.Length -ne $Entry.Size -and -not ($Entry.Size -eq 4294967295 -and $file.Length -gt $Entry.Size)) { throw "Größe passt nicht (erwartet $($Entry.Size), erhalten $($file.Length) Bytes)." }
        $file
    }
    catch {
        $State.BytesDone = $before + $Entry.Size    # Fortschritt trotzdem weiterzählen
        throw $_.Exception.GetBaseException().Message
    }
}

function Get-EntryView {
    # Kopiert eine Datei in den Zwischenspeicher der großen Ansicht und liefert ihren Pfad.
    param($Entry, [string]$Folder, $Progress)
    $path = Join-Path $Folder "$($Entry.Id)-$($Entry.Name)"
    $Progress.BytesDone = [long]0
    if ((Test-Path -LiteralPath $path) -and (Get-Item -LiteralPath $path).Length -eq $Entry.Size) { return $path }
    $null = New-Item -ItemType Directory -Force -Path $Folder
    # Höchstens etwa 1 GB behalten, die ältesten Dateien zuerst löschen
    $cached = @(Get-ChildItem -LiteralPath $Folder -File | Sort-Object CreationTime)
    $sum = ($cached | Measure-Object Length -Sum).Sum + $Entry.Size
    foreach ($file in $cached) {
        if ($sum -le 1GB) { break }
        $sum -= $file.Length
        Remove-Item -LiteralPath $file.FullName -Force -ErrorAction SilentlyContinue
    }
    try {
        $Entry.Source.Copy($Entry.SourceId, $path, $Progress)
        if ((Get-Item -LiteralPath $path).Length -ne $Entry.Size) { throw 'unvollständig gelesen' }
    }
    catch { Remove-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue; throw }
    $path
}

# ---------- Import ----------

function New-ImportState {
    # Gemeinsamer Zustand zwischen Import und GUI (threadsicher).
    [hashtable]::Synchronized(@{
            Cancel = $false; Done = $false; Status = ''; Found = 0; Total = 0; Position = 0
            Imported = 0; AlreadyThere = 0; TooOld = 0; TooNew = 0; SkippedFolders = 0; Failed = 0; Error = $null
            BytesDone = [long]0; BytesTotal = [long]0; Wanted = $null
            ViewWanted = $null; ViewHovered = $null; ViewProgress = [hashtable]::Synchronized(@{ BytesDone = [long]0 })
            Viewed = [Collections.Queue]::Synchronized((New-Object Collections.Queue))
            LiveSkipped = 0; OriginalsSkipped = 0; Unreadable = 0; Items = $null
            Handled = [Collections.Queue]::Synchronized((New-Object Collections.Queue))   # Ids fertiger Dateien
            Thumbnails = [Collections.Queue]::Synchronized((New-Object Collections.Queue))
            Messages = [Collections.Queue]::Synchronized((New-Object Collections.Queue))
        })
}

function Read-ImportLog {
    # Protokoll im Zielordner: Schlüssel, Aufnahmedatum, Zieldatei (leer = war zu alt)
    param([string]$Path)
    $log = @{}
    if (Test-Path -LiteralPath $Path) {
        foreach ($line in [IO.File]::ReadAllLines($Path)) {
            $parts = $line.Split("`t")
            $date = [datetime]::MinValue
            if ($parts.Count -eq 3 -and [datetime]::TryParseExact($parts[1], 's', $script:Invariant, 'None', [ref]$date)) {
                $log[$parts[0]] = [pscustomobject]@{ Date = $date; Target = $parts[2] }
            }
        }
    }
    $log
}

function Get-TargetPath {
    # 2026-12-01_14-03-22_IMG_1234.HEIC; bei Namensgleichheit _2, _3 ...
    # Liegt genau diese Datei schon dort, ist Exists = $true.
    param([IO.FileInfo]$File, [string]$Name, [datetime]$Date, [string]$TargetFolder)

    $stem = $Date.ToString('yyyy-MM-dd_HH-mm-ss', $script:Invariant) + '_' + [IO.Path]::GetFileNameWithoutExtension($Name)
    $number = 1
    while ($true) {
        $suffix = if ($number -gt 1) { "_$number" } else { '' }
        $path = Join-Path $TargetFolder ($stem + $suffix + $File.Extension)
        if (-not (Test-Path -LiteralPath $path)) { return [pscustomobject]@{ Path = $path; Exists = $false } }
        if ((Get-Item -LiteralPath $path -Force).Length -eq $File.Length -and
            (Get-FileHash -LiteralPath $path).Hash -eq (Get-FileHash -LiteralPath $File.FullName).Hash) {
            return [pscustomobject]@{ Path = $path; Exists = $true }
        }
        $number++
    }
}

function Find-ImportEntry {
    # Sucht alles, was importiert werden soll, und liefert es chronologisch.
    # -Exact: Dateien vor dem Startdatum sofort aussortieren (für die Vorschau).
    param(
        [Parameter(Mandatory)][string]$SourcePath,
        [Parameter(Mandatory)][string]$TargetFolder,
        [Parameter(Mandatory)][datetime]$StartDate,
        [Nullable[datetime]]$EndDate,      # letzter Tag, leer = offen
        [bool]$IncludeVideos = $true,
        [bool]$IncludeLiveVideos = $false,
        [bool]$OnlyEdited = $false,
        [switch]$Exact,
        [Parameter(Mandatory)]$State
    )
    $start = $StartDate.Date
    $after = Get-DayAfter $EndDate
    $State.Status = 'Suche Dateien ...'
    try { $source = [PhotoImport.MediaSource]::Open($SourcePath) }
    catch { throw 'Das Gerät wurde nicht gefunden. Ist es angeschlossen und entsperrt?' }
    $todo = $null
    try {
        $log = Read-ImportLog (Join-Path $TargetFolder $script:LogName)

        $all = @(Get-MediaItem $source $source.Root '' $start $after $State)
        if ($State.Cancel) { return }
        if ($all.Count -eq 0 -and $State.SkippedFolders -eq 0) {
            throw 'Keine Fotos gefunden. Handy entsperren und erneut versuchen. iPhone: "Vertrauen" antippen, Android: USB auf "Dateiübertragung" stellen.'
        }
        # Ein Tag Reserve wegen Zeitzonen; genau geprüft wird nach dem Kopieren.
        $limit = if ($Exact) { $start } else { $start.AddDays(-1) }
        # Fürs Ende zählt das früheste Datum: Eine spätere Bearbeitung macht ein Foto nicht neuer.
        $upperLimit = if ($Exact -or $after -eq [datetime]::MaxValue) { $after } else { $after.AddDays(1) }
        $recent = foreach ($entry in $all) {
            # Protokolle der ersten Version kennen das Datum im Schlüssel noch nicht.
            if (-not $log[$entry.Key] -and $log["$($entry.Name)|$($entry.Size)"]) { $log[$entry.Key] = $log["$($entry.Name)|$($entry.Size)"] }
            $known = $log[$entry.Key]
            if ($known -and $known.Target) { $entry }
            elseif ($known -and $known.Date -lt $start) { $State.TooOld++ }
            elseif (-not $known -and $entry.Date -and $entry.Date -lt $limit) { $State.TooOld++ }
            elseif ($known -and $known.Date -ge $after) { $State.TooNew++ }
            elseif (-not $known -and $entry.First -and $entry.First -ge $upperLimit) { $State.TooNew++ }
            else { $entry }
        }
        if (-not $recent) { return }
        $selected = Select-MediaItem @($recent) $IncludeVideos $IncludeLiveVideos $OnlyEdited $State
        $todo = foreach ($entry in $selected) {
            if ($log[$entry.Key] -and $log[$entry.Key].Target) { $State.AlreadyThere++ } else { $entry }
        }
        $todo | Sort-Object Date, Name
    }
    finally { if (-not $todo) { $source.Dispose() } }     # sonst braucht der Import die Verbindung noch
}

function Get-DayAfter($EndDate) { if ($EndDate) { $EndDate.Date.AddDays(1) } else { [datetime]::MaxValue } }

function Get-LastImportDate {
    # Aufnahmedatum des neuesten Fotos, das schon in diesem Ordner gelandet ist; $null, wenn es keins gibt.
    param([string]$TargetFolder)
    $latest = (Get-Date).AddDays(1)    # falsch gestellte Kamera-Uhren nicht beachten
    Read-ImportLog (Join-Path $TargetFolder $script:LogName) | ForEach-Object { $_.Values } |
        Where-Object { $_.Target -and $_.Date -le $latest } |
        Sort-Object Date -Descending | Select-Object -First 1 -ExpandProperty Date
}

function Get-NewestPhoto {
    # Neuestes Foto oder Video einer Sammlung (Path, Date); $null, wenn es keins mit Aufnahmedatum gibt.
    # Gibt es Jahresordner (2026), zählt der neueste davon, in dem etwas liegt. Andere Ordner bleiben dann außen vor.
    param([string]$Folder)
    $limit = (Get-Date).AddDays(1)    # falsch gestellte Kamera-Uhren nicht beachten
    $years = @(Get-ChildItem -LiteralPath $Folder -Directory | Where-Object { $_.Name -match '^(19|20)\d\d$' } | Sort-Object Name -Descending | ForEach-Object FullName)
    foreach ($path in $(if ($years) { $years } else { $Folder })) {
        $best = $null
        $files = Get-ChildItem -LiteralPath $path -Recurse -File -ErrorAction SilentlyContinue |
            Where-Object { $script:PhotoExtensions -contains $_.Extension -or $script:VideoExtensions -contains $_.Extension } | Sort-Object LastWriteTime -Descending
        foreach ($file in $files) {
            # Das Dateidatum liegt nie vor der Aufnahme (ein Tag Reserve), ab hier kommt also nichts Neueres mehr.
            if ($best -and $file.LastWriteTime -lt $best.Date.AddDays(-1)) { break }
            $date = Get-CaptureDate $file.FullName
            if ($date -and $date -le $limit -and (-not $best -or $date -gt $best.Date)) { $best = [pscustomobject]@{ Path = $file.FullName; Date = $date } }
        }
        if ($best) { return $best }
    }
}

function Import-Entry {
    # Kopiert die gefundenen Dateien. StartDate = MinValue: alles übernehmen (Einzelauswahl).
    param([object[]]$Entries, [string]$TargetFolder, [datetime]$StartDate, [bool]$MonthFolders, $State, [Nullable[datetime]]$EndDate)

    $ErrorActionPreference = 'Stop'
    $start = $StartDate.Date
    $after = Get-DayAfter $EndDate
    $null = New-Item -ItemType Directory -Force -Path $TargetFolder
    $TargetFolder = (Get-Item -LiteralPath $TargetFolder).FullName
    $logPath = Join-Path $TargetFolder $script:LogName
    $State.Total = $Entries.Count
    $State.BytesTotal = [long]($Entries | Measure-Object Size -Sum).Sum

    $free = try { (New-Object IO.DriveInfo ([IO.Path]::GetPathRoot($TargetFolder))).AvailableFreeSpace } catch { $null }      # Netzwerkordner: unbekannt
    if ($null -ne $free -and $State.BytesTotal -gt $free) {
        throw "Zu wenig Platz im Ziel: Gebraucht werden $([Math]::Ceiling($State.BytesTotal / 1MB)) MB, frei sind $([Math]::Floor($free / 1MB)) MB."
    }

    # Zwischenordner im Ziel: gleiches Laufwerk, dadurch ist das Verschieben sofort fertig.
    $staging = Join-Path $TargetFolder ('.photoimport-' + [guid]::NewGuid().ToString('N'))
    $null = New-Item -ItemType Directory -Path $staging
    $failuresInRow = 0
    try {
        foreach ($entry in $Entries) {
            if ($State.Cancel) { break }
            $State.Status = "Kopiere $($State.Position + 1) von $($State.Total): $($entry.Name)"
            try {
                $file = Copy-Entry $entry $staging $State
                $date = Get-CaptureDate $file.FullName
                if (-not $date) { $date = $entry.Date }
                if (-not $date) { $date = $file.LastWriteTime }

                $targetName = ''
                if ($date -lt $start) { $State.TooOld++ }
                elseif ($date -ge $after) { $State.TooNew++ }
                else {
                    $month = if ($MonthFolders) { $date.ToString('yyyy-MM', $script:Invariant) } else { '' }
                    $folder = if ($month) { Join-Path $TargetFolder $month } else { $TargetFolder }
                    $null = New-Item -ItemType Directory -Force -Path $folder
                    $target = Get-TargetPath $file $entry.Name $date $folder
                    if ($target.Exists) { $State.AlreadyThere++ }
                    else {
                        $file.IsReadOnly = $false
                        $file.LastWriteTime = $date
                        [IO.File]::Move($file.FullName, $target.Path)
                        $State.Imported++
                    }
                    $targetName = $target.Path.Substring($TargetFolder.Length).TrimStart('\')
                }
                [IO.File]::AppendAllText($logPath, "$($entry.Key)`t$($date.ToString('s', $script:Invariant))`t$targetName`r`n")
                $State.Handled.Enqueue($entry.Id)
                $failuresInRow = 0
            }
            catch {
                $State.Failed++
                $failuresInRow++
                $State.Messages.Enqueue("FEHLER $($entry.Name): $($_.Exception.Message)")
                if ($failuresInRow -ge 3) { throw 'Drei Fehler hintereinander, Import abgebrochen. Bitte das USB-Kabel kurz abziehen, wieder anstecken und erneut versuchen.' }
            }
            $State.Position++
        }
    }
    finally { Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue }
}

function Invoke-PhotoImport {
    # Suchen und Importieren in einem Schritt. Fehler landen in $State.Error.
    param(
        [Parameter(Mandatory)][string]$SourcePath,
        [Parameter(Mandatory)][string]$TargetFolder,
        [Parameter(Mandatory)][datetime]$StartDate,
        [Nullable[datetime]]$EndDate,
        [bool]$IncludeVideos = $true,
        [bool]$IncludeLiveVideos = $false,
        [bool]$OnlyEdited = $false,
        [bool]$MonthFolders = $true,
        [Parameter(Mandatory)]$State
    )
    try {
        $entries = @(Find-ImportEntry -SourcePath $SourcePath -TargetFolder $TargetFolder -StartDate $StartDate -EndDate $EndDate -IncludeVideos $IncludeVideos `
                -IncludeLiveVideos $IncludeLiveVideos -OnlyEdited $OnlyEdited -State $State)
        if ($entries.Count -and -not $State.Cancel) { Import-Entry $entries $TargetFolder $StartDate $MonthFolders $State -EndDate $EndDate }
    }
    catch { $State.Error = $_.Exception.Message }
    finally {
        if ($entries) { $entries[0].Source.Dispose() }
        $State.Done = $true
    }
}

function Get-SourceStamp {
    # Fingerabdruck der C#-Quellen, steht auch in PhotoImport.exe.
    param([string]$Folder)
    ('' + ('Start', 'Ui', 'Native' | ForEach-Object { (Get-FileHash -LiteralPath (Join-Path $Folder "PhotoImport.$_.cs")).Hash.Substring(0, 12) })) -replace ' ', '-'
}

# ---------- Einstellungen ----------

function Get-SettingsPath {
    # Einstellungen liegen im Benutzerordner. Frühere Versionen hatten sie neben dem Programm: einmal übernehmen.
    param([string]$AppFolder, [string]$DataFolder = [Environment]::GetFolderPath('ApplicationData'))
    $path = Join-Path $DataFolder 'PhotoImport\settings.json'
    $old = Join-Path $AppFolder 'settings.json'
    if (-not (Test-Path -LiteralPath $path) -and (Test-Path -LiteralPath $old)) {
        try {
            $null = New-Item -ItemType Directory -Force -Path (Split-Path $path)
            Copy-Item -LiteralPath $old -Destination $path
        }
        catch { }    # dann eben mit Standardwerten
    }
    $path
}

function Read-ImportSettings {
    param([string]$Path)
    $settings = @{
        TargetFolder = ''; ArchiveFolder = ''; StartDate = (Get-Date).Date.AddMonths(-1)
        IncludeVideos = $true; IncludeLiveVideos = $false; OnlyEdited = $false; MonthFolders = $true; OpenFolder = $false; Theme = ''
    }
    try {
        $saved = Get-Content -LiteralPath $Path -Raw -Encoding UTF8 -ErrorAction Stop | ConvertFrom-Json
        $settings.TargetFolder = [string]$saved.TargetFolder
        $settings.ArchiveFolder = [string]$saved.ArchiveFolder
        $settings.Theme = [string]$saved.Theme
        foreach ($name in 'IncludeVideos', 'IncludeLiveVideos', 'OnlyEdited', 'MonthFolders', 'OpenFolder') {
            if ($null -ne $saved.$name) { $settings[$name] = [bool]$saved.$name }
        }
        $settings.StartDate = [datetime]::ParseExact($saved.StartDate, 'yyyy-MM-dd', $script:Invariant)
    }
    catch { }   # erster Start oder beschädigte Datei: Standardwerte
    $settings
}

function Save-ImportSettings {
    param([string]$Path, [hashtable]$Settings)
    $copy = $Settings.Clone()
    $copy.StartDate = $Settings.StartDate.ToString('yyyy-MM-dd', $script:Invariant)
    $null = New-Item -ItemType Directory -Force -Path (Split-Path $Path)
    $copy | ConvertTo-Json | Set-Content -LiteralPath $Path -Encoding UTF8
}

Export-ModuleMember -Function Get-CaptureDate, Get-PhoneDevice, Test-DeviceReady, New-ImportState, Find-ImportEntry, Import-Entry, Invoke-PhotoImport,
    Get-EntryThumbnail, Get-EntryRotation, Get-EntryView, Get-LastImportDate, Get-NewestPhoto, Get-SourceStamp, Get-SettingsPath, Read-ImportSettings, Save-ImportSettings