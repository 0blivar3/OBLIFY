using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OBLIFY.Core.Models;
using OBLIFY.Infrastructure.Database;
using OBLIFY.Infrastructure.Library;

namespace OBLIFY.App.Services;

public sealed record LibraryScanResult(int Discovered, int Added, int Updated, int Moved, int Relinked, int Failed, int Removed, bool IsComplete);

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
        var moved = 0;
        var movedPaths = new List<(Guid TrackId, string OldPath, string NewPath)>();
        var discoveredPaths = new HashSet<string>(scanResult.DiscoveredPaths, PathComparer);
        var movedMatches = scanResult.IsComplete
            ? FindUnambiguousMovedTracks(existing, scannedTracks, existingByPath, discoveredPaths, normalizedPath)
            : new Dictionary<string, Track>(PathComparer);

        foreach (var scanned in scannedTracks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (existingByPath.TryGetValue(scanned.FilePath, out var current))
            {
                db.Entry(current).CurrentValues.SetValues(
                    scanned with { Id = current.Id, DateAddedUtc = current.DateAddedUtc });
                updated++;
            }
            else if (movedMatches.TryGetValue(scanned.FilePath, out current))
            {
                var oldPath = current.FilePath;
                movedPaths.Add((current.Id, oldPath, scanned.FilePath));
                existingByPath.Remove(oldPath);
                db.Entry(current).CurrentValues.SetValues(
                    scanned with { Id = current.Id, DateAddedUtc = current.DateAddedUtc });
                existingByPath[scanned.FilePath] = current;
                moved++;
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
                    discoveredPaths.Contains(current.FilePath) ||
                    otherRoots.Any(root => IsPathInsideFolder(current.FilePath, root)))
                    continue;

                db.Tracks.Remove(current);
                removed++;
            }
        }

        // Keep the scan timestamp for incremental-sync and stale-file detection.
        db.Entry(folder).Property(item => item.LastScannedUtc).CurrentValue = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        foreach (var movedPath in movedPaths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await db.TrackFavorites.Where(item => item.TrackId == movedPath.TrackId)
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.TrackFilePath, movedPath.NewPath), cancellationToken);
            await db.PlaylistTracks.Where(item => item.TrackId == movedPath.TrackId)
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.TrackFilePath, movedPath.NewPath), cancellationToken);
            await db.ListeningHistory.Where(item => item.TrackId == movedPath.TrackId)
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.TrackFilePath, movedPath.NewPath), cancellationToken);
        }
        var relinked = await RelinkUnambiguousReferencesAsync(db, scannedTracks, cancellationToken);
        logger.LogInformation(
            "Scanned {Folder}: {Discovered} audio files discovered, {Added} added, {Updated} updated, {Moved} moved files matched, {Relinked} saved references restored, {Failed} skipped.",
            normalizedPath, scanResult.DiscoveredPaths.Count, added, updated, moved, relinked, scanResult.Failed);

        return new LibraryScanResult(scanResult.DiscoveredPaths.Count, added, updated, moved, relinked, scanResult.Failed, removed, scanResult.IsComplete);
    }

    public async Task<int> RefreshTracksFromFilesAsync(
        IEnumerable<string> filePaths,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filePaths);
        var paths = filePaths.Select(Path.GetFullPath)
            .Distinct(PathComparer).ToArray();
        if (paths.Length == 0) return 0;

        var artworkDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OBLIFY", "Artwork");
        var refreshed = await scanner.ScanFilesAsync(paths, artworkDirectory, cancellationToken);
        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var normalized = new HashSet<string>(paths, PathComparer);
        var existing = await db.Tracks.Where(track => normalized.Contains(track.FilePath))
            .ToDictionaryAsync(track => track.FilePath, PathComparer, cancellationToken);

        var updated = 0;
        foreach (var scanned in refreshed)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!existing.TryGetValue(scanned.FilePath, out var current))
                continue;

            db.Entry(current).CurrentValues.SetValues(
                scanned with { Id = current.Id, DateAddedUtc = current.DateAddedUtc });
            updated++;

            await db.TrackFavorites.Where(item => item.TrackId == current.Id)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(item => item.TrackTitle, scanned.Title)
                    .SetProperty(item => item.TrackArtist, scanned.Artist)
                    .SetProperty(item => item.TrackAlbum, scanned.Album)
                    .SetProperty(item => item.TrackGenre, scanned.Genre)
                    .SetProperty(item => item.TrackFilePath, scanned.FilePath), cancellationToken);

            await db.PlaylistTracks.Where(item => item.TrackId == current.Id)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(item => item.TrackTitle, scanned.Title)
                    .SetProperty(item => item.TrackArtist, scanned.Artist)
                    .SetProperty(item => item.TrackAlbum, scanned.Album)
                    .SetProperty(item => item.TrackGenre, scanned.Genre)
                    .SetProperty(item => item.TrackFilePath, scanned.FilePath), cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Refreshed metadata for {Updated} edited audio files.", updated);
        return updated;
    }

    private readonly record struct TrackFingerprint(string Title, string Artist, string Album, long FileSizeBytes, long DurationSeconds);

    private static Dictionary<string, Track> FindUnambiguousMovedTracks(
        IReadOnlyCollection<Track> existing,
        IReadOnlyCollection<Track> scanned,
        IReadOnlyDictionary<string, Track> existingByPath,
        HashSet<string> discoveredPaths,
        string rootPath)
    {
        static TrackFingerprint? Fingerprint(Track track)
        {
            var durationSeconds = (long)Math.Round(track.Duration.TotalSeconds, MidpointRounding.AwayFromZero);
            if (track.FileSizeBytes <= 0 || durationSeconds <= 0)
                return null;

            return new TrackFingerprint(
                track.Title.Trim().ToUpperInvariant(),
                track.Artist.Trim().ToUpperInvariant(),
                track.Album.Trim().ToUpperInvariant(),
                track.FileSizeBytes,
                durationSeconds);
        }

        var oldGroups = existing
            .Where(track => IsPathInsideFolder(track.FilePath, rootPath) &&
                !discoveredPaths.Contains(track.FilePath))
            .Select(track => (Track: track, Fingerprint: Fingerprint(track)))
            .Where(item => item.Fingerprint.HasValue)
            .GroupBy(item => item.Fingerprint!.Value)
            .ToDictionary(group => group.Key, group => group.Select(item => item.Track).ToArray());

        var newGroups = scanned
            .Where(track => !existingByPath.ContainsKey(track.FilePath))
            .Select(track => (Track: track, Fingerprint: Fingerprint(track)))
            .Where(item => item.Fingerprint.HasValue)
            .GroupBy(item => item.Fingerprint!.Value)
            .ToDictionary(group => group.Key, group => group.Select(item => item.Track).ToArray());

        var matches = new Dictionary<string, Track>(PathComparer);
        foreach (var (fingerprint, oldTracks) in oldGroups)
        {
            if (oldTracks.Length != 1 ||
                !newGroups.TryGetValue(fingerprint, out var newTracks) ||
                newTracks.Length != 1)
                continue;

            matches[newTracks[0].FilePath] = oldTracks[0];
        }

        return matches;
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
            var sourcePath = Path.GetFullPath(scanned.FilePath);

            // The persisted source path survives Track deletion. Unlike tag metadata,
            // it distinguishes different files that happen to share the same tags.
            var orphanFavorites = await db.TrackFavorites
                .Where(favorite => favorite.TrackFilePath == sourcePath &&
                    !db.Tracks.Any(track => track.Id == favorite.TrackId))
                .Select(favorite => favorite.TrackId)
                .ToListAsync(cancellationToken);

            if (orphanFavorites.Count == 1 &&
                !await db.TrackFavorites.AnyAsync(favorite => favorite.TrackId == scanned.Id, cancellationToken))
            {
                var oldId = orphanFavorites[0];
                relinked += await db.TrackFavorites
                    .Where(favorite => favorite.TrackId == oldId)
                    .ExecuteUpdateAsync(update => update
                        .SetProperty(favorite => favorite.TrackId, scanned.Id)
                        .SetProperty(favorite => favorite.TrackFilePath, sourcePath), cancellationToken);
            }

            var orphanPlaylistEntries = await db.PlaylistTracks
                .Where(entry => entry.TrackFilePath == sourcePath &&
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
                        .SetProperty(entry => entry.TrackId, scanned.Id)
                        .SetProperty(entry => entry.TrackFilePath, sourcePath), cancellationToken);
            }

            // History keeps its metadata snapshot, but reconnecting TrackId restores
            // the relationship for statistics and future library operations.
            relinked += await db.ListeningHistory
                .Where(entry => entry.TrackId == null && entry.TrackFilePath == sourcePath)
                .ExecuteUpdateAsync(update => update.SetProperty(entry => entry.TrackId, (Guid?)scanned.Id),
                    cancellationToken);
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
