param(
    [string]$AvdName = "rehearse_pixel",
    [string]$Configuration = "Debug",
    [string]$RuntimeIdentifier = "android-x64",
    [switch]$ColdBoot
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$sdkRoot = if ($env:ANDROID_SDK_ROOT) { $env:ANDROID_SDK_ROOT } else { Join-Path $env:LOCALAPPDATA "Android\Sdk" }
$emulatorExe = Join-Path $sdkRoot "emulator\emulator.exe"
$adbExe = Join-Path $sdkRoot "platform-tools\adb.exe"
if (-not (Test-Path $adbExe)) {
    $adbExe = "adb"
}

if (-not (Test-Path $emulatorExe)) {
    throw "Android emulator not found at '$emulatorExe'. Install it via sdkmanager first."
}

# Ensure PC hardware keyboard and GPU acceleration are enabled on the AVD.
$configChanged = $false
$avdConfig = Join-Path $env:USERPROFILE ".android\avd\$AvdName.avd\config.ini"
if (Test-Path $avdConfig) {
    $content = Get-Content -Raw $avdConfig
    $updated = $content `
        -replace '(?m)^hw\.keyboard\s*=\s*no\s*$', 'hw.keyboard = yes' `
        -replace '(?m)^hw\.gpu\.enabled\s*=\s*no\s*$', 'hw.gpu.enabled = yes'
    if ($updated -ne $content) {
        Set-Content -Path $avdConfig -Value $updated -NoNewline
        $configChanged = $true
        Write-Host "Updated $AvdName config.ini (enabled hardware keyboard and GPU)."
    }
}

$devicesOutput = & $adbExe devices
$emulatorRunning = ($devicesOutput | Select-String -Pattern '^emulator-\d+\s+device$') -ne $null

if (-not $emulatorRunning) {
    Write-Host "Starting Android emulator '$AvdName'..."
    $env:ANDROID_SDK_ROOT = $sdkRoot
    $emuArgs = @("-avd", $AvdName, "-no-boot-anim", "-no-metrics")
    if ($ColdBoot -or $configChanged) {
        $emuArgs += "-no-snapshot-load"
    }
    Start-Process -FilePath $emulatorExe -ArgumentList $emuArgs

    Write-Host "Waiting for emulator to boot..."
    & $adbExe wait-for-device | Out-Null
    while (((& $adbExe shell getprop sys.boot_completed) | Out-String).Trim() -ne "1") {
        Start-Sleep -Seconds 2
    }
    Write-Host "Emulator is ready."
}
else {
    Write-Host "Android emulator is already running."
}

Write-Host "Building, deploying, and launching Rehearse.Android ($Configuration, $RuntimeIdentifier)..."
$projectPath = Join-Path $repoRoot "Rehearse.Android\Rehearse.Android.csproj"
& dotnet build $projectPath -t:Run -c $Configuration -p:RuntimeIdentifier=$RuntimeIdentifier
exit $LASTEXITCODE
