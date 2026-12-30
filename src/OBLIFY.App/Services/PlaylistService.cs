using Microsoft.EntityFrameworkCore;
using OBLIFY.Core.Models;
using OBLIFY.Infrastructure.Database;

namespace OBLIFY.App.Services;

/// <summary>Manages persistent user playlists and their stable track ordering.</summary>
public sealed class PlaylistService(IDbContextFactory<OblifyDbContext> dbContextFactory)
{
    public async Task<IReadOnlyList<Playlist>> GetPlaylistsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Playlists.AsNoTracking()
            .OrderBy(playlist => playlist.Name)
            .ToListAsync(cancellationToken);
    }

    public async Task<Playlist?> GetPlaylistAsync(Guid playlistId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var playlist = await db.Playlists.AsNoTracking()
            .Include(item => item.Entries.OrderBy(entry => entry.Position))
            .SingleOrDefaultAsync(item => item.Id == playlistId, cancellationToken);
        if (playlist is null) return null;

        var trackIds = playlist.Entries.Select(entry => entry.TrackId).Distinct().ToArray();
        var tracks = await db.Tracks.AsNoTracking()
            .Where(track => trackIds.Contains(track.Id))
            .ToDictionaryAsync(track => track.Id, cancellationToken);
        var entries = playlist.Entries.OrderBy(entry => entry.Position)
            .Select(entry => entry with { Track = tracks.GetValueOrDefault(entry.TrackId) })
            .ToList();
        return playlist with { Entries = entries };
    }

    public async Task<Playlist> CreatePlaylistAsync(string name, string? description = null, CancellationToken cancellationToken = default)
    {
        var normalizedName = NormalizeName(name);
        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var playlist = new Playlist { Name = normalizedName, Description = NormalizeDescription(description) };
        db.Playlists.Add(playlist);
        await db.SaveChangesAsync(cancellationToken);
        return playlist;
    }

    public async Task RenamePlaylistAsync(Guid playlistId, string name, string? description = null, CancellationToken cancellationToken = default)
    {
        var normalizedName = NormalizeName(name);
        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var playlist = await db.Playlists.FindAsync([playlistId], cancellationToken)
            ?? throw new KeyNotFoundException("Playlist was not found.");
        db.Entry(playlist).CurrentValues.SetValues(playlist with
        {
            Name = normalizedName,
            Description = NormalizeDescription(description),
            DateModifiedUtc = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task DeletePlaylistAsync(Guid playlistId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var playlist = await db.Playlists.FindAsync([playlistId], cancellationToken);
        if (playlist is null) return;
        db.Playlists.Remove(playlist);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<int> AddTracksAsync(Guid playlistId, IEnumerable<Guid> trackIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(trackIds);
        var requestedIds = trackIds.Distinct().ToArray();
        if (requestedIds.Length == 0) return 0;

        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var playlist = await db.Playlists.Include(item => item.Entries)
            .SingleOrDefaultAsync(item => item.Id == playlistId, cancellationToken)
            ?? throw new KeyNotFoundException("Playlist was not found.");

        var existingIds = playlist.Entries.Select(entry => entry.TrackId).ToHashSet();
        var availableTracks = await db.Tracks.AsNoTracking()
            .Where(track => requestedIds.Contains(track.Id))
            .ToDictionaryAsync(track => track.Id, cancellationToken);
        var nextPosition = playlist.Entries.Count == 0 ? 0 : playlist.Entries.Max(entry => entry.Position) + 1;
        var added = 0;
        // Preserve the caller-provided order; SQL IN queries do not guarantee result ordering.
        foreach (var trackId in requestedIds.Where(availableTracks.ContainsKey))
        {
            if (!existingIds.Add(trackId)) continue;
            db.PlaylistTracks.Add(new PlaylistTrack
            {
                PlaylistId = playlistId,
                TrackId = trackId,
                Position = nextPosition++,
                DateAddedUtc = DateTimeOffset.UtcNow,
                TrackTitle = availableTracks[trackId].Title,
                TrackArtist = availableTracks[trackId].Artist,
                TrackAlbum = availableTracks[trackId].Album,
                TrackGenre = availableTracks[trackId].Genre,
                TrackFilePath = Path.GetFullPath(availableTracks[trackId].FilePath)
            });
            added++;
        }

        if (added > 0)
        {
            db.Entry(playlist).Property(item => item.DateModifiedUtc).CurrentValue = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
        }
        return added;
    }

    public async Task RemoveTrackAsync(Guid playlistId, Guid trackId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var entries = await db.PlaylistTracks
            .Where(entry => entry.PlaylistId == playlistId)
            .OrderBy(entry => entry.Position)
            .ToListAsync(cancellationToken);
        var removed = entries.FirstOrDefault(entry => entry.TrackId == trackId);
        if (removed is null) return;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        db.PlaylistTracks.Remove(removed);
        var remaining = entries.Where(entry => entry.TrackId != trackId).ToArray();
        for (var index = 0; index < remaining.Length; index++)
            remaining[index].Position = -index - 1;
        await db.SaveChangesAsync(cancellationToken);
        for (var index = 0; index < remaining.Length; index++)
            remaining[index].Position = index;
        await TouchPlaylistAsync(db, playlistId, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task MoveTrackAsync(Guid playlistId, Guid trackId, int newPosition, CancellationToken cancellationToken = default)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var entries = await db.PlaylistTracks
            .Where(entry => entry.PlaylistId == playlistId)
            .OrderBy(entry => entry.Position)
            .ToListAsync(cancellationToken);
        var oldPosition = entries.FindIndex(entry => entry.TrackId == trackId);
        if (oldPosition < 0) throw new KeyNotFoundException("Track is not in this playlist.");
        if (newPosition < 0 || newPosition >= entries.Count)
            throw new ArgumentOutOfRangeException(nameof(newPosition));

        var moved = entries[oldPosition];
        entries.RemoveAt(oldPosition);
        entries.Insert(newPosition, moved);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // Temporary negative positions avoid collisions in the unique ordering index.
        for (var index = 0; index < entries.Count; index++)
            entries[index].Position = -index - 1;
        await db.SaveChangesAsync(cancellationToken);
        for (var index = 0; index < entries.Count; index++)
            entries[index].Position = index;

        await TouchPlaylistAsync(db, playlistId, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task TouchPlaylistAsync(OblifyDbContext db, Guid playlistId, CancellationToken cancellationToken)
    {
        var playlist = await db.Playlists.FindAsync([playlistId], cancellationToken);
        if (playlist is not null)
            db.Entry(playlist).Property(item => item.DateModifiedUtc).CurrentValue = DateTimeOffset.UtcNow;
    }

    private static string NormalizeName(string name)
    {
        var normalized = name?.Trim();
        if (string.IsNullOrWhiteSpace(normalized))
            throw new ArgumentException("A playlist name is required.", nameof(name));
        if (normalized.Length > 128)
            throw new ArgumentException("Playlist names cannot exceed 128 characters.", nameof(name));
        return normalized;
    }

    private static string? NormalizeDescription(string? description)
    {
        var normalized = description?.Trim();
        if (normalized?.Length > 2048)
            throw new ArgumentException("Playlist descriptions cannot exceed 2048 characters.", nameof(description));
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }
}
