param([switch]$Smoke, [switch]$Package)
$ErrorActionPreference = 'Stop'
if ($Smoke -and $Package) { throw 'Choose either -Smoke or -Package.' }
Push-Location $PSScriptRoot
try {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
    $compiler = Join-Path $framework 'csc.exe'
    if (-not (Test-Path -LiteralPath $compiler)) { throw 'Install .NET Framework 4.8 on 64-bit Windows to build DailyNotes.' }
    $refs = @('System','System.Core','System.Drawing','System.Windows.Forms','System.Web.Extensions') | ForEach-Object { "/r:$framework/$_.dll" }
    $refs += @('WindowsBase','PresentationCore','PresentationFramework','System.Xaml') | ForEach-Object {
        $path = if ($_ -eq 'System.Xaml') { "$framework/$_.dll" } else { "$framework/WPF/$_.dll" }
        "/r:$path"
    }
    $sources = (Get-ChildItem -LiteralPath src -Filter '*.cs').FullName
    $output = Join-Path $PSScriptRoot 'build'
    New-Item -ItemType Directory -Path $output -Force | Out-Null
    $executable = Join-Path $output 'DailyNotes.exe'
    $target = @('/target:winexe', "/out:$executable")
    if ($Smoke) {
        $sources += (Resolve-Path tests/Smoke.cs).Path
        $target = @('/target:exe', '/main:Smoke', "/out:$output/DailyNotes-smoke.exe")
    }
    & $compiler /nologo /utf8output /codepage:65001 /platform:x64 /optimize+ /win32manifest:app.manifest /win32icon:assets/notes.ico /resource:src/Page.xaml,Page.xaml @target @refs @sources
    if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
    $assetDir = Join-Path $output 'assets'
    New-Item -ItemType Directory -Path $assetDir -Force | Out-Null
    Copy-Item -LiteralPath 'assets/Ubuntu-R.ttf','assets/Ubuntu-Font-Licence.txt' -Destination $assetDir
    if ($Package) {
        $version = [Version][Diagnostics.FileVersionInfo]::GetVersionInfo($executable).FileVersion
        $dist = Join-Path $PSScriptRoot 'dist'
        New-Item -ItemType Directory -Path $dist -Force | Out-Null
        $archive = Join-Path $dist ("DailyNotes-{0}-windows-x64.zip" -f $version.ToString(3))
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $temp = Join-Path $dist ([Guid]::NewGuid().ToString('N') + '.tmp')
        try {
            $zip = [IO.Compression.ZipFile]::Open($temp, 'Create')
            try {
                foreach ($entry in @('DailyNotes.exe','assets/Ubuntu-R.ttf','assets/Ubuntu-Font-Licence.txt','README.md')) {
                    $source = if ($entry -eq 'README.md') { Join-Path $PSScriptRoot $entry } else { Join-Path $output $entry }
                    [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $source, $entry) | Out-Null
                }
            } finally { $zip.Dispose() }
            Copy-Item -LiteralPath $temp -Destination $archive -Force
        } finally { if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp } }
        Write-Output $archive
    }
} finally { Pop-Location }
