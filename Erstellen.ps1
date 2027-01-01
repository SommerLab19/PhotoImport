# Baut PhotoImport.exe neu. Nötig nach Änderungen an einer .cs- oder .xaml-Datei (die Tests melden, wenn es fehlt).
# -Zip: zusätzlich das Paket zum Weitergeben in dist\ packen. Vorher hier die Version erhöhen.
# -Stand: nur den Fingerabdruck der Quellen ausgeben. Er steht auch in PhotoImport.exe.
param([switch]$Zip, [switch]$Stand)
$version = '1.3.0'
$ErrorActionPreference = 'Stop'
$sources = 'Start', 'Window', 'Preview', 'Ui', 'Core', 'Native' | ForEach-Object { Join-Path $PSScriptRoot "PhotoImport.$_.cs" }
$xaml = 'PhotoImport.xaml', 'PhotoImport.Plain.xaml' | ForEach-Object { Join-Path $PSScriptRoot $_ }
$print = ($sources + $xaml | ForEach-Object { (Get-FileHash -LiteralPath $_).Hash.Substring(0, 8) }) -join '-'
if ($Stand) { return $print }

$gac = "$env:WINDIR\Microsoft.NET\assembly\GAC_MSIL"
$dlls = foreach ($name in 'PresentationFramework', 'WindowsBase', 'System.Xaml') {
    (Get-ChildItem "$gac\$name" -Recurse -Filter "$name.dll" | Select-Object -First 1).FullName
}
$dlls += (Get-ChildItem "$env:WINDIR\Microsoft.NET\assembly\GAC_64\PresentationCore" -Recurse -Filter PresentationCore.dll | Select-Object -First 1).FullName
$stamp = Join-Path ([IO.Path]::GetTempPath()) "PhotoImport-Stand-$PID.cs"
Set-Content -LiteralPath $stamp -Encoding UTF8 "[assembly: System.Reflection.AssemblyTitle(`"PhotoImport by Cosmo`")] [assembly: System.Reflection.AssemblyProduct(`"PhotoImport by Cosmo`")] [assembly: System.Reflection.AssemblyCopyright(`"© 2026 SommerLab19, MIT-Lizenz`")] [assembly: System.Reflection.AssemblyFileVersion(`"$version`")] [assembly: System.Reflection.AssemblyVersion(`"$version`")] [assembly: System.Reflection.AssemblyInformationalVersion(`"$print`")]"
try {
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ `
        "/win32icon:$(Join-Path $PSScriptRoot 'assets\cosmo\cosmo.ico')" "/out:$(Join-Path $PSScriptRoot 'PhotoImport.exe')" `
        ($xaml | ForEach-Object { "/resource:$_,$(Split-Path $_ -Leaf)" }) ($dlls | ForEach-Object { "/reference:$_" }) $stamp $sources
    if ($LASTEXITCODE) { throw 'Übersetzen fehlgeschlagen.' }
}
finally { Remove-Item -LiteralPath $stamp }
'PhotoImport.exe erstellt'
if ($Zip) {
    $dist = Join-Path $PSScriptRoot 'dist'
    $null = New-Item -ItemType Directory -Force -Path $dist
    $package = Join-Path $dist "PhotoImport-$version.zip"
    # Einzeln aufgezählt, damit nie eigene Einstellungen mitkommen
    $files = 'PhotoImport.exe', 'README.md', 'README.en.md', 'CHANGELOG.md', 'LICENSE', 'assets', 'docs'
    Compress-Archive -Path ($files | ForEach-Object { Join-Path $PSScriptRoot $_ }) -DestinationPath $package -Force
    "Paket: $package"
}