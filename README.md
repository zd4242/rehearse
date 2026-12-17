# Rehearse

A desktop music practice app built with Avalonia and .NET, designed around looping, speed control, and synced tablature.

## Features

- **Song library**: Organize songs with tags, favorites, practice recency, and per-song notes.
- **Video & audio looping**: Loop sections and groups on YouTube or local videos (via `libmpv`) with speed control, metronome count-in, and visual timeline markers.
- **Tablature sync**: Attach tablature images, extract tabs from videos, and sync page/line highlighting with video playback.
- **Companion sync**: One-way LAN Wi-Fi sync to the read-only Android companion app (`Rehearse.Android`).
- **Auto-updates & backups**: Background delta updates via GitHub Releases (configurable in **Settings → Updates & Tools**) and automatic rolling + pre-update library backups.

## Download & Install (Windows x64)

Download the latest installer from [Releases](https://github.com/zd4242/rehearse/releases/latest):

- **`Rehearse-win-Setup.exe`** — Standard installer. Uses FFmpeg from `PATH` or a custom folder set in **Settings → Updates & Tools**.
- **`Rehearse-FFmpeg-win-ffmpeg-Setup.exe`** — Includes `ffmpeg.exe` and `ffprobe.exe` (GPL-3.0, from BtbN/FFmpeg-Builds) for YouTube muxing, local video optimization, and tablature extraction out of the box.

Both editions install per-user, share `%AppData%\Rehearse`, and receive automatic delta updates.

## Building from Source

Prerequisites: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) on Windows x64.

```powershell
# Fetch the pinned libmpv-2.dll binary
powershell -ExecutionPolicy Bypass -File scripts/fetch-libmpv.ps1

# Run tests
dotnet test Rehearse.sln -c Release

# Run the desktop app
dotnet run --project Rehearse.csproj
```

For release packaging, delta builds, and testing with `REHEARSE_HOME`, see [docs/publishing.md](docs/publishing.md).

## License

[MIT](LICENSE)
