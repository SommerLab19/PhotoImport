# Kurze Namen für die Tests: ruft die übersetzten Klassen des Programms auf.
function New-ImportState { New-Object PhotoImport.ImportState }
function Get-CaptureDate([string]$Path) { [PhotoImport.CaptureDate]::Read($Path) }
function Test-DeviceReady([string]$Path) { [PhotoImport.PhoneDevice]::IsReady($Path) }
function Get-LastImportDate([string]$TargetFolder) { [PhotoImport.ImportLog]::LastImport($TargetFolder) }
function Get-NewestPhoto([string]$Folder) { [PhotoImport.NewestPhoto]::Find($Folder) }
function Get-EntryThumbnail($Entry) { [PhotoImport.PreviewFiles]::GetThumbnail($Entry) }
function Get-EntryView($Entry, [string]$Folder, $Progress) { [PhotoImport.PreviewFiles]::GetFile($Entry, $Folder, $Progress) }
function Get-SettingsPath([string]$AppFolder, [string]$DataFolder) { [PhotoImport.ImportSettings]::GetPath($AppFolder, $DataFolder) }
function Read-ImportSettings([string]$Path) { [PhotoImport.ImportSettings]::Read($Path) }
function Save-ImportSettings([string]$Path, [hashtable]$Settings) { (New-Object PhotoImport.ImportSettings -Property $Settings).Save($Path) }

function New-Search {
    param([string]$SourcePath, [string]$TargetFolder, [datetime]$StartDate, $EndDate, [bool]$IncludeVideos = $true, [bool]$IncludeLiveVideos, [string]$Edits = 'Both')
    $search = New-Object PhotoImport.Search -Property @{ SourcePath = $SourcePath; TargetFolder = $TargetFolder; StartDate = $StartDate
        IncludeVideos = $IncludeVideos; IncludeLiveVideos = $IncludeLiveVideos; Edits = $Edits }
    if ($EndDate) { $search.EndDate = [datetime]$EndDate }
    $search
}
function Find-ImportEntry {
    param([string]$SourcePath, [string]$TargetFolder, [datetime]$StartDate, $EndDate, [switch]$Exact, $State, [string]$Edits = 'Both')
    try { [PhotoImport.Importer]::Find((New-Search $SourcePath $TargetFolder $StartDate $EndDate -Edits $Edits), $Exact, $State) }
    catch { throw $_.Exception.GetBaseException().Message }
}
function Import-Entry([object[]]$Entries, [string]$TargetFolder, [datetime]$StartDate, [bool]$MonthFolders, $State) {
    try { [PhotoImport.Importer]::Import([PhotoImport.MediaEntry[]]$Entries, $TargetFolder, $StartDate, $null, $MonthFolders, $State) }
    catch { throw $_.Exception.GetBaseException().Message }
}
function Invoke-PhotoImport {
    param([string]$SourcePath, [string]$TargetFolder, [datetime]$StartDate, $EndDate, [bool]$IncludeVideos = $true, [bool]$IncludeLiveVideos, [string]$Edits = 'Both', [bool]$MonthFolders = $true, $State)
    [PhotoImport.Importer]::Run((New-Search $SourcePath $TargetFolder $StartDate $EndDate $IncludeVideos $IncludeLiveVideos $Edits), $MonthFolders, $State)
}
