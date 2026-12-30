# Baut PhotoImport.exe neu. Nötig nach Änderungen an einer .cs-Datei (die Tests melden, wenn es fehlt).
# -Zip: zusätzlich das Paket zum Weitergeben in dist\ packen. Vorher hier die Version erhöhen.
param([switch]$Zip)
$version = '1.0.1'
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'PhotoImport.Core.psm1') -Force
$gac = "$env:WINDIR\Microsoft.NET\assembly\GAC_MSIL"
$dlls = foreach ($name in 'System.Management.Automation', 'PresentationFramework', 'WindowsBase', 'System.Xaml') {
    (Get-ChildItem "$gac\$name" -Recurse -Filter "$name.dll" | Select-Object -First 1).FullName
}
$dlls += (Get-ChildItem "$env:WINDIR\Microsoft.NET\assembly\GAC_64\PresentationCore" -Recurse -Filter PresentationCore.dll | Select-Object -First 1).FullName
$stamp = Join-Path ([IO.Path]::GetTempPath()) "PhotoImport-Stand-$PID.cs"
Set-Content -LiteralPath $stamp -Encoding UTF8 "[assembly: System.Reflection.AssemblyTitle(`"PhotoImport by Cosmo`")] [assembly: System.Reflection.AssemblyProduct(`"PhotoImport by Cosmo`")] [assembly: System.Reflection.AssemblyCopyright(`"© 2026 SommerLab19, MIT-Lizenz`")] [assembly: System.Reflection.AssemblyFileVersion(`"$version`")] [assembly: System.Reflection.AssemblyVersion(`"$version`")] [assembly: System.Reflection.AssemblyInformationalVersion(`"$(Get-SourceStamp $PSScriptRoot)`")]"
try {
    $sources = 'PhotoImport.Start.cs', 'PhotoImport.Ui.cs', 'PhotoImport.Native.cs' | ForEach-Object { Join-Path $PSScriptRoot $_ }
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ `
        "/win32icon:$(Join-Path $PSScriptRoot 'assets\cosmo\cosmo.ico')" "/out:$(Join-Path $PSScriptRoot 'PhotoImport.exe')" `
        ($dlls | ForEach-Object { "/reference:$_" }) $stamp $sources
    if ($LASTEXITCODE) { throw 'Übersetzen fehlgeschlagen.' }
}
finally { Remove-Item -LiteralPath $stamp }
'PhotoImport.exe erstellt'
if ($Zip) {
    $dist = Join-Path $PSScriptRoot 'dist'
    $null = New-Item -ItemType Directory -Force -Path $dist
    $package = Join-Path $dist "PhotoImport-$version.zip"
    # Einzeln aufgezählt, damit nie eigene Einstellungen mitkommen
    $files = 'PhotoImport.exe', 'PhotoImport.ps1', 'PhotoImport.Core.psm1', 'PhotoImport.xaml', 'README.md', 'CHANGELOG.md', 'LICENSE', 'assets', 'docs'
    Compress-Archive -Path ($files | ForEach-Object { Join-Path $PSScriptRoot $_ }) -DestinationPath $package -Force
    "Paket: $package"
}