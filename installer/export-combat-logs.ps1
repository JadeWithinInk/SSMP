param([string]$GameDir)

$ErrorActionPreference = 'Stop'
$dll = Join-Path $PSScriptRoot 'SSMP\SSMP.dll'
$build = [Diagnostics.FileVersionInfo]::GetVersionInfo($dll).ProductVersion
if ([string]::IsNullOrWhiteSpace($build)) { throw 'The package DLL does not identify its build.' }

if (!$GameDir) {
    $paths = @($PSScriptRoot, (Split-Path -Parent $PSScriptRoot))
    foreach ($drive in [IO.DriveInfo]::GetDrives()) {
        if ($drive.DriveType -eq [IO.DriveType]::Fixed) {
            foreach ($library in @('SteamLibrary', 'Steam', 'Program Files (x86)\Steam')) {
                $paths += Join-Path $drive.Name "$library\steamapps\common\Hollow Knight Silksong"
            }
        }
    }
    $found = @($paths | Select-Object -Unique | Where-Object {
        Test-Path -LiteralPath (Join-Path $_ 'BepInEx\SSMP-logs') -PathType Container
    })
    if ($found.Count -eq 1) { $GameDir = $found[0] }
    else { $GameDir = (Read-Host 'Enter your Hollow Knight Silksong game directory').Trim().Trim('"') }
}

$logDir = Join-Path $GameDir 'BepInEx\SSMP-logs'
$header = '\[SSMPPlugin\] Plugin SSMP \(ssmp\) has loaded! Running build: ' + [regex]::Escape($build) + '$'
$sessions = @(Get-ChildItem -LiteralPath $logDir -Filter 'ssmp-*.log' -File | Where-Object {
    (Get-Content -LiteralPath $_.FullName -TotalCount 8) -cmatch $header
} | Sort-Object Name)
if (!$sessions.Count) { throw "No sessions found for this package build ($build)." }

$prefix = '^\[(?:Info|Warning|Message)\s*:\s*SSMP\]\s+\d{2}:\d{2}:\d{2}\.\d+\s+'
$events = [regex]($prefix + '(?:\[(?:CoopSave|CoopHits|CoopAttackCheck|CreatureMoves|Diag|SSMPPlugin|GamePatcher)\] .*\[CombatFlow\]|\[CoopSave\] (?:\[Hurts\]|\[Diag\].*snap to host:)|\[EntityManager\] We are scene (?:host|client)|\[SSMPPlugin\] (?:Game version |Plugin SSMP \(ssmp\) has loaded! Running build: ))')
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$name = 'combat-logs-{0}-{1}.zip' -f (Get-Date -Format 'yyyyMMdd-HHmmss'), [guid]::NewGuid().ToString('N').Substring(0,8)
$output = Join-Path $PSScriptRoot $name
$temp = "$output.partial"
try {
    $zip = [IO.Compression.ZipFile]::Open($temp, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($session in $sessions) {
            $writer = [IO.StreamWriter]::new($zip.CreateEntry($session.Name).Open(), [Text.UTF8Encoding]::new($false))
            try {
                foreach ($line in [IO.File]::ReadLines($session.FullName)) {
                    if ($events.IsMatch($line)) { $writer.WriteLine($line) }
                }
            } finally { $writer.Dispose() }
        }
    } finally { $zip.Dispose() }
    [IO.File]::Move($temp, $output)
} finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp }
}
Write-Host "Exported $($sessions.Count) session(s) for $build to $output"
