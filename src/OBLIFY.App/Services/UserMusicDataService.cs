using System.Data.Common;
using System.Globalization;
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
        var favorites = await db.TrackFavorites.AsNoTracking().ToListAsync(cancellationToken);
        var ids = favorites.Select(item => item.TrackId).ToArray();
        var tracks = await db.Tracks.AsNoTracking().Where(track => ids.Contains(track.Id))
            .ToDictionaryAsync(track => track.Id, cancellationToken);
        return favorites.OrderByDescending(item => item.AddedAtUtc)
            .Select(item => item with { Track = tracks.GetValueOrDefault(item.TrackId) })
            .Select(item => item.DisplayTrack)
            .ToList();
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
        if (isFavorite && !exists) throw new KeyNotFoundException("Track was not found in the library.");
        var favorite = await db.TrackFavorites.FindAsync([trackId], cancellationToken);
        if (isFavorite && favorite is null)
        {
            var track = await db.Tracks.AsNoTracking().SingleAsync(item => item.Id == trackId, cancellationToken);
            db.TrackFavorites.Add(new TrackFavorite
            {
                TrackId = trackId,
                TrackTitle = track.Title,
                TrackArtist = track.Artist,
                TrackAlbum = track.Album,
                TrackGenre = track.Genre,
                TrackFilePath = Path.GetFullPath(track.FilePath)
            });
        }
        else if (!isFavorite && favorite is not null)
            db.TrackFavorites.Remove(favorite);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task RecordPlayAsync(Guid trackId, DateTimeOffset playedAtUtc, TimeSpan listened, bool completed,
        CancellationToken cancellationToken = default)
    {
        if (listened < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(listened));
        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var track = await db.Tracks.AsNoTracking().SingleOrDefaultAsync(x => x.Id == trackId, cancellationToken);
        if (track is not null)
            await RecordPlayAsync(track, playedAtUtc, listened, completed, cancellationToken);
    }

    public async Task RecordPlayAsync(Track track, DateTimeOffset playedAtUtc, TimeSpan listened, bool completed,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(track);
        if (listened < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(listened));
        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var libraryTrackExists = await db.Tracks.AnyAsync(x => x.Id == track.Id, cancellationToken);
        db.ListeningHistory.Add(new ListeningHistoryEntry
        {
            TrackId = libraryTrackExists ? track.Id : null,
            TrackTitle = track.Title,
            TrackArtist = track.Artist,
            TrackAlbum = track.Album,
            TrackGenre = track.Genre,
            TrackFilePath = Path.GetFullPath(track.FilePath),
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
        return await db.ListeningHistory
            .FromSqlInterpolated($"SELECT * FROM \"ListeningHistory\" ORDER BY \"PlayedAtUtc\" DESC, \"Id\" DESC LIMIT {limit}")
            .AsNoTracking().Include(x => x.Track)
            .ToListAsync(cancellationToken);
    }

    public async Task<ListeningHistoryPage> GetHistoryPageAsync(int pageIndex, int pageSize = 50,
        string? searchText = null, DateOnly? fromDate = null, DateOnly? toDate = null,
        CancellationToken cancellationToken = default)
    {
        if (pageIndex < 0) throw new ArgumentOutOfRangeException(nameof(pageIndex));
        if (pageSize is < 10 or > 200) throw new ArgumentOutOfRangeException(nameof(pageSize));
        if (fromDate is not null && toDate is not null && fromDate > toDate)
            throw new ArgumentException("The start date must not be after the end date.");

        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var normalizedSearch = searchText?.Trim();
        var ftsQuery = BuildHistorySearchQuery(normalizedSearch);
        IQueryable<ListeningHistoryEntry> query = string.IsNullOrEmpty(ftsQuery)
            ? db.ListeningHistory.AsNoTracking()
            : db.ListeningHistory.FromSqlInterpolated($"""
                SELECT h.* FROM "ListeningHistory" AS h
                WHERE EXISTS (
                    SELECT 1 FROM "ListeningHistoryFts"
                    WHERE "HistoryId" = CAST(h."Id" AS TEXT) AND "ListeningHistoryFts" MATCH {ftsQuery}
                )
                """).AsNoTracking();
        if (!string.IsNullOrEmpty(normalizedSearch) && string.IsNullOrEmpty(ftsQuery))
            query = query.Where(entry => entry.TrackTitle.Contains(normalizedSearch) ||
                entry.TrackArtist.Contains(normalizedSearch) || entry.TrackAlbum.Contains(normalizedSearch));
        if (fromDate is not null)
        {
            var localStart = DateTime.SpecifyKind(fromDate.Value.ToDateTime(TimeOnly.MinValue), DateTimeKind.Local);
            var startUtc = new DateTimeOffset(localStart.ToUniversalTime(), TimeSpan.Zero);
            query = query.Where(entry => entry.PlayedAtUtc >= startUtc);
        }
        if (toDate is not null)
        {
            var localEnd = DateTime.SpecifyKind(toDate.Value.AddDays(1).ToDateTime(TimeOnly.MinValue), DateTimeKind.Local);
            var endUtc = new DateTimeOffset(localEnd.ToUniversalTime(), TimeSpan.Zero);
            query = query.Where(entry => entry.PlayedAtUtc < endUtc);
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var totalListened = await query.Select(entry => (long?)entry.ListenedMilliseconds)
            .SumAsync(cancellationToken) ?? 0;
        var uniqueTrackCount = await query
            .Select(entry => new
            {
                entry.TrackId,
                Title = entry.TrackId == null ? entry.TrackTitle : string.Empty,
                Artist = entry.TrackId == null ? entry.TrackArtist : string.Empty,
                Album = entry.TrackId == null ? entry.TrackAlbum : string.Empty
            })
            .Distinct().CountAsync(cancellationToken);

        var safePageIndex = Math.Min(pageIndex, totalCount == 0 ? 0 : (totalCount - 1) / pageSize);
        // SQLite cannot translate DateTimeOffset ORDER BY; use parameterized SQL for the page.
        var sqlConditions = new List<string>();
        var sqlParameters = new List<object>();
        if (fromDate is not null)
        {
            var localStart = DateTime.SpecifyKind(fromDate.Value.ToDateTime(TimeOnly.MinValue), DateTimeKind.Local);
            sqlConditions.Add($"\"PlayedAtUtc\" >= {{{sqlParameters.Count}}}");
            sqlParameters.Add(new DateTimeOffset(localStart.ToUniversalTime(), TimeSpan.Zero));
        }
        if (toDate is not null)
        {
            var localEnd = DateTime.SpecifyKind(toDate.Value.AddDays(1).ToDateTime(TimeOnly.MinValue), DateTimeKind.Local);
            sqlConditions.Add($"\"PlayedAtUtc\" < {{{sqlParameters.Count}}}");
            sqlParameters.Add(new DateTimeOffset(localEnd.ToUniversalTime(), TimeSpan.Zero));
        }
        if (!string.IsNullOrEmpty(ftsQuery))
        {
            sqlConditions.Add($"EXISTS (SELECT 1 FROM \"ListeningHistoryFts\" WHERE \"HistoryId\" = CAST(\"ListeningHistory\".\"Id\" AS TEXT) AND \"ListeningHistoryFts\" MATCH {{{sqlParameters.Count}}})");
            sqlParameters.Add(ftsQuery);
        }
        else if (!string.IsNullOrEmpty(normalizedSearch))
        {
            sqlConditions.Add($"(instr(\"TrackTitle\", {{{sqlParameters.Count}}}) > 0 OR instr(\"TrackArtist\", {{{sqlParameters.Count}}}) > 0 OR instr(\"TrackAlbum\", {{{sqlParameters.Count}}}) > 0)");
            sqlParameters.Add(normalizedSearch);
        }
        var whereSql = sqlConditions.Count == 0 ? "1 = 1" : string.Join(" AND ", sqlConditions);
        var limitIndex = sqlParameters.Count;
        sqlParameters.Add(pageSize);
        var offsetIndex = sqlParameters.Count;
        sqlParameters.Add(safePageIndex * pageSize);
        var pageSql = $"SELECT * FROM \"ListeningHistory\" WHERE {whereSql} ORDER BY \"PlayedAtUtc\" DESC, \"Id\" DESC LIMIT {{{limitIndex}}} OFFSET {{{offsetIndex}}}";
        var entries = await db.ListeningHistory.FromSqlRaw(pageSql, sqlParameters.ToArray())
            .AsNoTracking().Include(entry => entry.Track)
            .ToListAsync(cancellationToken);

        return new ListeningHistoryPage(entries, totalCount, uniqueTrackCount,
            Math.Max(0, totalListened), safePageIndex, pageSize);
    }


    public async Task<IReadOnlyList<CalendarDayStat>> GetCalendarMonthAsync(int year, int month,
        CancellationToken cancellationToken = default)
    {
        if (year is < 1 or > 9999) throw new ArgumentOutOfRangeException(nameof(year));
        if (month is < 1 or > 12) throw new ArgumentOutOfRangeException(nameof(month));
        var localStart = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Unspecified);
        var localEnd = localStart.AddMonths(1);
        var startUtc = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(localStart, TimeZoneInfo.Local), TimeSpan.Zero);
        var endUtc = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(localEnd, TimeZoneInfo.Local), TimeSpan.Zero);

        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText = """
                SELECT date("PlayedAtUtc", 'localtime'),
                       COUNT(*),
                       SUM(CASE WHEN "ListenedMilliseconds" > 0 THEN "ListenedMilliseconds" ELSE 0 END),
                       COUNT(DISTINCT CASE
                           WHEN "TrackId" IS NOT NULL THEN 'id:' || CAST("TrackId" AS TEXT)
                           ELSE 'snapshot:' || lower(trim("TrackTitle")) || char(31) ||
                                lower(trim("TrackArtist")) || char(31) || lower(trim("TrackAlbum"))
                       END)
                FROM "ListeningHistory"
                WHERE "PlayedAtUtc" >= @startUtc AND "PlayedAtUtc" < @endUtc
                GROUP BY date("PlayedAtUtc", 'localtime')
                ORDER BY 1;
                """;
            var startParameter = command.CreateParameter();
            startParameter.ParameterName = "@startUtc";
            startParameter.Value = startUtc;
            command.Parameters.Add(startParameter);
            var endParameter = command.CreateParameter();
            endParameter.ParameterName = "@endUtc";
            endParameter.Value = endUtc;
            command.Parameters.Add(endParameter);

            var days = new List<CalendarDayStat>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                days.Add(new CalendarDayStat(
                    DateOnly.ParseExact(reader.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                    checked((int)Math.Min(reader.GetInt64(1), int.MaxValue)),
                    Math.Max(0, reader.GetInt64(2)),
                    checked((int)Math.Min(reader.GetInt64(3), int.MaxValue))));
            return days;
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    public async Task<MusicStatisticsSnapshot> GetStatisticsAsync(int topLimit = 10,
        int activityDays = 30, CancellationToken cancellationToken = default)
    {
        if (topLimit is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(topLimit));
        if (activityDays is < 7 or > 366) throw new ArgumentOutOfRangeException(nameof(activityDays));

        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            var connection = db.Database.GetDbConnection();
            const string identityExpression = """
                CASE
                    WHEN h."TrackId" IS NOT NULL THEN 'id:' || CAST(h."TrackId" AS TEXT)
                    ELSE 'snapshot:' || lower(trim(h."TrackTitle")) || char(31) ||
                         lower(trim(h."TrackArtist")) || char(31) || lower(trim(h."TrackAlbum"))
                END
                """;

            await using var summaryCommand = connection.CreateCommand();
            summaryCommand.CommandText = $"""
                SELECT
                    COUNT(*),
                    COALESCE(SUM(CASE WHEN "ListenedMilliseconds" > 0 THEN "ListenedMilliseconds" ELSE 0 END), 0),
                    COUNT(DISTINCT {identityExpression})
                FROM "ListeningHistory" AS h;
                """;
            await using var summaryReader = await summaryCommand.ExecuteReaderAsync(cancellationToken);
            if (!await summaryReader.ReadAsync(cancellationToken))
                throw new InvalidOperationException("Statistics summary query returned no row.");
            var totalPlays = checked((int)Math.Min(summaryReader.GetInt64(0), int.MaxValue));
            var totalListened = Math.Max(0, summaryReader.GetInt64(1));
            var uniqueTrackCount = checked((int)Math.Min(summaryReader.GetInt64(2), int.MaxValue));
            await summaryReader.DisposeAsync();

            // Track ranking is grouped and limited in SQLite; only the final top N rows
            // cross the database boundary, even for libraries with millions of plays.
            await using var tracksCommand = connection.CreateCommand();
            tracksCommand.CommandText = $"""
                WITH ranked AS (
                    SELECT
                        {identityExpression} AS "Identity",
                        MAX(h."TrackId") AS "TrackId",
                        MAX(COALESCE(t."Title", h."TrackTitle")) AS "Title",
                        MAX(COALESCE(t."Artist", h."TrackArtist")) AS "Artist",
                        MAX(COALESCE(t."Album", h."TrackAlbum")) AS "Album",
                        MAX(COALESCE(t."Genre", h."TrackGenre")) AS "Genre",
                        COUNT(*) AS "PlayCount",
                        SUM(CASE WHEN h."ListenedMilliseconds" > 0 THEN h."ListenedMilliseconds" ELSE 0 END) AS "ListenedMilliseconds"
                    FROM "ListeningHistory" AS h
                    LEFT JOIN "Tracks" AS t ON t."Id" = h."TrackId"
                    GROUP BY "Identity"
                )
                SELECT "TrackId", "Title", "Artist", "Album", "Genre", "PlayCount", "ListenedMilliseconds"
                FROM ranked
                ORDER BY "PlayCount" DESC, "ListenedMilliseconds" DESC, "Title" COLLATE NOCASE
                LIMIT @limit;
                """;
            var trackLimit = tracksCommand.CreateParameter();
            trackLimit.ParameterName = "@limit";
            trackLimit.Value = topLimit;
            tracksCommand.Parameters.Add(trackLimit);

            var topTracks = new List<TrackListeningStat>();
            await using (var reader = await tracksCommand.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    var id = reader.IsDBNull(0) || !Guid.TryParse(reader.GetString(0), out var parsedId)
                        ? Guid.Empty : parsedId;
                    var track = new Track
                    {
                        Id = id,
                        FilePath = string.Empty,
                        Title = reader.IsDBNull(1) ? "Unavailable track" : reader.GetString(1),
                        Artist = reader.IsDBNull(2) ? "Unknown Artist" : reader.GetString(2),
                        Album = reader.IsDBNull(3) ? "Unknown Album" : reader.GetString(3),
                        Genre = reader.IsDBNull(4) ? null : reader.GetString(4)
                    };
                    topTracks.Add(new TrackListeningStat(track,
                        checked((int)Math.Min(reader.GetInt64(5), int.MaxValue)),
                        Math.Max(0, reader.GetInt64(6))));
                }
            }

            await using var artistsCommand = connection.CreateCommand();
            artistsCommand.CommandText = """
                SELECT
                    COALESCE(NULLIF(trim(COALESCE(t."Artist", h."TrackArtist")), ''), 'Unknown Artist') AS "Artist",
                    COUNT(*) AS "PlayCount",
                    SUM(CASE WHEN h."ListenedMilliseconds" > 0 THEN h."ListenedMilliseconds" ELSE 0 END) AS "ListenedMilliseconds"
                FROM "ListeningHistory" AS h
                LEFT JOIN "Tracks" AS t ON t."Id" = h."TrackId"
                GROUP BY "Artist" COLLATE NOCASE
                ORDER BY "PlayCount" DESC, "ListenedMilliseconds" DESC, "Artist" COLLATE NOCASE
                LIMIT @limit;
                """;
            var artistLimit = artistsCommand.CreateParameter();
            artistLimit.ParameterName = "@limit";
            artistLimit.Value = topLimit;
            artistsCommand.Parameters.Add(artistLimit);

            var topArtists = new List<ArtistListeningStat>();
            await using (var reader = await artistsCommand.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                    topArtists.Add(new ArtistListeningStat(reader.GetString(0),
                        checked((int)Math.Min(reader.GetInt64(1), int.MaxValue)),
                        Math.Max(0, reader.GetInt64(2))));
            }

            var sinceUtc = DateTimeOffset.UtcNow.AddDays(-activityDays);
            await using var activityCommand = connection.CreateCommand();
            activityCommand.CommandText = """
                SELECT date("PlayedAtUtc", 'localtime') AS "LocalDate",
                       COUNT(*) AS "PlayCount",
                       SUM(CASE WHEN "ListenedMilliseconds" > 0 THEN "ListenedMilliseconds" ELSE 0 END) AS "ListenedMilliseconds"
                FROM "ListeningHistory"
                WHERE "PlayedAtUtc" >= @since
                GROUP BY date("PlayedAtUtc", 'localtime')
                ORDER BY "LocalDate";
                """;
            var sinceParameter = activityCommand.CreateParameter();
            sinceParameter.ParameterName = "@since";
            sinceParameter.Value = sinceUtc;
            activityCommand.Parameters.Add(sinceParameter);

            var dailyActivity = new List<DailyListeningStat>();
            await using (var reader = await activityCommand.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    var date = DateOnly.ParseExact(reader.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture);
                    dailyActivity.Add(new DailyListeningStat(date,
                        checked((int)Math.Min(reader.GetInt64(1), int.MaxValue)),
                        Math.Max(0, reader.GetInt64(2))));
                }
            }

            return new MusicStatisticsSnapshot(totalPlays, uniqueTrackCount, totalListened,
                dailyActivity, topTracks, topArtists);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    public async Task<WrappedSnapshot> GetWrappedAsync(DateTimeOffset startUtc, DateTimeOffset endUtcExclusive,
        int topLimit = 5, CancellationToken cancellationToken = default)
    {
        if (startUtc >= endUtcExclusive) throw new ArgumentException("The period end must be after its start.", nameof(endUtcExclusive));
        if (topLimit is < 1 or > 50) throw new ArgumentOutOfRangeException(nameof(topLimit));

        startUtc = startUtc.ToUniversalTime();
        endUtcExclusive = endUtcExclusive.ToUniversalTime();

        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        // Keep the indexed UTC range predicate in SQL and project only the fields Wrapped needs.
        // Avoid materializing complete Track entities (file paths, artwork, technical metadata).
        var entries = await (
            from entry in db.ListeningHistory
                .FromSqlInterpolated($"SELECT * FROM \"ListeningHistory\" WHERE \"PlayedAtUtc\" >= {startUtc} AND \"PlayedAtUtc\" < {endUtcExclusive}")
                .AsNoTracking()
            join track in db.Tracks.AsNoTracking() on entry.TrackId equals track.Id into trackJoin
            from track in trackJoin.DefaultIfEmpty()
            select new
            {
                entry.TrackId,
                entry.TrackTitle,
                entry.TrackArtist,
                entry.TrackAlbum,
                entry.TrackGenre,
                entry.PlayedAtUtc,
                entry.ListenedMilliseconds,
                entry.Completed,
                Title = track == null ? entry.TrackTitle : track.Title,
                Artist = track == null ? entry.TrackArtist : track.Artist,
                Album = track == null ? entry.TrackAlbum : track.Album,
                Genre = track == null ? entry.TrackGenre : track.Genre
            }).ToListAsync(cancellationToken);

        var trackGroups = entries.GroupBy(entry => entry.TrackId is Guid id ? $"id:{id}" :
            $"snapshot:{Normalize(entry.Title).ToUpperInvariant()}|{Normalize(entry.Artist).ToUpperInvariant()}|{Normalize(entry.Album).ToUpperInvariant()}").ToList();
        var topTracks = trackGroups
            .Select(group =>
            {
                var first = group.First();
                return new TrackListeningStat(new Track
                {
                    Id = first.TrackId ?? Guid.Empty,
                    FilePath = string.Empty,
                    Title = first.Title,
                    Artist = first.Artist,
                    Album = first.Album,
                    Genre = first.Genre
                }, group.Count(), group.Sum(entry => Math.Max(0, entry.ListenedMilliseconds)));
            })
            .OrderByDescending(item => item.PlayCount)
            .ThenByDescending(item => item.ListenedMilliseconds)
            .ThenBy(item => item.Track.Title, StringComparer.OrdinalIgnoreCase)
            .Take(topLimit)
            .ToList();

        var topArtists = entries
            .GroupBy(entry => string.IsNullOrWhiteSpace(entry.Artist) ? "Unknown Artist" : entry.Artist.Trim(),
                StringComparer.OrdinalIgnoreCase)
            .Select(group => new ArtistListeningStat(group.Key, group.Count(),
                group.Sum(entry => Math.Max(0, entry.ListenedMilliseconds))))
            .OrderByDescending(item => item.PlayCount)
            .ThenByDescending(item => item.ListenedMilliseconds)
            .Take(topLimit)
            .ToList();

        var topAlbums = entries
            .GroupBy(entry => new
            {
                Artist = Normalize(entry.Artist).ToUpperInvariant(),
                Album = Normalize(entry.Album).ToUpperInvariant()
            })
            .Select(group =>
            {
                var first = group.First();
                return new AlbumListeningStat(
                    string.IsNullOrWhiteSpace(first.Album) ? "Unknown Album" : first.Album.Trim(),
                    string.IsNullOrWhiteSpace(first.Artist) ? "Unknown Artist" : first.Artist.Trim(),
                    group.Count(), group.Sum(entry => Math.Max(0, entry.ListenedMilliseconds)));
            })
            .OrderByDescending(item => item.PlayCount)
            .ThenByDescending(item => item.ListenedMilliseconds)
            .Take(topLimit)
            .ToList();

        var topGenres = entries
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Genre))
            .GroupBy(entry => entry.Genre!.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(group => new GenreListeningStat(group.Key, group.Count()))
            .OrderByDescending(item => item.PlayCount)
            .Take(topLimit)
            .ToList();

        var dailyGroups = entries
            .GroupBy(entry => DateOnly.FromDateTime(entry.PlayedAtUtc.ToLocalTime().DateTime))
            .Select(group => new { Date = group.Key, Count = group.Count() })
            .OrderByDescending(item => item.Count)
            .ThenBy(item => item.Date)
            .ToList();

        var peakHour = entries.Count == 0 ? (int?)null : entries
            .GroupBy(entry => entry.PlayedAtUtc.ToLocalTime().Hour)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key)
            .First().Key;

        var startLocal = TimeZoneInfo.ConvertTime(startUtc, TimeZoneInfo.Local).Date;
        var endLocalInclusive = TimeZoneInfo.ConvertTime(endUtcExclusive.AddTicks(-1), TimeZoneInfo.Local).Date;

        return new WrappedSnapshot(
            DateOnly.FromDateTime(startLocal),
            DateOnly.FromDateTime(endLocalInclusive),
            entries.Count,
            trackGroups.Count,
            entries.Select(entry => Normalize(entry.Artist))
                .Where(artist => artist.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            entries.Sum(entry => Math.Max(0, entry.ListenedMilliseconds)),
            entries.Count(entry => entry.Completed),
            dailyGroups.Count == 0 ? null : dailyGroups[0].Date,
            peakHour,
            topTracks, topArtists, topAlbums, topGenres);
    }

    private static string? BuildHistorySearchQuery(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        // Treat input as plain text, not FTS query syntax. Prefix matching keeps
        // the previous forgiving search experience while avoiding MATCH operators.
        var tokens = System.Text.RegularExpressions.Regex.Matches(value, @"[\p{L}\p{N}_]+")
            .Cast<System.Text.RegularExpressions.Match>()
            .Select(match => match.Value)
            .Where(token => token.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(12)
            .ToArray();
        return tokens.Length == 0 ? null : string.Join(" AND ", tokens.Select(token => $"\"{token.Replace("\"", "\"\"")}\"*"));
    }

    private static string Normalize(string? value) => value?.Trim() ?? string.Empty;

    public async Task<PersistedPlayerState> GetPlayerStateAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return await db.PlayerStates.AsNoTracking().SingleOrDefaultAsync(x => x.Id == 1, cancellationToken)
            ?? new PersistedPlayerState();
    }

    public async Task SavePlayerStateAsync(IEnumerable<Guid> queueTrackIds, Guid? currentTrackId, int currentQueueIndex,
        TimeSpan position, double volumePercent, bool shuffleEnabled, int repeatMode,
        CancellationToken cancellationToken = default, string? audioOutputDeviceId = null)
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
            AudioOutputDeviceId = string.IsNullOrWhiteSpace(audioOutputDeviceId) ? null : audioOutputDeviceId.Trim(),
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
