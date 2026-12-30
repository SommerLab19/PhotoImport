# Fenster für den Foto-Import. Start über PhotoImport.exe, ohne sie auch mit powershell.exe -STA (Windows PowerShell 5.1).
# -SourceFolder: lokalen Ordner statt Gerät als Quelle anbieten (zum Ausprobieren).
# -SettingsPath: andere Einstellungsdatei, sonst %APPDATA%\PhotoImport\settings.json.
param([string]$SourceFolder, [string]$SettingsPath)

$ErrorActionPreference = 'Stop'
$wpf = 'PresentationFramework', 'PresentationCore', 'WindowsBase', 'System.Xaml'
Add-Type -AssemblyName $wpf
if (-not ('PhotoImport.CosmoStage' -as [type])) { Add-Type -Path (Join-Path $PSScriptRoot 'PhotoImport.Ui.cs') -ReferencedAssemblies $wpf }     # steckt in der exe schon fertig drin
$corePath = Join-Path $PSScriptRoot 'PhotoImport.Core.psm1'
Import-Module $corePath -Force
[PhotoImport.WindowStyling]::SetAppId()

if (-not $SettingsPath) { $SettingsPath = Get-SettingsPath $PSScriptRoot }
$settings = Read-ImportSettings $SettingsPath
$script:devices = @()
$script:mode = 'idle'      # idle, scan, thumbs, import
$script:state = $null
$script:worker = $null
$script:next = $null       # Aktion, die nach dem laufenden Schritt startet
$script:hasPreview = $false
$script:startedAt = $null
$script:closing = $false

# ---------- Fenster ----------

$window = [Windows.Markup.XamlReader]::Parse([IO.File]::ReadAllText((Join-Path $PSScriptRoot 'PhotoImport.xaml')))
foreach ($name in 'ThemeBox', 'Options', 'DeviceBox', 'RefreshButton', 'TargetBox', 'TargetHint', 'BrowseButton', 'DateBox', 'EndBox', 'SinceButton', 'ArchiveBox', 'ArchiveButton', 'NewestButton', 'MonthBox', 'VideoBox', 'EditedBox',
    'LiveBox', 'OpenBox', 'PreviewButton', 'StartButton', 'CancelButton', 'AllButton', 'NoneButton', 'StageHost', 'EmptyHint', 'Photos', 'Progress', 'StatusText', 'LogBox',
    'Main', 'AppTitle', 'Viewer', 'ViewTitle', 'ViewClose', 'ViewImage', 'ViewVideo', 'ViewHintBox', 'ViewHint', 'ViewBack', 'ViewNext', 'ViewCheck', 'ViewOpen',
    'ViewPlayer', 'ViewPlay', 'ViewTime', 'ViewSeek') {
    Set-Variable $name $window.FindName($name)
}
# Über Windows laden, der Icon-Leser von WPF kommt mit dieser Datei nicht zurecht.
Add-Type -AssemblyName System.Drawing
$icon = New-Object Drawing.Icon (Join-Path $PSScriptRoot 'assets\cosmo\cosmo.ico'), 48, 48
$window.Icon = [Windows.Interop.Imaging]::CreateBitmapSourceFromHIcon($icon.Handle, [Windows.Int32Rect]::Empty, [Windows.Media.Imaging.BitmapSizeOptions]::FromEmptyOptions())
$window.Height = [Math]::Min(1000, [Windows.SystemParameters]::WorkArea.Height - 16)
$taskbar = $window.TaskbarItemInfo = New-Object Windows.Shell.TaskbarItemInfo      # Fortschritt am Symbol in der Taskleiste
$stage = New-Object PhotoImport.CosmoStage
$stage.LoadSprites((Join-Path $PSScriptRoot 'assets\cosmo'))
$StageHost.Child = $stage
# Niedriges Fenster (kleiner Laptop): Cosmo pausiert, seine Meldung steht in der Titelzeile. So bleibt Platz für die Fotos.
$window.Add_SizeChanged({
        $low = $window.ActualHeight -lt 900
        if ($low -eq $stage.TextOnly) { return }
        $stage.TextOnly = $low
        [Windows.Controls.Grid]::SetRow($StageHost, $(if ($low) { 0 } else { 3 }))
        $StageHost.Margin = if ($low) { '0,0,230,12' } else { '0' }
        $AppTitle.Visibility = if ($low) { 'Hidden' } else { 'Visible' }
        $Main.RowDefinitions[3].Height = if ($low) { 0 } else { 160 }
        $Main.RowDefinitions[6].Height = if ($low) { 50 } else { 86 }
    })
$grid = New-Object PhotoImport.PhotoGrid $Photos

$DateBox.Language = $EndBox.Language = [Windows.Markup.XmlLanguage]::GetLanguage('de-DE')
$TargetBox.Text = $settings.TargetFolder
$ArchiveBox.Text = $settings.ArchiveFolder
$DateBox.SelectedDate = $settings.StartDate
$MonthBox.IsChecked = $settings.MonthFolders
$VideoBox.IsChecked = $settings.IncludeVideos
$LiveBox.IsChecked = $settings.IncludeLiveVideos
$EditedBox.IsChecked = $settings.OnlyEdited
$OpenBox.IsChecked = $settings.OpenFolder

# ---------- Designs ----------

$themes = [ordered]@{
    'Hell'   = @{ Page = '#F4F6F9'; Card = '#FFFFFF'; Field = '#FFFFFF'; Ink = '#1F2A37'; Muted = '#64717F'; Line = '#D8DEE6'; Accent = '#2F6FDB'; AccentInk = '#FFFFFF'; Soft = '#E4ECF8'; Warn = '#C02B2B'; Sky = '#EAF2FC', '#D3E3F6' }
    'Dunkel' = @{ Page = '#15181D'; Card = '#1E2228'; Field = '#252A32'; Ink = '#E8ECF1'; Muted = '#98A3B0'; Line = '#363D47'; Accent = '#5B9BF3'; AccentInk = '#0D1726'; Soft = '#2B3440'; Warn = '#FF7B72'; Sky = '#1B2230', '#2A3850'; Dark = $true }
    'Kosmos' = @{ Page = '#0F1024'; Card = '#191B38'; Field = '#21244A'; Ink = '#ECECFA'; Muted = '#A3A5CC'; Line = '#363A6B'; Accent = '#F2C14E'; AccentInk = '#221A05'; Soft = '#2B2F5C'; Warn = '#FF8A80'; Sky = '#12132E', '#3A2F66'; Dark = $true }
    'Ozean'  = @{ Page = '#F2F8FA'; Card = '#FFFFFF'; Field = '#FFFFFF'; Ink = '#20333E'; Muted = '#5E6F77'; Line = '#CFE0E8'; Accent = '#286582'; AccentInk = '#FFFFFF'; Soft = '#E4F1F7'; Warn = '#B8322A'; Sky = '#E4F1F7', '#BFDCE9' }
    'Salbei' = @{ Page = '#F5F8F5'; Card = '#FFFFFF'; Field = '#FFFFFF'; Ink = '#2E3933'; Muted = '#626C66'; Line = '#D4E0D9'; Accent = '#4F6E60'; AccentInk = '#FFFFFF'; Soft = '#E8F0EB'; Warn = '#B03A2E'; Sky = '#E8F0EB', '#C9DDD2' }
    'Sand'   = @{ Page = '#FAF7F3'; Card = '#FFFFFF'; Field = '#FFFFFF'; Ink = '#3C342F'; Muted = '#736860'; Line = '#E6DACF'; Accent = '#795B47'; AccentInk = '#FFFFFF'; Soft = '#F3EBE4'; Warn = '#B03A2E'; Sky = '#F7EFE7', '#E8D5C4' }
}

function Set-Theme([string]$Name) {
    if (-not $themes.Contains($Name)) {
        # "Wie Windows"
        $light = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize' -ErrorAction SilentlyContinue).AppsUseLightTheme
        $Name = if ($light -eq 0) { 'Dunkel' } else { 'Hell' }
    }
    $theme = $themes[$Name]
    foreach ($key in 'Page', 'Card', 'Field', 'Ink', 'Muted', 'Line', 'Accent', 'AccentInk', 'Soft', 'Warn') {
        [PhotoImport.WindowStyling]::SetColor($window, $key, $theme[$key])
    }
    $dark = [bool]$theme.Dark
    $stage.SetTheme($theme.Sky[0], $theme.Sky[1], $theme.Line, $theme.Card, $theme.Ink, $dark)
    [PhotoImport.WindowStyling]::SetTitleBar($window, $dark, $theme.Page, $theme.Ink)
}

foreach ($name in @('Wie Windows') + @($themes.Keys)) { $null = $ThemeBox.Items.Add($name) }
$ThemeBox.SelectedItem = if ($themes.Contains($settings.Theme)) { $settings.Theme } else { 'Wie Windows' }
Set-Theme $ThemeBox.SelectedItem

# ---------- Anzeige ----------

function Write-Log([string]$Text) {
    $run = New-Object Windows.Documents.Run "$(Get-Date -Format 'HH:mm:ss')  $Text"
    # Warnungen und Fehler erscheinen rot
    if ($Text -match '^(ACHTUNG|FEHLER)') { $run.SetResourceReference([Windows.Documents.TextElement]::ForegroundProperty, 'Warn') }
    $LogBox.Document.Blocks.Add((New-Object Windows.Documents.Paragraph $run -Property @{ Margin = '0,1' }))
    $LogBox.ScrollToEnd()
}
function Show-Warning([string]$Text) { $null = [Windows.MessageBox]::Show($window, $Text, 'PhotoImport by Cosmo', 'OK', 'Warning') }

function Get-FolderText($Box) {
    # "Als Pfad kopieren" im Explorer liefert Anführungszeichen mit. Unerlaubte Zeichen: wie leer behandeln.
    $text = $Box.Text.Trim().Trim('"').Trim()
    if ($text.IndexOfAny([IO.Path]::GetInvalidPathChars()) -ge 0) { '' } else { $text }
}

function Update-TargetHint {
    # Netzwerkordner bleiben außen vor, die Nachfrage könnte das Fenster lange aufhalten.
    $path = Get-FolderText $TargetBox
    $text = ''
    if ($path -match '^[A-Za-z]:\\.' -and -not (Test-Path -LiteralPath $path)) {
        $text = if (Test-Path -LiteralPath $path.Substring(0, 3)) { 'Diesen Ordner gibt es noch nicht. Er wird beim Import erstellt.' } else { "Das Laufwerk $($path.Substring(0, 2)) ist nicht vorhanden." }
    }
    $TargetHint.Text = $text
    $TargetHint.Visibility = if ($text) { 'Visible' } else { 'Collapsed' }
}
# Erst nachsehen, wenn das Tippen kurz pausiert
$hintTimer = New-Object Windows.Threading.DispatcherTimer -Property @{ Interval = [timespan]::FromMilliseconds(300) }
$hintTimer.Add_Tick({ $hintTimer.Stop(); Update-TargetHint })
$TargetBox.Add_TextChanged({ $hintTimer.Stop(); $hintTimer.Start() })
Update-TargetHint

# Ein unerwarteter Fehler soll das Fenster nicht beenden, sondern im Protokoll stehen.
$script:lastFailure = ''
$window.Dispatcher.Add_UnhandledException({
        $_.Handled = $true
        $text = $_.Exception.GetBaseException().Message
        if ($text -ne $script:lastFailure) { $script:lastFailure = $text; Write-Log "FEHLER: $text" }
    })

function Update-Buttons {
    $locked = $script:mode -in 'scan', 'import'
    $ready = -not $locked -and $script:devices.Count -gt 0
    $Options.IsEnabled = -not $locked
    $Photos.IsHitTestVisible = -not $locked
    $CancelButton.IsEnabled = $locked -and -not $script:state.Cancel
    $PreviewButton.IsEnabled = $ready
    $AllButton.IsEnabled = $NoneButton.IsEnabled = $ready -and $script:hasPreview -and $grid.Count -gt 0
    $EmptyHint.Text = if ($script:hasPreview) { 'Hier ist alles erledigt.' } else { 'Hier erscheinen deine Fotos, sobald du die Vorschau lädst.' }
    $EmptyHint.Visibility = if ($grid.Count) { 'Collapsed' } else { 'Visible' }
    if ($script:hasPreview) {
        $StartButton.Content = "$($grid.CheckedCount) ausgewählte importieren"
        $StartButton.IsEnabled = $ready -and $grid.CheckedCount -gt 0
    }
    else {
        $StartButton.Content = 'Alles importieren'
        $StartButton.IsEnabled = $ready
    }
}

function Clear-Preview {
    Close-Viewer
    $script:hasPreview = $false
    $grid.SetTiles(@())
    if ($script:mode -eq 'thumbs') { $script:state.Cancel = $true }
    Update-Buttons
}

function Get-Devices {
    if ($SourceFolder -and (Test-Path -LiteralPath $SourceFolder)) { [pscustomobject]@{ Name = "Testordner: $SourceFolder"; Path = $SourceFolder } }
    Get-PhoneDevice
}

function Update-Devices([switch]$Auto) {
    # -Auto: regelmäßiges Nachsehen. Nur handeln, wenn sich die Liste wirklich geändert hat.
    $before = @($script:devices | ForEach-Object Path)
    $selected = if ($DeviceBox.SelectedIndex -ge 0) { $before[$DeviceBox.SelectedIndex] }
    $script:devices = @(Get-Devices)
    $paths = @($script:devices | ForEach-Object Path)
    if ($Auto -and ($paths -join '|') -eq ($before -join '|')) { return }

    $added = @($paths | Where-Object { $_ -notin $before })
    $keepPreview = $Auto -and $script:hasPreview -and $selected -in $paths
    $choice = if ($Auto -and $added -and -not $keepPreview) { $added[0] } elseif ($selected -in $paths) { $selected } else { $paths | Select-Object -First 1 }
    $DeviceBox.Items.Clear()
    foreach ($device in $script:devices) { $null = $DeviceBox.Items.Add($device.Name) }
    $DeviceBox.SelectedIndex = [Array]::IndexOf($paths, $choice)
    if ($keepPreview) { Update-Buttons; return }

    Clear-Preview
    # Nach dem Abstecken die alte Verbindung schließen, sonst kann das neue Anstecken länger dauern.
    if ($Auto -and $selected -and $selected -notin $paths) { Invoke-WhenFree { Start-Step 'release' $releaseStep @() } }
    if (-not $paths) {
        $StatusText.Text = 'Kein Gerät gefunden.'
        if ($Auto) { $stage.SetScene('attentive', 'idle', "Gerät abgesteckt, bis bald!`nSobald es wieder da ist, melde ich mich.") }
        else { $stage.SetScene('thoughtful', 'tilt', "Ich sehe noch kein Handy. Steck es an und entsperre es.`niPhone: `"Vertrauen`" antippen.`nAndroid: USB auf `"Dateiübertragung`" stellen.") }
    }
    else {
        $StatusText.Text = "$($script:devices[$DeviceBox.SelectedIndex].Name) erkannt."
        if ($Auto -and $added) { $stage.SetScene('happy', 'nod', "Da ist ja dein Gerät!`nIch schaue kurz nach, ob es entsperrt ist ...") }
        Start-ReadyCheck $(if ($Auto -and $added) { 'neu' } else { 'start' })
    }
}

# Windows meldet das Entsperren nicht. Deshalb jede Sekunde im Hintergrund nachsehen, bis das Gerät Ordner zeigt.
$readySpace = [runspacefactory]::CreateRunspace()
$readySpace.ApartmentState = 'STA'
$readySpace.ThreadOptions = 'ReuseThread'
$readySpace.Open()
$script:readyProbe = $null
$script:readyReason = 'start'       # start, neu (gerade angesteckt), gesperrt
$readyTimer = New-Object Windows.Threading.DispatcherTimer -Property @{ Interval = [timespan]::FromMilliseconds(200) }

function Start-ReadyCheck([string]$Reason) {
    $script:readyReason = $Reason
    $script:readyNext = Get-Date
    $readyTimer.Start()
}

function Show-Locked {
    if ($script:readyReason -eq 'gesperrt') { return }
    $script:readyReason = 'gesperrt'
    if ($script:devices[$DeviceBox.SelectedIndex].IsApple -eq $false) {
        $StatusText.Text = 'Gerät ist angeschlossen, gibt aber noch keine Fotos frei.'
        $stage.SetScene('thoughtful', 'tilt', "Da ist ja dein Gerät! Bitte entsperre es und stelle USB auf `"Dateiübertragung`". Das geht in den Benachrichtigungen.")
        return
    }
    $StatusText.Text = 'Gerät ist angeschlossen, aber noch gesperrt.'
    $stage.SetScene('thoughtful', 'tilt', "Da ist ja dein Gerät! Bitte entsperre es und tippe auf `"Vertrauen`", falls es fragt.")
}

$readyTimer.Add_Tick({
        $path = if ($DeviceBox.SelectedIndex -ge 0) { $script:devices[$DeviceBox.SelectedIndex].Path }
        if ($script:readyProbe) {
            if (-not $script:readyProbe.Async.IsCompleted) {
                # Ein gesperrtes iPhone lässt sich mit der Antwort oft Zeit.
                if ($script:mode -eq 'idle' -and $script:readyProbe.Path -eq $path -and ((Get-Date) - $script:readyProbe.Since).TotalSeconds -gt 1.5) { Show-Locked }
                return
            }
            $probe = $script:readyProbe
            $script:readyProbe = $null
            $ready = try { [bool]@($probe.Shell.EndInvoke($probe.Async))[-1] } catch { $false }
            $probe.Shell.Dispose()
            $script:readyNext = (Get-Date).AddSeconds(1)
            if ($script:mode -ne 'idle' -or $probe.Path -ne $path) { return }
            if (-not $ready) { Show-Locked; return }
            $readyTimer.Stop()
            $StatusText.Text = 'Bereit.'
            $question = 'Vorschau ansehen oder gleich alles importieren?'
            switch ($script:readyReason) {
                'gesperrt' { $stage.SetScene('happy', 'nod', "Danke, jetzt sehe ich deine Fotos!`n$question") }
                'neu' { $stage.SetScene('happy', 'nod', "Da ist ja dein Gerät!`n$question") }
                default { $stage.SetScene('wave', 'wave', "Hallo! Ich bin Cosmo.`n$question") }
            }
            return
        }
        if (-not $path -or $script:hasPreview) { $readyTimer.Stop(); return }
        if ($script:mode -ne 'idle' -or (Get-Date) -lt $script:readyNext) { return }
        $shell = [powershell]::Create()
        $shell.Runspace = $readySpace
        $null = $shell.AddScript('param($Core, $Path) Import-Module $Core; Test-DeviceReady $Path').AddArgument($corePath).AddArgument($path)
        $script:readyProbe = @{ Shell = $shell; Path = $path; Since = Get-Date; Async = $shell.BeginInvoke() }
    })

# Die Geräteliste kostet nur wenige Millisekunden, deshalb ständig nachsehen.
$script:applePlugged = $false
$deviceTimer = New-Object Windows.Threading.DispatcherTimer -Property @{ Interval = [timespan]::FromMilliseconds(300) }
$deviceTimer.Add_Tick({
        if ($script:mode -in 'scan', 'import') { return }     # danach weiter
        Update-Devices -Auto
        # Am USB-Anschluss ist das iPhone oft schon zu sehen, bevor Windows es fertig eingerichtet hat.
        $plugged = $script:devices.Count -eq 0 -and [PhotoImport.DeviceList]::ApplePlugged()
        if ($plugged -and -not $script:applePlugged) {
            $StatusText.Text = 'iPhone angesteckt, Windows richtet es gerade ein ...'
            $stage.SetScene('happy', 'nod', "Oh, ein iPhone! Einen Moment noch,`nWindows macht es gerade startklar.")
        }
        $script:applePlugged = $plugged
    })

# ---------- Große Ansicht ----------

$viewFolder = Join-Path ([IO.Path]::GetTempPath()) "PhotoImport-Ansicht-$PID"
# Reste, falls das Programm einmal hart beendet wurde
Get-ChildItem ([IO.Path]::GetTempPath()) -Directory -Filter 'PhotoImport-Ansicht-*' -ErrorAction SilentlyContinue |
    Where-Object LastWriteTime -lt (Get-Date).AddDays(-1) | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
$viewWanted = New-Object 'Collections.Concurrent.ConcurrentStack[int]'
$viewHovered = New-Object 'Collections.Concurrent.ConcurrentStack[int]'
$script:hovered = $null       # Kachel unter der Maus beim letzten Nachsehen
$script:prepared = $null      # Kachel, die deshalb schon geladen wird
$script:viewTile = $null      # gezeigte Kachel, $null = geschlossen
$script:viewPath = $null      # lokale Kopie, sobald geladen
$script:viewPlaying = $false
$script:viewFailedAt = $null

function Show-ViewHint([string]$Text) {
    $ViewHint.Text = $Text
    $ViewHintBox.Visibility = if ($Text) { 'Visible' } else { 'Collapsed' }
}

function Stop-ViewVideo {
    $ViewVideo.Stop()
    $ViewVideo.Close()
    $ViewVideo.Source = $null
    $script:viewPlaying = $false
    $script:viewFailedAt = $null
}

function Open-Viewer($Tile) {
    if ($script:mode -ne 'thumbs') { return }
    Stop-ViewVideo
    $script:viewTile = $Tile
    $script:viewPath = $null
    $date = if ($Tile.Date) { $Tile.Date.ToString('dddd, d. MMMM yyyy, HH:mm', [Globalization.CultureInfo]'de-DE') } else { 'ohne Datum' }
    $ViewTitle.Text = "$($Tile.Name)   ·   $date"
    $ViewCheck.IsChecked = $Tile.IsChecked
    $ViewImage.Source = $Tile.Image      # kleines Bild, bis das große da ist
    $ViewImage.Visibility = 'Visible'
    $ViewPlayer.Visibility = if ($Tile.IsVideo) { 'Visible' } else { 'Collapsed' }
    $ViewPlayer.IsEnabled = $ViewOpen.IsEnabled = $false
    $ViewBack.IsEnabled = [bool]$grid.Neighbour($Tile, -1)
    $ViewNext.IsEnabled = [bool]$grid.Neighbour($Tile, 1)
    $ViewTime.Text = ''
    $ViewSeek.Value = 0
    Show-ViewHint 'Wird geladen ...'
    $Viewer.Visibility = 'Visible'
    $Main.IsEnabled = $false
    $stage.Visibility = 'Hidden'         # Cosmo pausiert
    $null = $Viewer.Focus()
    $viewWanted.Push($Tile.Id)
    $timer.Interval = [timespan]::FromMilliseconds(25)
    $viewTimer.Start()
}

function Close-Viewer {
    if (-not $script:viewTile) { return }
    $viewTimer.Stop()
    Stop-ViewVideo
    $viewWanted.Clear()
    $timer.Interval = [timespan]::FromMilliseconds(100)
    $script:viewTile = $null
    $ViewImage.Source = $null
    $Viewer.Visibility = 'Collapsed'
    $Main.IsEnabled = $true
    $stage.Visibility = 'Visible'
}

function Move-Viewer([int]$Step) {
    $tile = $grid.Neighbour($script:viewTile, $Step)
    if ($tile) { Open-Viewer $tile }
}

function Set-ViewPlaying([bool]$Play) {
    if (-not $ViewPlayer.IsEnabled) { return }
    if ($Play) { $ViewVideo.Play() } else { $ViewVideo.Pause() }
    $script:viewPlaying = $Play
    $ViewPlay.Content = if ($Play) { 'Pause' } else { 'Abspielen' }
}

function Receive-View($View) {
    # Der Hintergrund-Thread hat eine Datei bereitgestellt.
    if (-not $script:viewTile -or $View.Id -ne $script:viewTile.Id) { return }
    if ($View.Error) { Show-ViewHint "Das Gerät hat diese Datei nicht herausgegeben: $($View.Error)"; return }
    $script:viewPath = $View.Path
    $ViewOpen.IsEnabled = $true
    if ($script:viewTile.IsVideo) {
        $ViewVideo.LayoutTransform = New-Object Windows.Media.RotateTransform $View.Rotation
        $ViewVideo.Source = New-Object Uri $View.Path
        $ViewVideo.Play()
    }
    elseif ($View.Picture) { $ViewImage.Source = $View.Picture; Show-ViewHint '' }
    else { Show-ViewHint 'Windows kann dieses Format hier nicht anzeigen. "Mit Windows öffnen" versucht es mit einem anderen Programm.' }
}

$viewTimer = New-Object Windows.Threading.DispatcherTimer -Property @{ Interval = [timespan]::FromMilliseconds(150) }
$viewTimer.Add_Tick({
        if (-not $script:viewPath) {
            $progress = $script:state.ViewProgress
            if ($progress.Id -eq $script:viewTile.Id -and $progress.Size -gt 20MB) {
                Show-ViewHint "Wird geladen ... $([Math]::Min(99, [int][Math]::Floor(100 * $progress.BytesDone / $progress.Size))) %"
            }
        }
        elseif ($ViewPlayer.IsEnabled) {
            $script:viewSeeking = $true
            $ViewSeek.Value = $ViewVideo.Position.TotalSeconds
            $script:viewSeeking = $false
            $ViewTime.Text = '{0:m\:ss} / {1:m\:ss}' -f $ViewVideo.Position, [timespan]::FromSeconds($ViewSeek.Maximum)
        }
        # Manche iPhone-Videos melden einen Fehler und spielen trotzdem. Deshalb kurz abwarten.
        elseif ($script:viewFailedAt -and ((Get-Date) - $script:viewFailedAt).TotalSeconds -gt 2) {
            $script:viewFailedAt = $null
            Show-ViewHint 'Windows kann dieses Video hier nicht abspielen. "Mit Windows öffnen" versucht es mit einem anderen Programm.'
        }
    })
$ViewVideo.Add_MediaFailed({ $script:viewFailedAt = Get-Date })
$ViewVideo.Add_MediaOpened({
        $script:viewFailedAt = $null
        $ViewSeek.Maximum = if ($ViewVideo.NaturalDuration.HasTimeSpan) { $ViewVideo.NaturalDuration.TimeSpan.TotalSeconds } else { 0 }
        $ViewImage.Visibility = 'Collapsed'
        Show-ViewHint ''
        $ViewPlayer.IsEnabled = $true
        Set-ViewPlaying $true
    })
$ViewVideo.Add_MediaEnded({ Set-ViewPlaying $false; $ViewVideo.Position = [timespan]::Zero })
$ViewSeek.Add_ValueChanged({ if (-not $script:viewSeeking) { $ViewVideo.Position = [timespan]::FromSeconds($ViewSeek.Value) } })
$ViewPlay.Add_Click({ Set-ViewPlaying (-not $script:viewPlaying) })
$ViewClose.Add_Click({ Close-Viewer })
$ViewBack.Add_Click({ Move-Viewer -1 })
$ViewNext.Add_Click({ Move-Viewer 1 })
$ViewCheck.Add_Click({ $script:viewTile.IsChecked = [bool]$ViewCheck.IsChecked })
$ViewOpen.Add_Click({
        Set-ViewPlaying $false
        try { Invoke-Item -LiteralPath $script:viewPath } catch { Show-Warning "Die Datei ließ sich nicht öffnen: $($_.Exception.Message)" }
    })
$grid.Add_OpenRequested({ Open-Viewer $args[0] })
$window.Add_PreviewKeyDown({
        if (-not $script:viewTile) { return }
        $_.Handled = $true
        switch ($_.Key) {
            'Escape' { Close-Viewer }
            'Left' { Move-Viewer -1 }
            'Right' { Move-Viewer 1 }
            'Space' {
                if ($script:viewTile.IsVideo) { Set-ViewPlaying (-not $script:viewPlaying) }
                else { $ViewCheck.IsChecked = $script:viewTile.IsChecked = -not $script:viewTile.IsChecked }
            }
            default { $_.Handled = $false }
        }
    })

function Show-Preview($Items) {
    $tiles = foreach ($item in $Items) {
        New-Object PhotoImport.Tile -Property @{
            Id = $item.Id; Date = $item.Date; Name = $item.Name; IsVideo = $item.Kind -ne 'Foto'
            Badge = if ($item.Kind -ne 'Foto') { $item.Kind } elseif ($item.Edited) { 'bearbeitet' } else { '' }
            Tip = "$($item.Name)`n$($item.Kind)$(if ($item.Edited) { ', bearbeitet' }), $([Math]::Round($item.Size / 1MB, 1)) MB"
        }
    }
    $script:hasPreview = $true
    $grid.SetTiles([PhotoImport.Tile[]]@($tiles))
}

# ---------- Arbeitsschritte im Hintergrund ----------
# Ein dauerhafter Thread: Die Verbindung zum Gerät bleibt für Vorschau und Import offen.

$runspace = [runspacefactory]::CreateRunspace()
$runspace.ApartmentState = 'STA'
$runspace.ThreadOptions = 'ReuseThread'
$runspace.Open()

$scanStep = {
    param($State, $Core, $Search)
    Import-Module $Core
    if ($global:entries) { $global:entries[0].Source.Dispose() }
    $global:entries = $null
    $global:entries = @(Find-ImportEntry @Search -Exact -State $State)
    $global:entryById = @{}
    foreach ($entry in $global:entries) { $global:entryById[$entry.Id] = $entry }
    $State.Items = @($global:entries | Select-Object Id, Name, Date, Size, Kind, Edited)
}
$thumbStep = {
    # Läuft, solange die Vorschau offen ist: große Ansicht, ihre Nachbarn, sichtbare Bilder, deren Drehung, dann der Rest.
    param($State, $ViewFolder)
    $loaded = @{}
    $turn = New-Object Collections.Stack
    $position = 0
    $id = 0
    $place = @{}
    for ($i = 0; $i -lt $global:entries.Count; $i++) { $place[$global:entries[$i].Id] = $i }
    $views = @{}                                  # fertig aufbereitete Fotos: das gezeigte und seine Nachbarn
    $ahead = New-Object Collections.Queue
    $quiet = @{ BytesDone = [long]0 }
    $getView = {
        param($Id, $Progress)
        $entry = $global:entryById[$Id]
        $view = [pscustomobject]@{ Id = $Id; Path = $null; Picture = $null; Rotation = 0; Error = $null }
        try {
            $view.Path = Get-EntryView $entry $ViewFolder $Progress
            if ($entry.Kind -ne 'Foto') { $view.Rotation = [PhotoImport.LocalFile]::GetVideoRotation($view.Path) }
            else {
                # HEIC dreht Windows beim Laden selbst.
                $turned = if ($entry.Name -match '\.hei[cf]$') { 0 } else { [PhotoImport.LocalFile]::GetPhotoRotation($view.Path) }
                try { $view.Picture = [PhotoImport.Pictures]::Load($view.Path, $turned) } catch { }
            }
        }
        catch { $view.Error = $_.Exception.GetBaseException().Message }
        $view
    }
    while (-not $State.Cancel) {
        if ($State.ViewWanted.TryPop([ref]$id)) {
            $State.ViewWanted.Clear()      # nur der letzte Wunsch zählt
            $view = $views[$id]
            if (-not $view -or -not (Test-Path -LiteralPath $view.Path)) {
                $State.ViewProgress.Size = $global:entryById[$id].Size
                $State.ViewProgress.Id = $id
                $view = & $getView $id $State.ViewProgress
            }
            $State.Viewed.Enqueue($view)
            # Nachbarn vorbereiten, damit das Blättern sofort geht. Nur Fotos, Videos sind zu groß dafür.
            $keep = @{}
            if (-not $view.Error -and $view.Picture) { $keep[$id] = $view }
            $ahead.Clear()
            foreach ($step in 1, -1, 2) {
                $at = $place[$id] + $step
                if ($at -lt 0 -or $at -ge $global:entries.Count -or $global:entries[$at].Kind -ne 'Foto') { continue }
                $near = $global:entries[$at].Id
                if ($views[$near]) { $keep[$near] = $views[$near] } else { $ahead.Enqueue($near) }
            }
            $views = $keep
            continue
        }
        $hover = $State.ViewHovered.TryPop([ref]$id)
        if ($hover -or $ahead.Count) {
            $near = if ($hover) { $id } else { $ahead.Dequeue() }
            if ($views[$near]) { continue }
            if ($views.Count -ge 6) { $views = @{} }       # je Bild etwa 20 MB
            $view = & $getView $near $quiet
            if (-not $view.Error -and $view.Picture) { $views[$near] = $view }
            continue
        }
        $visible = $State.Wanted.TryPop([ref]$id)
        if (-not $visible) {
            if ($turn.Count) {
                # Die Drehung steht in der Datei. Sie bleibt für die große Ansicht liegen, die dann nicht mehr warten muss.
                $picture = $turn.Pop()
                $picture.Rotation = Get-EntryRotation $global:entryById[$picture.Id] $ViewFolder
                if ($picture.Rotation) { $State.Thumbnails.Enqueue($picture) }
                continue
            }
            while ($position -lt $global:entries.Count -and $loaded[$global:entries[$position].Id]) { $position++ }
            if ($position -ge $global:entries.Count) { Start-Sleep -Milliseconds 30; continue }
            $id = $global:entries[$position].Id
        }
        $picture = $loaded[$id]
        if (-not $picture) {
            $picture = Get-EntryThumbnail $global:entryById[$id]
            $loaded[$id] = if ($picture) { $picture } else { $true }
            if ($picture) { $State.Thumbnails.Enqueue($picture) }
        }
        if ($visible -and $picture -isnot [bool] -and $picture) { $turn.Push($picture) }
    }
}
$releaseStep = {
    if ($global:entries) { $global:entries[0].Source.Dispose() }
    $global:entries = $null
}
$importStep = {
    param($State, $Ids, $Target, $Months)
    Import-Entry @($Ids | ForEach-Object { $global:entryById[$_] }) $Target ([datetime]::MinValue) $Months $State
}
$directStep = {
    param($State, $Core, $Search, $Months)
    Import-Module $Core
    Invoke-PhotoImport @Search -MonthFolders $Months -State $State
}

function Start-Step([string]$Mode, [scriptblock]$Script, [object[]]$Arguments) {
    $script:mode = $Mode
    $script:startedAt = Get-Date
    $script:copyStartedAt = $null
    $script:state = New-ImportState
    $script:state.Wanted = $grid.Wanted
    $script:state.ViewWanted = $viewWanted
    $script:state.ViewHovered = $viewHovered
    $script:worker = [powershell]::Create()
    $script:worker.Runspace = $runspace
    $null = $script:worker.AddScript($Script).AddArgument($script:state)
    foreach ($argument in $Arguments) { $null = $script:worker.AddArgument($argument) }
    $script:async = $script:worker.BeginInvoke()
    $Progress.Value = 0
    $Progress.IsIndeterminate = $Mode -in 'scan', 'import'
    if ($Mode -in 'scan', 'import') { $taskbar.ProgressState = 'Indeterminate' }
    Update-Buttons
    $timer.Start()
}

function Invoke-WhenFree([scriptblock]$Action) {
    # Laufende Vorschaubilder zuerst beenden
    if ($script:mode -eq 'idle') { & $Action } else { $script:state.Cancel = $true; $script:next = $Action }
}

function Get-Options {
    @{
        TargetFolder = (Get-FolderText $TargetBox); StartDate = $DateBox.SelectedDate; EndDate = $EndBox.SelectedDate; IncludeVideos = [bool]$VideoBox.IsChecked
        IncludeLiveVideos = [bool]$LiveBox.IsChecked; OnlyEdited = [bool]$EditedBox.IsChecked
    }
}

function Save-Options {
    $options = Get-Options
    $options.Remove('EndDate')     # ein vergessenes Enddatum würde beim nächsten Mal neue Fotos verschweigen
    if (-not $options.StartDate) { $options.StartDate = $settings.StartDate }
    try { Save-ImportSettings $SettingsPath ($options + @{ MonthFolders = [bool]$MonthBox.IsChecked; OpenFolder = [bool]$OpenBox.IsChecked; ArchiveFolder = (Get-FolderText $ArchiveBox); Theme = [string]$ThemeBox.SelectedItem }) }
    catch { Write-Log "Einstellungen konnten nicht gespeichert werden: $($_.Exception.Message)" }
}

function Get-Search {
    # Prüft die Eingaben, merkt sie sich und liefert die Suchparameter ($null bei Fehler).
    $search = Get-Options
    if (-not $search.TargetFolder -or -not [IO.Path]::IsPathRooted($search.TargetFolder)) { Show-Warning 'Bitte einen vollständigen Zielordner angeben, z. B. E:\Fotos.'; return }
    if (-not $search.StartDate) { Show-Warning 'Bitte ein gültiges Startdatum angeben.'; return }
    if ($search.EndDate -and $search.EndDate -lt $search.StartDate) { Show-Warning 'Das Enddatum liegt vor dem Startdatum.'; return }
    Save-Options
    $search.SourcePath = $script:devices[$DeviceBox.SelectedIndex].Path
    $search
}

function Start-Preview {
    $search = Get-Search
    if (-not $search) { return }
    Clear-Preview
    if (Test-Path -LiteralPath $viewFolder) { Remove-Item -LiteralPath $viewFolder -Recurse -Force -ErrorAction SilentlyContinue }
    Start-Step 'scan' $scanStep @($corePath, $search)
}

function Start-Import {
    $search = Get-Search
    if (-not $search) { return }
    if ($script:hasPreview) {
        $ids = $grid.CheckedIds()
        if ($ids.Count) { Start-Step 'import' $importStep @($ids, $search.TargetFolder, [bool]$MonthBox.IsChecked) }
    }
    else { Start-Step 'import' $directStep @($corePath, $search, [bool]$MonthBox.IsChecked) }
}

function Get-RestText($s) {
    # Tempo und Restzeit, sobald genug kopiert wurde
    if (-not $script:copyStartedAt) { $script:copyStartedAt = Get-Date; return '' }
    $seconds = ((Get-Date) - $script:copyStartedAt).TotalSeconds
    if ($seconds -lt 2 -or $s.BytesDone -lt 1MB) { return '' }
    $speed = $s.BytesDone / $seconds
    $rest = [Math]::Max(0, ($s.BytesTotal - $s.BytesDone) / $speed)
    $time = if ($rest -lt 60) { 'unter 1 Minute' } else { "etwa $([Math]::Ceiling($rest / 60)) Minuten" }
    "   ·   $([Math]::Round($speed / 1MB)) MB/s, noch $time"
}

function Update-Scene {
    $s = $script:state
    $seconds = ((Get-Date) - $script:startedAt).TotalSeconds
    if ($script:mode -eq 'import' -and $s.Total -gt 0) {
        $stage.Progress = if ($s.BytesTotal) { $s.BytesDone / $s.BytesTotal } else { $s.Position / $s.Total }
        $rest = $s.Total - $s.Position
        $text = if ($rest -le 3) { 'Gleich geschafft!' } elseif ($s.Position -gt $s.Total / 2) { "Mehr als die Hälfte!`nNoch $rest." } else { "$($s.Position) von $($s.Total) sind drüben." }
        $stage.SetScene('progress', 'nod', $text)
    }
    elseif ($script:mode -in 'scan', 'import') {
        if ($seconds -gt 10 -and [int][Math]::Floor($seconds / 8) % 2) { $stage.SetScene('rest', 'breathe', "Beim ersten Mal lässt sich das Handy Zeit.`nIch trinke kurz einen Kakao.") }
        else { $stage.SetScene('focus', 'tilt', "Ich schaue mal, was es Neues gibt ...`n$($s.Found) Dateien gesichtet") }
    }
}

function Write-SkipInfo($s) {
    if ($s.LiveSkipped) { Write-Log "$($s.LiveSkipped) kurze Videos von Live Photos ausgelassen" }
    if ($s.OriginalsSkipped) { Write-Log "$($s.OriginalsSkipped) Originale ausgelassen, weil es eine bearbeitete Fassung gibt" }
    if ($s.SkippedFolders) { Write-Log "$($s.SkippedFolders) Monatsordner außerhalb des Zeitraums übersprungen" }
    if ($s.Unreadable) { Write-Log "ACHTUNG: $($s.Unreadable) Dateien gibt das Gerät per USB nicht heraus, sie fehlen im Import. Was hilft, steht in der README." }
}

function Complete-Step {
    $s = $script:state
    $finished = $script:mode
    try { $null = $script:worker.EndInvoke($script:async) } catch { if (-not $s.Error) { $s.Error = $_.Exception.GetBaseException().Message } }
    $script:worker.Dispose()
    $script:worker = $null
    $script:mode = 'idle'
    $timer.Stop()
    $Progress.IsIndeterminate = $false
    if ($finished -in 'scan', 'import') {
        $Progress.Value = 0
        $stage.Progress = -1
        # Ging etwas schief, bleibt das Symbol rot, bis das Fenster wieder vorn ist.
        if (($s.Error -or $s.Failed) -and (-not $window.IsActive -or $window.WindowState -eq 'Minimized')) { $taskbar.ProgressValue = 1; $taskbar.ProgressState = 'Error' }
        else { $taskbar.ProgressState = 'None' }
    }

    if ($script:closing) { $window.Close(); return }
    if ($s.Error) {
        Write-Log "FEHLER: $($s.Error)"
        $StatusText.Text = "Fehler: $($s.Error)"
        $stage.SetScene('comfort', 'breathe', "Ohje, das hat nicht geklappt.`nWas schon kopiert ist, bleibt erhalten.")
        # Womöglich inzwischen gesperrt: melden, sobald das Gerät wieder Ordner zeigt.
        if ($s.Error -like 'Keine Fotos gefunden*') {
            $stage.SetScene('thoughtful', 'tilt', "Ich sehe keine Fotos. Ist dein Gerät gesperrt?`nEntsperre es, dann melde ich mich.")
            Start-ReadyCheck 'gesperrt'
        }
    }
    if ($finished -eq 'scan' -and -not $s.Error) {
        if ($s.Cancel) { $StatusText.Text = 'Abgebrochen.'; $stage.SetScene('attentive', 'idle', 'Alles klar, ich warte.') }
        else {
            Write-SkipInfo $s
            $StatusText.Text = "$($s.Items.Count) neue Dateien gefunden, $($s.AlreadyThere) schon importiert"
            Write-Log $StatusText.Text
            if ($s.Items.Count) {
                Show-Preview $s.Items
                $stage.SetScene('ready', 'nod', "$($s.Items.Count) neue Dateien! Klick auf alles, was hierbleiben soll. Ein Doppelklick zeigt es groß.")
                Start-Step 'thumbs' $thumbStep @($viewFolder)
            }
            else { $stage.SetScene('happy', 'idle', 'Nichts Neues, alles ist schon da!') }
        }
    }
    elseif ($finished -eq 'import') {
        Write-SkipInfo $s
        Update-TargetHint
        $word = if ($s.Error) { 'Fehler' } elseif ($s.Cancel) { 'Abgebrochen' } else { 'Fertig' }
        $StatusText.Text = "${word}: $($s.Imported) importiert, $($s.AlreadyThere) schon vorhanden, $($s.TooOld) zu alt, $(if ($s.TooNew) { "$($s.TooNew) zu neu, " })$($s.Failed) fehlgeschlagen"
        Write-Log $StatusText.Text
        if ($OpenBox.IsChecked -and $s.Imported -and -not $s.Error -and -not $s.Cancel) {
            try { Invoke-Item -LiteralPath (Get-FolderText $TargetBox) } catch { Write-Log "Der Zielordner ließ sich nicht öffnen: $($_.Exception.Message)" }
        }
        if ($s.Error) { }    # Cosmo tröstet schon
        elseif ($s.Cancel) { $stage.SetScene('attentive', 'idle', "Abgebrochen. $($s.Imported) sind schon drüben,`nden Rest holen wir später.") }
        elseif ($s.Failed) { $stage.SetScene('comfort', 'breathe', "$($s.Imported) importiert, aber $($s.Failed) wollten nicht. Details stehen unten.") }
        elseif ($s.Imported) { $stage.SetScene('celebrate', 'party', "Geschafft! $($s.Imported) Dateien sind sicher auf dem PC."); $stage.Party() }
        else { $stage.SetScene('happy', 'idle', 'Nichts Neues, alles ist schon da!') }
        if ($script:hasPreview) {
            $grid.RemoveDone()
            if ($grid.Count -and -not $s.Error) { Start-Step 'thumbs' $thumbStep @($viewFolder) }
        }
    }
    Update-Buttons
    if ($script:next) { $action = $script:next; $script:next = $null; Invoke-WhenFree $action }
}

$timer = New-Object Windows.Threading.DispatcherTimer 'Normal' -Property @{ Interval = [timespan]::FromMilliseconds(100) }
$timer.Add_Tick({
        $s = $script:state
        $done = $script:async.IsCompleted    # zuerst lesen, damit keine letzte Meldung verloren geht
        while ($s.Messages.Count) { Write-Log $s.Messages.Dequeue() }
        for ($i = 0; $i -lt 40 -and $s.Thumbnails.Count; $i++) {
            $picture = $s.Thumbnails.Dequeue()
            $grid.SetImage($picture.Id, $picture.Data, $picture.Rotation)
        }
        while ($s.Handled.Count) { $stage.Toss($grid.MarkDone($s.Handled.Dequeue())) }
        while ($s.Viewed.Count) { Receive-View $s.Viewed.Dequeue() }
        # Ruht die Maus auf einem Foto, schon laden: Der Doppelklick zeigt es dann sofort scharf.
        if ($script:mode -eq 'thumbs' -and -not $script:viewTile) {
            $tile = $grid.Hovered
            if ($tile -and $tile -eq $script:hovered -and -not $tile.IsVideo -and $tile -ne $script:prepared) { $script:prepared = $tile; $viewHovered.Clear(); $viewHovered.Push($tile.Id) }
            $script:hovered = $tile
        }
        if ($script:mode -in 'scan', 'import') {
            $StatusText.Text = if ($s.Cancel) { 'Wird nach der aktuellen Datei beendet ...' }
            elseif ($s.Total) { $s.Status + (Get-RestText $s) } else { $s.Status }
            if ($s.Total -gt 0) {
                $Progress.IsIndeterminate = $false
                $Progress.Value = 100 * $(if ($s.BytesTotal) { $s.BytesDone / $s.BytesTotal } else { $s.Position / $s.Total })
                $taskbar.ProgressValue = $Progress.Value / 100
                $taskbar.ProgressState = 'Normal'
            }
            Update-Scene
        }
        if ($done) { Complete-Step }
    })

# ---------- Bedienung ----------

$RefreshButton.Add_Click({ Invoke-WhenFree { Update-Devices } })
$PreviewButton.Add_Click({ Invoke-WhenFree { Start-Preview } })
$StartButton.Add_Click({ Invoke-WhenFree { Start-Import } })
$CancelButton.Add_Click({ $script:state.Cancel = $true; $CancelButton.IsEnabled = $false })
$AllButton.Add_Click({ $grid.SetAll($true) })
$NoneButton.Add_Click({ $grid.SetAll($false) })
$grid.Add_CheckedChanged({ Update-Buttons })
$ThemeBox.Add_SelectionChanged({ Set-Theme $ThemeBox.SelectedItem; Save-Options })
# Diese Angaben ändern das Suchergebnis, eine geladene Vorschau passt dann nicht mehr.
$resetPreview = { if ($script:hasPreview) { Clear-Preview; $stage.SetScene('attentive', 'idle', 'Einstellung geändert. Lade die Vorschau einfach neu.') } }
$DeviceBox.Add_DropDownClosed({ if ($script:hasPreview -and $script:previewDevice -ne $DeviceBox.SelectedIndex) { & $resetPreview }; if (-not $script:hasPreview -and $script:devices.Count) { Start-ReadyCheck $script:readyReason } })
$DeviceBox.Add_DropDownOpened({ $script:previewDevice = $DeviceBox.SelectedIndex })
$TargetBox.Add_TextChanged($resetPreview)
$DateBox.Add_SelectedDateChanged($resetPreview)
$EndBox.Add_SelectedDateChanged($resetPreview)
$SinceButton.Add_Click({
        $last = if ([IO.Path]::IsPathRooted((Get-FolderText $TargetBox))) { Get-LastImportDate (Get-FolderText $TargetBox) }
        if (-not $last) { $stage.SetScene('thoughtful', 'tilt', "In diesen Ordner habe ich noch nichts importiert.`nBitte wähle ein Startdatum."); return }
        $EndBox.SelectedDate = $null
        $DateBox.SelectedDate = $last.Date
        $stage.SetScene('ready', 'nod', "Weiter ab $($last.ToString('d. MMMM', [Globalization.CultureInfo]'de-DE')). Was von dem Tag schon da ist, lasse ich aus.")
    })
function Select-Archive {
    $handle = (New-Object Windows.Interop.WindowInteropHelper $window).Handle
    $folder = [PhotoImport.FolderPicker]::Show($handle, 'Ordner mit deinen vorhandenen Fotos auswählen', (Get-FolderText $ArchiveBox))
    if ($folder) { $ArchiveBox.Text = $folder; Save-Options }
}
$ArchiveButton.Add_Click({ Select-Archive })
$NewestButton.Add_Click({
        if (-not (Get-FolderText $ArchiveBox)) { Select-Archive }
        $archive = (Get-FolderText $ArchiveBox)
        if (-not $archive) { return }
        if (-not [IO.Path]::IsPathRooted($archive) -or -not (Test-Path -LiteralPath $archive -PathType Container)) { Show-Warning "Den Ordner deiner Sammlung gibt es nicht: $archive"; return }
        [Windows.Input.Mouse]::OverrideCursor = [Windows.Input.Cursors]::Wait
        try { $newest = Get-NewestPhoto $archive }
        catch { Write-Log "FEHLER beim Lesen der Sammlung: $($_.Exception.Message)"; return }
        finally { [Windows.Input.Mouse]::OverrideCursor = $null }
        if (-not $newest) { $stage.SetScene('thoughtful', 'tilt', "In deiner Sammlung finde ich kein Foto mit Aufnahmedatum.`nBitte wähle ein Startdatum."); return }
        $EndBox.SelectedDate = $null
        $DateBox.SelectedDate = $newest.Date.Date
        Save-Options
        Write-Log "Neuestes Foto der Sammlung: $($newest.Path.Substring($archive.Length).TrimStart('\')), aufgenommen am $($newest.Date.ToString('dd.MM.yyyy HH:mm'))"
        $stage.SetScene('ready', 'nod', "Dein neuestes Foto ist vom $($newest.Date.ToString('d. MMMM yyyy', [Globalization.CultureInfo]'de-DE')).`nAb diesem Tag suche ich.")
    })
foreach ($box in $VideoBox, $LiveBox, $EditedBox) { $box.Add_Checked($resetPreview); $box.Add_Unchecked($resetPreview) }
$BrowseButton.Add_Click({
        $handle = (New-Object Windows.Interop.WindowInteropHelper $window).Handle
        $folder = [PhotoImport.FolderPicker]::Show($handle, 'Zielordner auswählen', (Get-FolderText $TargetBox))
        if ($folder) { $TargetBox.Text = $folder }
    })
$clearError = { if ($taskbar.ProgressState -eq 'Error' -and $window.WindowState -ne 'Minimized') { $taskbar.ProgressState = 'None' } }
$window.Add_Activated($clearError)
$window.Add_StateChanged($clearError)
$window.Add_Closing({
        Close-Viewer
        Save-Options
        if ($script:mode -eq 'idle' -or $script:closing) { return }
        # Die angefangene Datei zu Ende lesen, sonst stört das die Verbindung zum iPhone.
        # Danach schließt sich das Fenster von selbst; ein zweiter Klick schließt sofort.
        $_.Cancel = $true
        $script:state.Cancel = $true
        $script:closing = $true
        $StatusText.Text = 'Wird nach der aktuellen Datei geschlossen ...'
    })
$window.Add_ContentRendered({ Update-Devices; $deviceTimer.Start() })
$null = $window.ShowDialog()
Remove-Item -LiteralPath $viewFolder -Recurse -Force -ErrorAction SilentlyContinue
if ($script:mode -eq 'idle') {
    # Verbindung zum Gerät ordentlich schließen
    $shell = [powershell]::Create()
    $shell.Runspace = $runspace
    try { $null = $shell.AddScript($releaseStep).Invoke() } catch { }
}
# Alles ist gespeichert. Ein normales Ende würde noch gut zwei Sekunden auf Hintergrund-Threads warten.
[Diagnostics.Process]::GetCurrentProcess().Kill()
