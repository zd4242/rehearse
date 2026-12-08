<#
.SYNOPSIS
    Downloads the Windows x64 libmpv-2.dll from shinchiro/mpv-winbuild-cmake
    and places it in native/win-x64/libmpv-2.dll.
#>
[CmdletBinding()]
param(
    [switch]$Force
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$targetDir = Join-Path $repoRoot 'native\win-x64'
$targetDll = Join-Path $targetDir 'libmpv-2.dll'

if ((Test-Path $targetDll) -and -not $Force) {
    Write-Host "libmpv-2.dll already exists at $targetDll (use -Force to re-download)."
    exit 0
}

$apiUrl = 'https://api.github.com/repos/shinchiro/mpv-winbuild-cmake/releases?per_page=10'
Write-Host "Querying shinchiro/mpv-winbuild-cmake releases..."
$headers = @{ 'User-Agent' = 'Rehearse-Build-Script' }
$releases = Invoke-RestMethod -Uri $apiUrl -Headers $headers

$asset = $null
foreach ($release in $releases) {
    $asset = $release.assets | Where-Object {
        $_.name -match '^mpv-dev-x86_64-\d{8}-git-[0-9a-f]+\.7z$'
    } | Select-Object -First 1

    if ($null -ne $asset) {
        break
    }
}

if ($null -eq $asset) {
    throw "Could not find an mpv-dev-x86_64 .7z asset in the latest shinchiro/mpv-winbuild-cmake releases."
}

$tempDir = Join-Path ([System.IO.Path]::GetTempPath()) ("rehearse-libmpv-" + [System.Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tempDir -Force | Out-Null

try {
    $archivePath = Join-Path $tempDir $asset.name
    Write-Host "Downloading $($asset.name) ($([Math]::Round($asset.size / 1MB, 1)) MB)..."
    Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $archivePath -Headers $headers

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
        throw "Failed to extract libmpv-2.dll from $($asset.name) (exit code $LASTEXITCODE)."
    }

    $extractedDll = Get-ChildItem -Path $extractDir -Filter 'libmpv-2.dll' -Recurse | Select-Object -First 1
    if ($null -eq $extractedDll) {
        throw "libmpv-2.dll was not found inside $($asset.name)."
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
