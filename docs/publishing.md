# Publishing Rehearse

Rehearse is distributed as a Windows x64 desktop app via **GitHub Releases** using **Velopack**, with two installer editions on every release:

- **`Rehearse-win-Setup.exe`** (`packId: Rehearse`, channel `win`) — Standard edition. Smaller download; uses FFmpeg from `PATH` or a folder configured in **Settings → Updates & Tools**.
- **`Rehearse-FFmpeg-win-ffmpeg-Setup.exe`** (`packId: Rehearse-FFmpeg`, channel `win-ffmpeg`) — Batteries-included edition bundling `ffmpeg.exe` and `ffprobe.exe`.

Both editions install per-user under `%LocalAppData%`, share the same `%AppData%\Rehearse` data folder, and receive small binary **delta updates** (~1–5 MB for C#-only changes).

> **Important:** Unauthenticated Velopack auto-updates require the GitHub repository (`https://github.com/zd4242/rehearse`) to be **public**.

## Cutting a Release

From GitHub: **Actions → Release → Run workflow**, choose:

- `patch` for fixes (`0.1.0` → `0.1.1`)
- `minor` for new features (`0.1.1` → `0.2.0`)
- `major` for breaking or milestone releases (`0.2.0` → `1.0.0`)
- `none` to dry-run the build and inspect the workflow artifacts without tagging or publishing a release

Or from the command line:

```bash
gh workflow run release.yml -f release=patch
```

The Release workflow (`.github/workflows/release.yml`) runs the full test suite, tags the next version on `main`, publishes both editions, downloads the previous release's packages to compute delta patches, and creates the GitHub Release with generated notes.

You can also push a tag manually (`git tag v1.0.0 && git push origin v1.0.0`).

## How Auto-Updates Work

1. **Schedule**: `UpdateScheduler` checks GitHub Releases 10 seconds after the main window opens, and every 6 hours (±10% jitter) while the app stays open.
2. **Respectful defaults** (**Settings → Updates & Tools**):
   - **Automatic** (default): silently downloads updates that are ≤ 25 MB (typical delta patches) in the background; larger updates notify you in the title bar and wait for you to click **Download Update**.
   - **Notify only**: shows a subtle pill in the title bar (`v1.x.y`) and never downloads until you click **Download Update**.
   - **Off**: never checks automatically (manual **Check for Updates** still works).
3. **Apply on exit**: Updates are never forced while practicing. Once downloaded, the pill shows **Restart to update**; clicking **Restart Now** (or closing Rehearse normally) hands off to Velopack's updater.
4. **Protected pre-update backup**: Before applying an update, `BackupService.CreatePreUpdateBackupAsync` copies `songs.json`, `song-state.json`, and `settings.json` (plus `manifest.json`) into `%AppData%\Rehearse\Backups\PreUpdate\vX_to_vY_<timestamp>\`. These snapshots are separate from rolling backups and are never deleted by automatic or manual backup pruning.

## Testing Releases & Updates Locally

To test a published build without touching your real song library, set `REHEARSE_HOME` to a temporary directory:

```powershell
$env:REHEARSE_HOME = "$env:TEMP\rehearse-test"
```

Logs are written to `%REHEARSE_HOME%\Logs\rehearse-yyyyMMdd.log` (or `%AppData%\Rehearse\Logs\` normally).

To test Velopack delta packing locally:

```powershell
dotnet tool install -g vpk --version 1.2.161
dotnet publish Rehearse.csproj -c Release -r win-x64 --self-contained true -p:Version=0.1.0 -o publish-test
vpk pack --packId Rehearse --packTitle "Rehearse" --packVersion 0.1.0 --packDir publish-test --mainExe Rehearse.exe --icon src/Assets/main-logo.ico --channel win --outputDir releases --delta BestSpeed
```

## Upgrading Pinned Native Binaries

`scripts/fetch-libmpv.ps1` and `scripts/fetch-ffmpeg.ps1` pin exact upstream versions and SHA-256 hashes so `libmpv-2.dll` (117 MB) and `ffmpeg.exe` stay byte-identical across C# releases, keeping delta updates small.

To intentionally upgrade either binary:

```powershell
powershell -ExecutionPolicy Bypass -File scripts/fetch-libmpv.ps1 -UpdateLatest
# or
powershell -ExecutionPolicy Bypass -File scripts/fetch-ffmpeg.ps1 -UpdateLatest
```

Test the app with the new binary, then update the `$pinnedTag`, `$pinnedAsset`, and `$pinnedSha256` variables at the top of the corresponding script.

## Code Signing (Optional, SignPath)

The Release workflow includes optional Authenticode signing via [SignPath](https://signpath.org)'s free open-source program. Signing is skipped until configured:

1. Apply at <https://signpath.org/apply> for `zd4242/rehearse` and link GitHub Actions as the trusted build system.
2. Add the repository secret and variable:
   ```bash
   gh secret set SIGNPATH_API_TOKEN
   gh variable set SIGNPATH_ORGANIZATION_ID --body <organization-id>
   ```
   Optionally set `SIGNPATH_PROJECT_SLUG` (defaults to `Rehearse`) and `SIGNPATH_SIGNING_POLICY_SLUG` (defaults to `release-signing`).
3. To disable signing later, delete the `SIGNPATH_ORGANIZATION_ID` variable.
