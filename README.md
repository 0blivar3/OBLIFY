# OBLIFY

**Your Music. Your World.**

OBLIFY is a local-first desktop music player focused on high-quality playback, personal library management and private listening analytics. It is not a streaming service: your audio files remain on your device.

## Current status

The repository is in **Phase 1 — Foundation**. The initial Avalonia desktop shell, modular solution, core track model, audio-engine contract, SQLite persistence and EF Core migration pipeline are in place. Playback, library scanning and statistics are not yet implemented; the UI deliberately labels these capabilities as upcoming rather than simulating them.

## Technology

- C# / .NET 10
- Avalonia UI and MVVM
- SQLite with Entity Framework Core migrations
- Serilog
- xUnit

## Projects

- `OBLIFY.App` — desktop application, views and view models.
- `OBLIFY.Core` — domain models, enums and application contracts.
- `OBLIFY.Infrastructure` — persistence and infrastructure adapters.
- `OBLIFY.Core.Tests` — domain tests.

## Build

Install the .NET 10 SDK. Run `dotnet restore OBLIFY.slnx`, `dotnet build OBLIFY.slnx --configuration Release`, `dotnet test OBLIFY.slnx --configuration Release`, then `dotnet run --project src/OBLIFY.App/OBLIFY.App.csproj`.

## Data and privacy

The application stores its SQLite database and logs under the current user's local application data directory. Database schema changes are applied through EF Core migrations at startup. Music files are not copied or modified by the foundation.

## Roadmap

1. Foundation — application shell, persistence, DI, themes and navigation.
2. Audio engine — LibVLCSharp playback, queue and transport controls.
3. Library — asynchronous scanning, TagLib# metadata and artwork cache.
4. Statistics — listening sessions, analytics and Music Calendar.
5. Wrapped — monthly/yearly recaps, Music DNA and exports.
6. Polish — accessibility, performance, packaging and release validation.

## Design principles

- Local-first and privacy-conscious.
- No fabricated listening statistics.
- No destructive operations on original audio files.
- Async I/O and responsive UI.
- Explicitly identify features that are not implemented yet.
