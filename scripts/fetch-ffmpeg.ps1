<#
.SYNOPSIS
    Downloads a pinned Windows x64 FFmpeg build (BtbN/FFmpeg-Builds) and places ffmpeg.exe and ffprobe.exe
    in native/win-x64/ffmpeg/, for the "with FFmpeg" edition (publish with -p:BundleFfmpeg=true).
.DESCRIPTION
    Pinned (tag, asset and SHA-256) so releases ship byte-identical binaries and their update packages stay small.
    The build is GPL-licensed: the edition's release notes link to FFmpeg's license and source.
    To move to a newer build on purpose, run with -UpdateLatest and copy the printed values over the pinned ones.
#>
[CmdletBinding()]
param(
    [switch]$Force,
    [switch]$UpdateLatest
)

$ErrorActionPreference = 'Stop'

$pinnedTag = 'autobuild-2026-12-15-12-47'
$pinnedAsset = 'ffmpeg-n8.1.4-24-ge1b5b997de-win64-gpl-8.1.zip'
$pinnedSha256 = 'd02fa58f282ba9d81078fb00cb4074274ed6c91a6aac883cbedfab8d641222a9'

$repoRoot = Split-Path -Parent $PSScriptRoot
$targetDir = Join-Path $repoRoot 'native\win-x64\ffmpeg'

if ((Test-Path (Join-Path $targetDir 'ffmpeg.exe')) -and (Test-Path (Join-Path $targetDir 'ffprobe.exe')) -and -not $Force -and -not $UpdateLatest) {
    Write-Host "FFmpeg already exists at $targetDir (use -Force to re-download)."
    exit 0
}

$headers = @{ 'User-Agent' = 'Rehearse-Build-Script' }
if ($env:GITHUB_TOKEN) {
    $headers['Authorization'] = "Bearer $env:GITHUB_TOKEN"
}

if ($UpdateLatest) {
    $releases = Invoke-RestMethod -Uri 'https://api.github.com/repos/BtbN/FFmpeg-Builds/releases?per_page=10' -Headers $headers
    $found = $null
    foreach ($release in $releases) {
        if ($release.tag_name -notlike 'autobuild-*') { continue }
        $asset = $release.assets | Where-Object { $_.name -match '^ffmpeg-n[0-9.]+-\d+-g[0-9a-f]+-win64-gpl-[0-9.]+\.zip$' } | Select-Object -First 1
        if ($null -ne $asset) {
            $found = @{ Tag = $release.tag_name; Asset = $asset }
            break
        }
    }
    if ($null -eq $found) {
        throw "Could not find a win64-gpl build in the latest BtbN/FFmpeg-Builds releases."
    }
    $assetName = $found.Asset.name
    $downloadUrl = $found.Asset.browser_download_url
    $expectedSha = ([string]$found.Asset.digest) -replace '^sha256:', ''
    Write-Host "Latest build. To pin it, set:"
    Write-Host "  `$pinnedTag = '$($found.Tag)'"
    Write-Host "  `$pinnedAsset = '$assetName'"
    Write-Host "  `$pinnedSha256 = '$expectedSha'"
}
else {
    $assetName = $pinnedAsset
    $downloadUrl = "https://github.com/BtbN/FFmpeg-Builds/releases/download/$pinnedTag/$pinnedAsset"
    $expectedSha = $pinnedSha256
}

$tempDir = Join-Path ([System.IO.Path]::GetTempPath()) ("rehearse-ffmpeg-" + [System.Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tempDir -Force | Out-Null

try {
    $archivePath = Join-Path $tempDir $assetName
    Write-Host "Downloading $assetName..."
    Invoke-WebRequest -Uri $downloadUrl -OutFile $archivePath -Headers $headers

    $actualSha = (Get-FileHash -Path $archivePath -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($expectedSha -and $actualSha -ne $expectedSha.ToLowerInvariant()) {
        throw "SHA-256 mismatch for ${assetName}: expected $expectedSha but got $actualSha."
    }

    $extractDir = Join-Path $tempDir 'extracted'
    Expand-Archive -Path $archivePath -DestinationPath $extractDir -Force

    New-Item -ItemType Directory -Path $targetDir -Force | Out-Null
    foreach ($name in 'ffmpeg.exe', 'ffprobe.exe') {
        $exe = Get-ChildItem -Path $extractDir -Filter $name -Recurse | Select-Object -First 1
        if ($null -eq $exe) {
            throw "$name was not found inside $assetName."
        }
        Copy-Item -Path $exe.FullName -Destination (Join-Path $targetDir $name) -Force
        Write-Host "Installed $name ($([Math]::Round($exe.Length / 1MB, 1)) MB)"
    }
}
finally {
    if (Test-Path $tempDir) {
        Remove-Item -Path $tempDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
