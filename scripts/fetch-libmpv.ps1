<#
.SYNOPSIS
    Downloads the pinned Windows x64 libmpv-2.dll from shinchiro/mpv-winbuild-cmake
    and places it in native/win-x64/libmpv-2.dll.
.DESCRIPTION
    The build is pinned (tag, asset and SHA-256) so every release ships a byte-identical libmpv, which keeps
    the update packages small: only code changes travel in a release. To move to a newer libmpv on purpose,
    run with -UpdateLatest, check the app against it, and copy the printed values over the pinned ones below.
#>
[CmdletBinding()]
param(
    [switch]$Force,
    [switch]$UpdateLatest
)

$ErrorActionPreference = 'Stop'

$pinnedTag = '20261210'
$pinnedAsset = 'mpv-dev-x86_64-20261210-git-afd386480c.7z'
$pinnedSha256 = '9f7cb0c52e4e1297aa5ab2e33fe59273b81646a8d93b9361042d8d4c875d3af5'

$repoRoot = Split-Path -Parent $PSScriptRoot
$targetDir = Join-Path $repoRoot 'native\win-x64'
$targetDll = Join-Path $targetDir 'libmpv-2.dll'

if ((Test-Path $targetDll) -and -not $Force -and -not $UpdateLatest) {
    Write-Host "libmpv-2.dll already exists at $targetDll (use -Force to re-download)."
    exit 0
}

$headers = @{ 'User-Agent' = 'Rehearse-Build-Script' }
if ($env:GITHUB_TOKEN) {
    $headers['Authorization'] = "Bearer $env:GITHUB_TOKEN"
}

if ($UpdateLatest) {
    Write-Host "Querying shinchiro/mpv-winbuild-cmake releases..."
    $releases = Invoke-RestMethod -Uri 'https://api.github.com/repos/shinchiro/mpv-winbuild-cmake/releases?per_page=10' -Headers $headers
    $asset = $null
    $tag = $null
    foreach ($release in $releases) {
        $asset = $release.assets | Where-Object { $_.name -match '^mpv-dev-x86_64-\d{8}-git-[0-9a-f]+\.7z$' } | Select-Object -First 1
        if ($null -ne $asset) {
            $tag = $release.tag_name
            break
        }
    }
    if ($null -eq $asset) {
        throw "Could not find an mpv-dev-x86_64 .7z asset in the latest shinchiro/mpv-winbuild-cmake releases."
    }
    $assetName = $asset.name
    $downloadUrl = $asset.browser_download_url
    $expectedSha = ([string]$asset.digest) -replace '^sha256:', ''
    Write-Host "Latest build. To pin it, set:"
    Write-Host "  `$pinnedTag = '$tag'"
    Write-Host "  `$pinnedAsset = '$assetName'"
    Write-Host "  `$pinnedSha256 = '$expectedSha'"
}
else {
    $assetName = $pinnedAsset
    $downloadUrl = "https://github.com/shinchiro/mpv-winbuild-cmake/releases/download/$pinnedTag/$pinnedAsset"
    $expectedSha = $pinnedSha256
}

$tempDir = Join-Path ([System.IO.Path]::GetTempPath()) ("rehearse-libmpv-" + [System.Guid]::NewGuid().ToString('N'))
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
    New-Item -ItemType Directory -Path $extractDir -Force | Out-Null

    $sevenZip = Get-Command 7z -ErrorAction SilentlyContinue
    if ($null -ne $sevenZip) {
        & $sevenZip.Source e $archivePath "-o$extractDir" 'libmpv-2.dll' -y | Out-Null
    }
    else {
        & tar.exe -xf $archivePath -C $extractDir 'libmpv-2.dll'
    }

    if ($LASTEXITCODE -ne 0) {
        throw "Failed to extract libmpv-2.dll from $assetName (exit code $LASTEXITCODE)."
    }

    $extractedDll = Get-ChildItem -Path $extractDir -Filter 'libmpv-2.dll' -Recurse | Select-Object -First 1
    if ($null -eq $extractedDll) {
        throw "libmpv-2.dll was not found inside $assetName."
    }

    New-Item -ItemType Directory -Path $targetDir -Force | Out-Null
    Copy-Item -Path $extractedDll.FullName -Destination $targetDll -Force

    $hash = (Get-FileHash -Path $targetDll -Algorithm SHA256).Hash
    Write-Host "Installed $targetDll ($([Math]::Round($extractedDll.Length / 1MB, 1)) MB, SHA256: $hash)"
}
finally {
    if (Test-Path $tempDir) {
        Remove-Item -Path $tempDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
