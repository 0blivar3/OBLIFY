using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OBLIFY.Core.Models;
using OBLIFY.Infrastructure.Database;
using OBLIFY.Infrastructure.Library;

namespace OBLIFY.App.Services;

public sealed record LibraryScanResult(int Discovered, int Added, int Updated, int Relinked, int Failed, int Removed, bool IsComplete);

/// <summary>Persists scanned tracks and registered library source folders.</summary>
public sealed class LibraryService(
    IDbContextFactory<OblifyDbContext> dbContextFactory,
    AudioFileScanner scanner,
    ILogger<LibraryService> logger)
{
    private static StringComparer PathComparer => OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    public async Task<IReadOnlyList<Track>> GetTracksAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Tracks.AsNoTracking()
            .OrderBy(track => track.Artist).ThenBy(track => track.Album).ThenBy(track => track.TrackNumber)
            .ThenBy(track => track.Title).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Track>> GetTracksForQueueAsync(
        string? searchText = null,
        CancellationToken cancellationToken = default)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await ApplySearch(db.Tracks.AsNoTracking(), searchText)
            .OrderBy(track => track.Artist).ThenBy(track => track.Album).ThenBy(track => track.TrackNumber)
            .ThenBy(track => track.Title).ThenBy(track => track.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<int> GetTrackCountAsync(string? searchText = null, CancellationToken cancellationToken = default)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var query = ApplySearch(db.Tracks.AsNoTracking(), searchText);
        return await query.CountAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Track>> GetTracksPageAsync(
        int pageIndex,
        int pageSize,
        string? searchText = null,
        CancellationToken cancellationToken = default)
    {
        if (pageIndex < 0) throw new ArgumentOutOfRangeException(nameof(pageIndex));
        if (pageSize is < 1 or > 500) throw new ArgumentOutOfRangeException(nameof(pageSize), "Page size must be between 1 and 500.");

        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await ApplySearch(db.Tracks.AsNoTracking(), searchText)
            .OrderBy(track => track.Artist).ThenBy(track => track.Album).ThenBy(track => track.TrackNumber)
            .ThenBy(track => track.Title).ThenBy(track => track.Id)
            .Skip(checked(pageIndex * pageSize)).Take(pageSize)
            .ToListAsync(cancellationToken);
    }

    private static IQueryable<Track> ApplySearch(IQueryable<Track> query, string? searchText)
    {
        var term = searchText?.Trim();
        if (string.IsNullOrEmpty(term)) return query;
        return query.Where(track =>
            EF.Functions.Like(track.Title, $"%{term}%") ||
            EF.Functions.Like(track.Artist, $"%{term}%") ||
            EF.Functions.Like(track.Album, $"%{term}%"));
    }

    public async Task<IReadOnlyList<LibraryFolder>> GetFoldersAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await db.LibraryFolders.AsNoTracking()
            .OrderBy(folder => folder.DisplayName).ToListAsync(cancellationToken);
    }

    public async Task RemoveFolderAsync(Guid folderId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var folder = await db.LibraryFolders.FindAsync([folderId], cancellationToken);
        if (folder is null) return;

        // Removing a source never deletes audio files or existing track records.
        db.LibraryFolders.Remove(folder);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<LibraryScanResult> ScanFolderAsync(
        string folderPath,
        IProgress<(int Completed, int Total, string CurrentFile)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
            throw new ArgumentException("A folder path is required.", nameof(folderPath));

        var normalizedPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folderPath));
        var dataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OBLIFY");
        var artworkDirectory = Path.Combine(dataDirectory, "Artwork");

        var scanResult = await scanner.ScanFolderAsync(normalizedPath, artworkDirectory, progress, cancellationToken);
        var scannedTracks = scanResult.Tracks;
        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        // SQLite text equality is case-sensitive even on Windows, so compare
        // registered paths with the same semantics as the host filesystem.
        var registeredFolders = await db.LibraryFolders.ToListAsync(cancellationToken);
        var folder = registeredFolders.FirstOrDefault(item =>
            PathComparer.Equals(item.Path, normalizedPath));
        if (folder is null)
        {
            folder = new LibraryFolder
            {
                Path = normalizedPath,
                DisplayName = Path.GetFileName(normalizedPath) is { Length: > 0 } name
                    ? name : normalizedPath
            };
            db.LibraryFolders.Add(folder);
        }

        var existing = await db.Tracks.ToListAsync(cancellationToken);
        var existingByPath = existing
            .GroupBy(track => track.FilePath, PathComparer)
            .ToDictionary(group => group.Key, group => group.First(), PathComparer);
        var added = 0;
        var updated = 0;

        foreach (var scanned in scannedTracks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (existingByPath.TryGetValue(scanned.FilePath, out var current))
            {
                db.Entry(current).CurrentValues.SetValues(
                    scanned with { Id = current.Id, DateAddedUtc = current.DateAddedUtc });
                updated++;
            }
            else
            {
                db.Tracks.Add(scanned);
                existingByPath[scanned.FilePath] = scanned;
                added++;
            }
        }

        var removed = 0;
        // Only a complete traversal can establish that a file disappeared.
        // Corrupt files are still in DiscoveredPaths and therefore preserved.
        if (scanResult.IsComplete)
        {
            var otherRoots = registeredFolders
                .Where(item => !PathComparer.Equals(item.Path, normalizedPath))
                .Select(item => item.Path)
                .ToArray();

            foreach (var current in existing)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsPathInsideFolder(current.FilePath, normalizedPath) ||
                    scanResult.DiscoveredPaths.Contains(current.FilePath) ||
                    otherRoots.Any(root => IsPathInsideFolder(current.FilePath, root)))
                    continue;

                db.Tracks.Remove(current);
                removed++;
            }
        }

        // Keep the scan timestamp for incremental-sync and stale-file detection.
        db.Entry(folder).Property(item => item.LastScannedUtc).CurrentValue = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        var relinked = await RelinkUnambiguousReferencesAsync(db, scannedTracks, cancellationToken);
        logger.LogInformation(
            "Scanned {Folder}: {Discovered} audio files discovered, {Added} added, {Updated} updated, {Relinked} saved references restored, {Failed} skipped.",
            normalizedPath, scanResult.DiscoveredPaths.Count, added, updated, relinked, scanResult.Failed);

        return new LibraryScanResult(scanResult.DiscoveredPaths.Count, added, updated, relinked, scanResult.Failed, removed, scanResult.IsComplete);
    }

    private static async Task<int> RelinkUnambiguousReferencesAsync(
        OblifyDbContext db,
        IReadOnlyCollection<Track> scannedTracks,
        CancellationToken cancellationToken)
    {
        var relinked = 0;
        foreach (var scanned in scannedTracks)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Metadata is the only durable identity available in older saved rows.
            // Re-link only when this exact metadata tuple identifies one library file;
            // ambiguous duplicates are deliberately left untouched.
            var candidates = await db.Tracks.AsNoTracking()
                .Where(track => track.Title == scanned.Title &&
                    track.Artist == scanned.Artist &&
                    track.Album == scanned.Album &&
                    track.Genre == scanned.Genre)
                .Select(track => track.Id)
                .Take(2)
                .ToListAsync(cancellationToken);
            if (candidates.Count != 1 || candidates[0] != scanned.Id)
                continue;

            var orphanFavorites = await db.TrackFavorites
                .Where(favorite => favorite.TrackTitle == scanned.Title &&
                    favorite.TrackArtist == scanned.Artist &&
                    favorite.TrackAlbum == scanned.Album &&
                    favorite.TrackGenre == scanned.Genre &&
                    !db.Tracks.Any(track => track.Id == favorite.TrackId))
                .Select(favorite => favorite.TrackId)
                .Take(2)
                .ToListAsync(cancellationToken);

            // A favorite is a set keyed by TrackId. Do not overwrite an already
            // favorited current track or collapse multiple ambiguous orphan rows.
            if (orphanFavorites.Count == 1 &&
                !await db.TrackFavorites.AnyAsync(favorite => favorite.TrackId == scanned.Id, cancellationToken))
            {
                var oldId = orphanFavorites[0];
                relinked += await db.TrackFavorites
                    .Where(favorite => favorite.TrackId == oldId)
                    .ExecuteUpdateAsync(update => update
                        .SetProperty(favorite => favorite.TrackId, scanned.Id), cancellationToken);
            }

            var orphanPlaylistEntries = await db.PlaylistTracks
                .Where(entry => entry.TrackTitle == scanned.Title &&
                    entry.TrackArtist == scanned.Artist &&
                    entry.TrackAlbum == scanned.Album &&
                    entry.TrackGenre == scanned.Genre &&
                    !db.Tracks.Any(track => track.Id == entry.TrackId))
                .Select(entry => new { entry.PlaylistId, entry.TrackId })
                .ToListAsync(cancellationToken);

            foreach (var orphan in orphanPlaylistEntries)
            {
                var alreadyPresent = await db.PlaylistTracks.AnyAsync(entry =>
                    entry.PlaylistId == orphan.PlaylistId && entry.TrackId == scanned.Id, cancellationToken);
                if (alreadyPresent) continue;

                relinked += await db.PlaylistTracks
                    .Where(entry => entry.PlaylistId == orphan.PlaylistId && entry.TrackId == orphan.TrackId)
                    .ExecuteUpdateAsync(update => update
                        .SetProperty(entry => entry.TrackId, scanned.Id), cancellationToken);
            }
        }

        return relinked;
    }

    private static bool IsPathInsideFolder(string filePath, string folderPath)
    {
        try
        {
            var relative = Path.GetRelativePath(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(folderPath)),
                Path.GetFullPath(filePath));
            return !Path.IsPathRooted(relative) &&
                   !string.Equals(relative, "..", StringComparison.Ordinal) &&
                   !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
                   !relative.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal);
        }
        catch (ArgumentException) { return false; }
        catch (IOException) { return false; }
    }
}
