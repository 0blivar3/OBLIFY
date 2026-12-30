using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OBLIFY.Core.Models;
using OBLIFY.Infrastructure.Database;
using OBLIFY.Infrastructure.Library;

namespace OBLIFY.App.Services;

public sealed record LibraryScanResult(int Discovered, int Added, int Updated, int Failed);

/// <summary>Persists scanned tracks and exposes library queries to the application layer.</summary>
public sealed class LibraryService(
    IDbContextFactory<OblifyDbContext> dbContextFactory,
    AudioFileScanner scanner,
    ILogger<LibraryService> logger)
{
    public async Task<IReadOnlyList<Track>> GetTracksAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Tracks.AsNoTracking()
            .OrderBy(track => track.Artist).ThenBy(track => track.Album).ThenBy(track => track.TrackNumber)
            .ThenBy(track => track.Title).ToListAsync(cancellationToken);
    }

    public async Task<LibraryScanResult> ScanFolderAsync(
        string folderPath,
        IProgress<(int Completed, int Total, string CurrentFile)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var dataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OBLIFY");
        var artworkDirectory = Path.Combine(dataDirectory, "Artwork");

        var scanResult = await scanner.ScanFolderAsync(folderPath, artworkDirectory, progress, cancellationToken);
        var scannedTracks = scanResult.Tracks;
        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var existing = await db.Tracks.ToListAsync(cancellationToken);
        // Windows paths are case-insensitive; Unix-like paths are case-sensitive.
        // Using the host filesystem semantics prevents distinct Linux/macOS paths
        // (for example, "Music/Track.flac" and "Music/track.flac") from colliding.
        var pathComparer = OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;
        var existingByPath = existing
            .GroupBy(track => track.FilePath, pathComparer)
            .ToDictionary(group => group.Key, group => group.First(), pathComparer);
        var added = 0;
        var updated = 0;

        foreach (var scanned in scannedTracks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (existingByPath.TryGetValue(scanned.FilePath, out var current))
            {
                db.Entry(current).CurrentValues.SetValues(scanned with { Id = current.Id, DateAddedUtc = current.DateAddedUtc });
                updated++;
            }
            else
            {
                db.Tracks.Add(scanned);
                existingByPath[scanned.FilePath] = scanned;
                added++;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Scanned {Folder}: {Discovered} tracks, {Added} added, {Updated} updated, {Failed} skipped.",
            folderPath, scannedTracks.Count, added, updated, scanResult.Failed);

        return new LibraryScanResult(scannedTracks.Count, added, updated, scanResult.Failed);
    }
}
