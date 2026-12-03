param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('dating', 'skins')]
    [string]$Plugin,
    [Parameter(Mandatory = $true)]
    [string]$GameRoot,
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$game = (Resolve-Path -LiteralPath $GameRoot).Path
if (!$OutputDirectory) { $OutputDirectory = Join-Path $root 'dist' }
$destination = (New-Item -ItemType Directory -Force -Path $OutputDirectory).FullName
$versions = Get-Content -Raw (Join-Path $root 'plugin-versions.json') | ConvertFrom-Json
$version = $versions.$Plugin
if ($version -notmatch '^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$') {
    throw "Invalid release version for $Plugin"
}
$name = @{ dating = 'BD2PreviewInteractions'; skins = 'BD2CostumeSkins' }[$Plugin]
$project = Join-Path $root "plugins/$name"
$temporary = Join-Path $destination ([System.Guid]::NewGuid().ToString())
New-Item -ItemType Directory -Path $temporary | Out-Null
try {
    & dotnet build (Join-Path $project "$name.csproj") --configuration Release --output $temporary "-p:GameRoot=$game"
    if ($LASTEXITCODE -ne 0) { throw "$name build failed with code $LASTEXITCODE" }
    $dll = Join-Path $temporary "$name.dll"
    $actualVersion = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($dll).FileVersion
    if ($actualVersion -notin @($version, "$version.0")) {
        throw "Expected DLL file version $version, got $actualVersion"
    }
    $metadata = Join-Path $temporary 'plugin.json'
    $json = @{ schema = 1; plugin = $Plugin; version = $version } | ConvertTo-Json -Compress
    [System.IO.File]::WriteAllText($metadata, $json, [System.Text.UTF8Encoding]::new($false))
    $files = @($dll, $metadata)
    if ($Plugin -eq 'skins') { $files += Join-Path $project 'data/costume-skins-default.json' }
    $archive = Join-Path $destination "$name-$version.zip"
    Compress-Archive -LiteralPath $files -DestinationPath $archive -Force
    Write-Output $archive
}
finally {
    if ([System.IO.Path]::GetDirectoryName($temporary) -eq $destination -and
        [System.IO.Path]::GetFileName($temporary) -match '^[a-f0-9]{8}(-[a-f0-9]{4}){3}-[a-f0-9]{12}$') {
        Remove-Item -LiteralPath $temporary -Recurse -Force
    }
}
