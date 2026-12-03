$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$version = (Get-Content -Raw (Join-Path $repoRoot 'BepInEx\plugins\BrownDustX\version.txt')).Trim()
if ([string]::IsNullOrWhiteSpace($version)) {
    throw 'BepInEx/plugins/BrownDustX/version.txt is empty.'
}

$distDir = Join-Path $repoRoot 'dist'
New-Item -ItemType Directory -Force -Path $distDir | Out-Null
$zipPath = Join-Path $distDir "BrownDustX-$version.zip"
if (Test-Path $zipPath) { Remove-Item -LiteralPath $zipPath -Force }

$sourceRoot = Join-Path $repoRoot 'BepInEx'
$stream = [System.IO.File]::Open($zipPath, [System.IO.FileMode]::Create)
try {
    $archive = New-Object System.IO.Compression.ZipArchive($stream, [System.IO.Compression.ZipArchiveMode]::Create, $false)
    try {
        # Emit explicit forward-slash directory entries so BD2ModManager's is_bdx_archive() matches.
        $dirs = @($sourceRoot) + (Get-ChildItem -Path $sourceRoot -Directory -Recurse | Select-Object -ExpandProperty FullName)
        foreach ($dir in $dirs) {
            $rel = $dir.Substring($repoRoot.Length + 1).Replace('\', '/') + '/'
            $null = $archive.CreateEntry($rel)
        }
        $files = Get-ChildItem -Path $sourceRoot -File -Recurse
        foreach ($file in $files) {
            $rel = $file.FullName.Substring($repoRoot.Length + 1).Replace('\', '/')
            $null = [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $rel, [System.IO.Compression.CompressionLevel]::Optimal)
        }
    } finally {
        $archive.Dispose()
    }
} finally {
    $stream.Dispose()
}

Write-Output "Created $zipPath"
