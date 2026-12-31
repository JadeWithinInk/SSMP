param([string] $PluginPath)

$ErrorActionPreference = 'Stop'
$uploader = Join-Path $PSScriptRoot 'upload-github.ps1'
$temp = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).Path
$root = Join-Path $temp ("ssmp-zip-test-" + [guid]::NewGuid().ToString('N'))
$stagePath = Join-Path $root 'stage'
$outputPath = Join-Path $root 'out'
. $uploader -StageDir $stagePath -OutDir $outputPath -DryRun

try {
    $files = @(
        'INSTALL.bat', 'INSTALL.txt', 'install.ps1', 'UPDATE.bat', 'update.ps1', 'LICENSE',
        'EXPORT-COMBAT-LOGS.bat', 'export-combat-logs.ps1', 'LICENSE-BouncyCastle.md',
        "$LoaderFolder/winhttp.dll", "$LoaderFolder/doorstop_config.ini", "$LoaderFolder/.doorstop_version",
        "$LoaderFolder/BepInEx/core/BepInEx.Preloader.dll", 'SSMP/SSMP.dll', 'SSMP/BouncyCastle.Cryptography.dll'
    )
    foreach ($name in $files + 'README.md') {
        $path = Join-Path $stagePath $name
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
        [IO.File]::WriteAllText($path, $name)
    }
    $dll = Join-Path $stagePath 'SSMP/SSMP.dll'
    $version = '0.5.28'
    if ($PluginPath) {
        Copy-Item -LiteralPath $PluginPath -Destination $dll -Force
        $version = [Diagnostics.FileVersionInfo]::GetVersionInfo($dll).ProductVersion.Split('+')[0] -replace '\.\d+$', ''
    }
    @{ version = $version; files = $files } | ConvertTo-Json |
        Set-Content -LiteralPath (Join-Path $stagePath 'package.json') -Encoding UTF8
    $sample = @{ Version = $version; DllHash = Get-FileSha256 $dll }
    $first = New-ReleaseZip $sample
    foreach ($file in (Get-ChildItem -LiteralPath $stagePath -File -Force -Recurse)) {
        $file.LastWriteTimeUtc = [datetime]'2010-01-02T03:04:06Z'
    }
    $second = New-ReleaseZip $sample
    if ($first.Hash -ne $second.Hash) { throw 'File timestamps changed the ZIP hash.' }
    $expected = [string[]]$files.Clone()
    [array]::Sort($expected, [StringComparer]::Ordinal)
    $names = @($expected | ForEach-Object { "$PackageName-$version/$_" })
    if ($second.Entries -ne $names.Count) { throw 'Unexpected ZIP entry count.' }
    $archive = [IO.Compression.ZipFile]::OpenRead($second.Path)
    try {
        if (($archive.Entries.FullName -join '|') -cne ($names -join '|')) { throw 'Unexpected ZIP order or layout.' }
    } finally {
        $archive.Dispose()
    }
    [IO.File]::AppendAllText((Join-Path $stagePath 'INSTALL.txt'), 'changed')
    if ((New-ReleaseZip $sample).Hash -eq $first.Hash) { throw 'Content change missing from ZIP.' }
    if ($PluginPath) {
        & $uploader -StageDir $stagePath -OutDir $outputPath -DryRun
        if ($LASTEXITCODE -ne 0) { throw 'Upload dry run failed.' }
    }
    Write-Output 'Release ZIP checks passed.'
} finally {
    if (Test-Path -LiteralPath $root) {
        $resolved = (Resolve-Path -LiteralPath $root).Path
        if ($resolved -ne $root -or (Split-Path -Parent $resolved) -ne $temp.TrimEnd([IO.Path]::DirectorySeparatorChar)) {
            throw "Unexpected fixture path $resolved"
        }
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
