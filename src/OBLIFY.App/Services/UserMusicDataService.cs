using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OBLIFY.Core.Models;
using OBLIFY.Infrastructure.Database;

namespace OBLIFY.App.Services;

/// <summary>Persists favorites, listening sessions and the last player session.</summary>
public sealed class UserMusicDataService(IDbContextFactory<OblifyDbContext> dbContextFactory)
{
    public async Task<IReadOnlyList<Track>> GetFavoritesAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var favorites = await db.TrackFavorites.AsNoTracking().Include(x => x.Track).ToListAsync(cancellationToken);
        return favorites.OrderByDescending(x => x.AddedAtUtc).Select(x => x.Track!).ToList();
    }

    public async Task<bool> IsFavoriteAsync(Guid trackId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await db.TrackFavorites.AnyAsync(x => x.TrackId == trackId, cancellationToken);
    }

    public async Task SetFavoriteAsync(Guid trackId, bool isFavorite, CancellationToken cancellationToken = default)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var exists = await db.Tracks.AnyAsync(x => x.Id == trackId, cancellationToken);
        if (!exists) throw new KeyNotFoundException("Track was not found in the library.");
        var favorite = await db.TrackFavorites.FindAsync([trackId], cancellationToken);
        if (isFavorite && favorite is null)
            db.TrackFavorites.Add(new TrackFavorite { TrackId = trackId });
        else if (!isFavorite && favorite is not null)
            db.TrackFavorites.Remove(favorite);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task RecordPlayAsync(Guid trackId, DateTimeOffset playedAtUtc, TimeSpan listened, bool completed,
        CancellationToken cancellationToken = default)
    {
        if (listened < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(listened));
        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        if (!await db.Tracks.AnyAsync(x => x.Id == trackId, cancellationToken)) return;
        db.ListeningHistory.Add(new ListeningHistoryEntry
        {
            TrackId = trackId,
            PlayedAtUtc = playedAtUtc.ToUniversalTime(),
            ListenedMilliseconds = (long)Math.Min(listened.TotalMilliseconds, long.MaxValue),
            Completed = completed
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ListeningHistoryEntry>> GetHistoryAsync(int limit = 200,
        CancellationToken cancellationToken = default)
    {
        if (limit is < 1 or > 5000) throw new ArgumentOutOfRangeException(nameof(limit));
        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var history = await db.ListeningHistory.AsNoTracking().Include(x => x.Track)
            .Where(x => x.Track != null).ToListAsync(cancellationToken);
        return history.OrderByDescending(x => x.PlayedAtUtc).ThenByDescending(x => x.Id)
            .Take(limit).ToList();
    }

    public async Task<MusicStatisticsSnapshot> GetStatisticsAsync(int topLimit = 10,
        int activityDays = 30, CancellationToken cancellationToken = default)
    {
        if (topLimit is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(topLimit));
        if (activityDays is < 7 or > 366) throw new ArgumentOutOfRangeException(nameof(activityDays));

        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var history = db.ListeningHistory.AsNoTracking();
        var totalPlays = await history.CountAsync(cancellationToken);
        var totalListened = await history.Select(x => (long?)x.ListenedMilliseconds)
            .SumAsync(cancellationToken) ?? 0;
        var uniqueTracks = await history.Select(x => x.TrackId).Distinct().CountAsync(cancellationToken);

        var aggregates = await history.GroupBy(x => x.TrackId)
            .Select(group => new
            {
                TrackId = group.Key,
                PlayCount = group.Count(),
                ListenedMilliseconds = group.Sum(x => x.ListenedMilliseconds)
            })
            .ToListAsync(cancellationToken);
        var aggregateIds = aggregates.Select(x => x.TrackId).ToArray();
        var tracks = await db.Tracks.AsNoTracking()
            .Where(track => aggregateIds.Contains(track.Id))
            .ToDictionaryAsync(track => track.Id, cancellationToken);

        var topTracks = aggregates
            .Where(x => tracks.ContainsKey(x.TrackId))
            .OrderByDescending(x => x.PlayCount)
            .ThenByDescending(x => x.ListenedMilliseconds)
            .Take(topLimit)
            .Select(x => new TrackListeningStat(tracks[x.TrackId], x.PlayCount, x.ListenedMilliseconds))
            .ToList();

        var topArtists = aggregates
            .Where(x => tracks.ContainsKey(x.TrackId))
            .GroupBy(x => string.IsNullOrWhiteSpace(tracks[x.TrackId].Artist) ? "Unknown Artist" : tracks[x.TrackId].Artist.Trim(),
                StringComparer.OrdinalIgnoreCase)
            .Select(group => new ArtistListeningStat(group.Key, group.Sum(x => x.PlayCount),
                group.Sum(x => x.ListenedMilliseconds)))
            .OrderByDescending(x => x.PlayCount)
            .ThenByDescending(x => x.ListenedMilliseconds)
            .Take(topLimit)
            .ToList();

        var sinceUtc = DateTimeOffset.UtcNow.AddDays(-activityDays);
        var recentEntries = await db.ListeningHistory
            .FromSqlInterpolated($"SELECT * FROM \"ListeningHistory\" WHERE \"PlayedAtUtc\" >= {sinceUtc}")
            .AsNoTracking()
            .Select(x => new { x.PlayedAtUtc, x.ListenedMilliseconds })
            .ToListAsync(cancellationToken);
        var dailyActivity = recentEntries
            .GroupBy(x => DateOnly.FromDateTime(x.PlayedAtUtc.ToLocalTime().DateTime))
            .Select(group => new DailyListeningStat(group.Key, group.Count(),
                group.Sum(x => Math.Max(0, x.ListenedMilliseconds))))
            .OrderBy(x => x.Date)
            .ToList();

        return new MusicStatisticsSnapshot(totalPlays, uniqueTracks, Math.Max(0, totalListened),
            dailyActivity, topTracks, topArtists);
    }

    public async Task<PersistedPlayerState> GetPlayerStateAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await db.PlayerStates.AsNoTracking().SingleOrDefaultAsync(x => x.Id == 1, cancellationToken)
            ?? new PersistedPlayerState();
    }

    public async Task SavePlayerStateAsync(IEnumerable<Guid> queueTrackIds, Guid? currentTrackId, int currentQueueIndex,
        TimeSpan position, double volumePercent, bool shuffleEnabled, int repeatMode,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(queueTrackIds);
        if (position < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(position));
        if (!double.IsFinite(volumePercent)) throw new ArgumentOutOfRangeException(nameof(volumePercent));
        var ids = queueTrackIds.Take(10000).ToArray();
        var json = JsonSerializer.Serialize(ids);
        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var state = await db.PlayerStates.FindAsync([1], cancellationToken);
        if (state is null)
        {
            state = new PersistedPlayerState();
            db.PlayerStates.Add(state);
        }
        db.Entry(state).CurrentValues.SetValues(state with
        {
            QueueTrackIdsJson = json,
            CurrentTrackId = currentTrackId,
            CurrentQueueIndex = currentQueueIndex,
            PositionMilliseconds = (long)Math.Min(position.TotalMilliseconds, long.MaxValue),
            VolumePercent = Math.Clamp(volumePercent, 0, 100),
            ShuffleEnabled = shuffleEnabled,
            RepeatMode = Math.Clamp(repeatMode, 0, 2),
            UpdatedAtUtc = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    public static IReadOnlyList<Guid> DeserializeQueueIds(string? json)
    {
        try
        {
            return JsonSerializer.Deserialize<Guid[]>(json ?? "[]")?.Take(10000).ToArray() ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
