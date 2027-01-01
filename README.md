# OBLIFY

OBLIFY is a local-first desktop music player focused on high-quality playback, personal library management and private listening analytics. It is not a streaming service: your audio files remain on your device.

## Current status

The project has implemented its core playback, library, listening analytics, Wrapped and library-maintenance workflows. Windows packaging is in **Release Hardening**; macOS packaging is being brought online.

Implemented:
- Avalonia desktop shell and modular solution.
- Core track model and `IAudioEngine` abstraction.
- SQLite persistence with EF Core migrations.
- LibVLCSharp audio adapter with play, pause, resume, stop, seek, volume, playback-position and duration events.
- Playback queue with sequential playback, shuffle, repeat-one, repeat-all and previous-track history.
- Playback controller that connects the queue to the audio engine and advances automatically when a track ends.
- Recursive local audio scanning with TagLib# metadata extraction and cached embedded artwork.
- SQLite library synchronization, duplicate path protection, search and track playback from the library screen.
- Playback bar with previous/next, play/pause, stop and volume slider.
- Native folder picker, scan progress and cancellation.
- Cross-platform CI workflow for restore, Release build and tests on Ubuntu, Windows and macOS, with macOS Intel and Apple Silicon app-bundle validation.

Implemented library and listening features include persistent playlists and favorites, listening history, statistics, Music Calendar, Wrapped exports, Audio Inspector and Audio Library Tools.

Audio Library Tools currently provides:
- On-demand exact duplicate detection using SHA-256, with a persistent cache keyed by file size and last-write timestamp.
- Missing/unreadable file reporting and metadata checks for common and extended tags.
- Embedded artwork checks for payload size, MIME type and common image signatures.
- Preview-first batch tag editing with byte-for-byte backups and rollback attempts.
- Per-track CSV tag import. Blank cells leave existing values unchanged; relative paths resolve from the CSV file's directory.

A CSV template is available at [docs/tag-import-template.csv](docs/tag-import-template.csv). Supported columns are `FilePath`, `Title`, `Artist`, `Album`, `AlbumArtist`, `Genre`, `Year`, `TrackNumber`, `Composer`, `DiscNumber` and `BeatsPerMinute`. Import always previews the resolved files and requested changes before applying them.

## Release packaging

Pushing a version tag matching `v*` triggers the Windows x64 self-contained build, runs the full Release test suite, and publishes a GitHub Release containing:
- A per-user Windows installer with Start Menu shortcut and optional desktop shortcut.
- A portable ZIP build.
- A `latest.json` release manifest with version, asset URLs, file sizes and SHA-256 checksums.

The installer does not require administrator rights. It installs the application under the current user's Local AppData Programs directory. OBLIFY's database and logs are stored separately under `%LOCALAPPDATA%\OBLIFY`, so installing a new version or uninstalling the application does not remove the user's library data.

Example release command:

```bash
git tag v0.1.0
git push origin v0.1.0
```

OBLIFY Settings includes an in-app update check against the latest GitHub release. When a newer Windows x64 release is available, OBLIFY downloads the portable ZIP to `%LOCALAPPDATA%\\OBLIFY\\Updates`, verifies its declared size and SHA-256 digest, and prepares an in-place update. After the user confirms, OBLIFY closes and a small PowerShell helper waits for the app process to exit, extracts the verified package, backs up the current application files, replaces them and starts the updated version. If copying fails, the helper attempts to restore the previous files and writes a diagnostic log to the Updates folder. No uninstaller or setup wizard is involved. The database, music library, playlists, history, settings and logs remain outside the application directory and are not touched by the updater. Downloads are written to a temporary file and published to the update folder only after verification. Updates are always user-initiated; OBLIFY does not silently install or run background updates. The manifest is fetched over HTTPS from the official repository. Windows binaries are currently unsigned. macOS builds are currently produced as unsigned validation DMGs for Intel (x64) and Apple Silicon (arm64). They require testing on real Macs and are not yet signed or notarized. Linux remains a CI-validated target only; a packaged Linux release is not yet claimed.

The interface intentionally does not pretend that unfinished features work.

## macOS status\n\nThe macOS build uses Avalonia and the platform-specific LibVLC native package. CI creates separate `.dmg` validation packages for Intel and Apple Silicon. WASAPI Exclusive is Windows-only; macOS uses its native LibVLC audio backend and currently does not claim bit-perfect playback. macOS in-app updating, code signing and Apple notarization are not yet enabled.\n\n## Audio quality and output

- On Windows, OBLIFY enables the LibVLC WASAPI exclusive output module by default. You can disable it in Settings → Audio Quality Mode; restart OBLIFY after changing the option. Exclusive mode bypasses the Windows shared audio mixer and can preserve the stream format when the decoder, driver and output device support it.
- Software volume is fixed at 100% on Windows in this mode. Adjust listening level on the DAC, amplifier or output device instead.
- OBLIFY does not enable an equalizer, loudness normalization, ReplayGain or other audio effects by default.
- Exclusive mode is not a universal Bit-Perfect guarantee. The decoder, LibVLC output module, driver and device format negotiation can still affect the resulting stream. Unsupported devices or formats may fail to start playback; disable WASAPI exclusive mode in Settings if compatibility is more important than exclusive access.
- On macOS and Linux, OBLIFY currently uses the platform's default LibVLC audio output backend; exclusive output is not currently guaranteed there.

## Technology

- C# / .NET 10
- Avalonia UI and MVVM
- SQLite with Entity Framework Core migrations
- LibVLCSharp 3.x audio engine
- Serilog
- xUnit

## Projects

- `OBLIFY.App` — desktop application, views, view models and playback coordination.
- `OBLIFY.Core` — domain models, playback queue, enums and application contracts.
- `OBLIFY.Infrastructure` — SQLite persistence and LibVLC audio adapter.
- `OBLIFY.Core.Tests` — domain and playback queue tests.
- `OBLIFY.Infrastructure.Tests` — scanner integration and failure-path tests.

## Build

Install the .NET 10 SDK. Run:

```bash
dotnet restore OBLIFY.slnx
dotnet build OBLIFY.slnx --configuration Release --no-restore
dotnet test OBLIFY.slnx --configuration Release --no-build
dotnet run --project src/OBLIFY.App/OBLIFY.App.csproj
```

For Windows development and Windows-targeted publishing, the app references the native `VideoLAN.LibVLC.Windows` runtime. When cross-publishing from another OS, specify a Windows Runtime Identifier such as `win-x64` so the native runtime is included. The native package is large, so the installer currently bundles it for a self-contained offline installation.

## Data and privacy

The application stores its SQLite database and logs under the current user's local application data directory. Database schema changes are applied through EF Core migrations at startup. Music files are not copied or modified by the foundation.

## Roadmap

1. Foundation — application shell, persistence, DI, themes and navigation.
2. Audio engine — LibVLCSharp playback, queue, transport controls and error handling.
3. Library — recursive scanning, TagLib# metadata, artwork cache and track search.
4. Statistics — listening sessions, analytics and Music Calendar.
5. Wrapped — monthly/yearly recaps, Music DNA and exports.
6. Polish — accessibility, performance, packaging and release validation.

## Design principles

- Local-first and privacy-conscious.
- No fabricated listening statistics.
- No destructive operations on original audio files.
- Async I/O and responsive UI.
- Keep UI independent from the audio backend.
- Explicitly identify features that are not implemented yet.


## Discord Rich Presence

OBLIFY can optionally show the currently playing track, artist and album in Discord. Playback remains fully functional when Discord is closed or Rich Presence is not configured.

1. Create an application named **OBLIFY** in the [Discord Developer Portal](https://discord.com/developers/applications).
2. Copy its **Application ID**.
3. Set the `OBLIFY_DISCORD_CLIENT_ID` environment variable to that ID, then restart OBLIFY.
4. Keep the Discord desktop client running.
5. Use **Enable Discord Rich Presence** in OBLIFY Settings to hide or show the activity without restarting.
6. Optionally upload a square OBLIFY logo under Rich Presence Art Assets in the Developer Portal, then set `OBLIFY_DISCORD_LARGE_IMAGE_KEY` to that asset key and restart OBLIFY.

The integration publishes track title, artist and album as the Rich Presence activity, with a remaining-time indicator while playing. The timer is cleared while paused. It does not upload local audio files, artwork, or disclose file paths. Discord requires artwork to be uploaded as an application asset; OBLIFY can display an optional configured large-image asset using `OBLIFY_DISCORD_LARGE_IMAGE_KEY`.
