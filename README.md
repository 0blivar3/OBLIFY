# OBLIFY

**Your Music. Your World.**

OBLIFY is a local-first desktop music player focused on high-quality playback, personal library management and private listening analytics. It is not a streaming service: your audio files remain on your device.

## Current status

The project is progressing through **Phase 2 — Audio Engine**.

Implemented:
- Avalonia desktop shell and modular solution.
- Core track model and `IAudioEngine` abstraction.
- SQLite persistence with EF Core migrations.
- LibVLCSharp audio adapter with play, pause, resume, stop, seek, volume, playback-position and duration events.
- Playback queue with sequential playback, shuffle, repeat-one, repeat-all and previous-track history.
- Playback controller that connects the queue to the audio engine and advances automatically when a track ends.
- CI workflow for restore, Release build and tests.

Not implemented yet:
- Library scanning and metadata extraction.
- A user-facing track browser and connected playback controls.
- Persistent playlists, listening history and statistics.
- Wrapped, Music DNA and Audio Inspector.

The interface intentionally does not pretend that unfinished features work.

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

## Build

Install the .NET 10 SDK. Run:

```bash
dotnet restore OBLIFY.slnx
dotnet build OBLIFY.slnx --configuration Release --no-restore
dotnet test OBLIFY.slnx --configuration Release --no-build
dotnet run --project src/OBLIFY.App/OBLIFY.App.csproj
```

For Windows development and Windows-targeted publishing, the app references the native `VideoLAN.LibVLC.Windows` runtime. When cross-publishing from another OS, specify a Windows Runtime Identifier such as `win-x64` so the native runtime is included. The native package is large (about 138 MB on NuGet), so a future installer may offer the VLC runtime as a separate optional component.

## Data and privacy

The application stores its SQLite database and logs under the current user's local application data directory. Database schema changes are applied through EF Core migrations at startup. Music files are not copied or modified by the foundation.

## Roadmap

1. Foundation — application shell, persistence, DI, themes and navigation.
2. Audio engine — LibVLCSharp playback, queue, transport controls and error handling.
3. Library — asynchronous scanning, TagLib# metadata and artwork cache.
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
