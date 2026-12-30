using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using OBLIFY.App.Services;
using OBLIFY.Core.Models;
using OBLIFY.Infrastructure.Database;
using Xunit;

namespace OBLIFY.Infrastructure.Tests;

public sealed class UserMusicDataServiceTests
{
    [Fact]
    public async Task FavoritesAreIdempotentAndIndependentOfTrackMetadata()
    {
        await using var database = new TestDatabase();
        var track = CreateTrack();
        await using (var db = database.CreateDbContext())
        {
            db.Tracks.Add(track);
            await db.SaveChangesAsync();
        }

        var service = new UserMusicDataService(new TestDbContextFactory(database.Options));
        await service.SetFavoriteAsync(track.Id, true);
        await service.SetFavoriteAsync(track.Id, true);
        Assert.Single(await service.GetFavoritesAsync());

        await service.SetFavoriteAsync(track.Id, false);
        Assert.Empty(await service.GetFavoritesAsync());
        await using var verify = database.CreateDbContext();
        Assert.True(await verify.Tracks.AnyAsync(x => x.Id == track.Id));
    }

    [Fact]
    public async Task FavoritesSurviveTrackDeletionAndCanStillBeRemoved()
    {
        await using var database = new TestDatabase();
        var track = CreateTrack();
        await using (var db = database.CreateDbContext())
        {
            db.Tracks.Add(track);
            await db.SaveChangesAsync();
        }

        var service = new UserMusicDataService(new TestDbContextFactory(database.Options));
        await service.SetFavoriteAsync(track.Id, true);
        await using (var db = database.CreateDbContext())
        {
            db.Tracks.Remove(await db.Tracks.SingleAsync(item => item.Id == track.Id));
            await db.SaveChangesAsync();
        }

        var favorite = Assert.Single(await service.GetFavoritesAsync());
        Assert.Equal(track.Id, favorite.Id);
        Assert.Equal(track.Title, favorite.Title);
        Assert.Equal(track.Artist, favorite.Artist);
        Assert.Empty(favorite.FilePath);

        await service.SetFavoriteAsync(track.Id, false);
        Assert.Empty(await service.GetFavoritesAsync());
    }

    [Fact]
    public async Task DatabaseBackupCreatesConsistentReadableSqliteSnapshot()
    {
        await using var database = new TestDatabase();
        var track = CreateTrack();
        await using (var db = database.CreateDbContext())
        {
            db.Tracks.Add(track);
            await db.SaveChangesAsync();
        }

        var backupDirectory = Path.Combine(Path.GetTempPath(), "OBLIFY-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var service = new DatabaseBackupService(
                new TestDbContextFactory(database.Options),
                NullLogger<DatabaseBackupService>.Instance);

            var backupPath = await service.CreateBackupAsync(backupDirectory);

            Assert.True(File.Exists(backupPath));
            await using (var backup = new SqliteConnection(
                new SqliteConnectionStringBuilder { DataSource = backupPath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
            {
                await backup.OpenAsync();
                await using var command = backup.CreateCommand();
                command.CommandText = "SELECT COUNT(*) FROM \"Tracks\";";
                Assert.Equal(1L, (long)(await command.ExecuteScalarAsync())!);
                command.CommandText = "PRAGMA integrity_check;";
                Assert.Equal("ok", await command.ExecuteScalarAsync());
            }
        }
        finally
        {
            if (Directory.Exists(backupDirectory))
                Directory.Delete(backupDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task DatabaseRestoreReplacesDataAndCreatesSafetyBackup()
    {
        var directory = Path.Combine(Path.GetTempPath(), "OBLIFY-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var databasePath = Path.Combine(directory, "oblify.db");
        var backupDirectory = Path.Combine(directory, "backups");
        try
        {
            var options = new DbContextOptionsBuilder<OblifyDbContext>()
                .UseSqlite($"Data Source={databasePath};Pooling=False")
                .Options;
            var originalTrack = CreateTrack();
            await using (var db = new OblifyDbContext(options))
            {
                await db.Database.EnsureCreatedAsync();
                db.Tracks.Add(originalTrack);
                await db.SaveChangesAsync();
            }

            var service = new DatabaseBackupService(
                new TestDbContextFactory(options),
                NullLogger<DatabaseBackupService>.Instance);
            var backupPath = await service.CreateBackupAsync(backupDirectory);

            await using (var db = new OblifyDbContext(options))
            {
                var track = await db.Tracks.SingleAsync();
                db.Entry(track).Property(item => item.Title).CurrentValue = "Changed after backup";
                await db.SaveChangesAsync();
            }

            await Assert.ThrowsAsync<InvalidOperationException>(() => service.RestoreBackupAsync(databasePath));

            var safetyBackupPath = await service.RestoreBackupAsync(backupPath);
            Assert.True(File.Exists(safetyBackupPath));

            await using var verify = new OblifyDbContext(options);
            Assert.Equal(originalTrack.Title, (await verify.Tracks.SingleAsync()).Title);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task HistoryPageFiltersAndPaginatesInDatabase()
    {
        await using var database = new TestDatabase();
        var firstTrack = CreateTrack();
        var secondTrack = CreateTrack() with
        {
            FilePath = "/music/second.flac",
            Title = "Second track",
            Artist = "Other Artist"
        };
        await using (var db = database.CreateDbContext())
        {
            db.Tracks.AddRange(firstTrack, secondTrack);
            await db.SaveChangesAsync();
        }

        var service = new UserMusicDataService(new TestDbContextFactory(database.Options));
        var playedAt = DateTimeOffset.UtcNow.AddHours(-3);
        for (var index = 0; index < 65; index++)
            await service.RecordPlayAsync(firstTrack.Id, playedAt.AddMinutes(index), TimeSpan.FromMinutes(1), false);
        await service.RecordPlayAsync(secondTrack.Id, playedAt.AddDays(-2), TimeSpan.FromMinutes(2), true);

        var firstPage = await service.GetHistoryPageAsync(0, 20, "Favorite");
        Assert.Equal(65, firstPage.TotalCount);
        Assert.Equal(1, firstPage.UniqueTrackCount);
        Assert.Equal(65 * 60_000, firstPage.TotalListenedMilliseconds);
        Assert.Equal(20, firstPage.Entries.Count);
        Assert.Equal(0, firstPage.PageIndex);
        Assert.Equal(firstPage.Entries.OrderByDescending(item => item.PlayedAtUtc).First().Id,
            firstPage.Entries[0].Id);

        var lastPage = await service.GetHistoryPageAsync(99, 20, "Favorite");
        Assert.Equal(3, lastPage.PageIndex);
        Assert.Equal(5, lastPage.Entries.Count);
        Assert.Equal(4, lastPage.PageCount);
    }

    [Fact]
    public async Task HistorySearchUsesFtsPrefixesAndTracksHistoryChanges()
    {
        await using var database = new TestDatabase();
        var track = CreateTrack();
        await using (var db = database.CreateDbContext())
        {
            db.Tracks.Add(track);
            await db.SaveChangesAsync();
        }

        var service = new UserMusicDataService(new TestDbContextFactory(database.Options));
        await service.RecordPlayAsync(track.Id, DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1), false);

        var prefixMatches = await service.GetHistoryPageAsync(0, 20, "favor");
        Assert.Equal(1, prefixMatches.TotalCount);

        await using (var db = database.CreateDbContext())
        {
            var entry = await db.ListeningHistory.SingleAsync();
            db.Entry(entry).Property(item => item.TrackTitle).CurrentValue = "Renamed recording";
            await db.SaveChangesAsync();
        }

        Assert.Equal(0, (await service.GetHistoryPageAsync(0, 20, "favor")).TotalCount);
        Assert.Equal(1, (await service.GetHistoryPageAsync(0, 20, "renam")).TotalCount);

        await using (var db = database.CreateDbContext())
        {
            db.ListeningHistory.Remove(await db.ListeningHistory.SingleAsync());
            await db.SaveChangesAsync();
        }

        Assert.Equal(0, (await service.GetHistoryPageAsync(0, 20, "renam")).TotalCount);
    }

    [Fact]
    public async Task HistoryIsNewestFirstAndPlayerStateRoundTripsSafely()
    {
        await using var database = new TestDatabase();
        var track = CreateTrack();
        await using (var db = database.CreateDbContext())
        {
            db.Tracks.Add(track);
            await db.SaveChangesAsync();
        }

        var service = new UserMusicDataService(new TestDbContextFactory(database.Options));
        var first = DateTimeOffset.UtcNow.AddMinutes(-5);
        await service.RecordPlayAsync(track.Id, first, TimeSpan.FromSeconds(45), false);
        await service.RecordPlayAsync(track.Id, first.AddMinutes(1), TimeSpan.FromMinutes(3), true);
        var history = await service.GetHistoryAsync();
        Assert.Equal(2, history.Count);
        Assert.True(history[0].Completed);
        Assert.Equal(180_000, history[0].ListenedMilliseconds);

        var queueIds = new[] { track.Id, Guid.NewGuid() };
        await service.SavePlayerStateAsync(queueIds, track.Id, 1, TimeSpan.FromSeconds(32), 75, true, 2, audioOutputDeviceId: "test-audio-device");
        var state = await service.GetPlayerStateAsync();
        Assert.Equal(queueIds, UserMusicDataService.DeserializeQueueIds(state.QueueTrackIdsJson));
        Assert.Equal(track.Id, state.CurrentTrackId);
        Assert.Equal(1, state.CurrentQueueIndex);
        Assert.Equal(32_000, state.PositionMilliseconds);
        Assert.Equal(75, state.VolumePercent);
        Assert.True(state.ShuffleEnabled);
        Assert.Equal(2, state.RepeatMode);
        Assert.Equal("test-audio-device", state.AudioOutputDeviceId);
        Assert.Empty(UserMusicDataService.DeserializeQueueIds("{invalid"));
    }

    [Fact]
    public async Task StatisticsAggregatePlaysTracksArtistsAndDailyActivity()
    {
        await using var database = new TestDatabase();
        var firstTrack = CreateTrack();
        var secondTrack = CreateTrack() with
        {
            FilePath = "/music/second.flac",
            Title = "Second",
            Artist = "test artist"
        };
        await using (var db = database.CreateDbContext())
        {
            db.Tracks.AddRange(firstTrack, secondTrack);
            await db.SaveChangesAsync();
        }

        var service = new UserMusicDataService(new TestDbContextFactory(database.Options));
        var playedAt = DateTimeOffset.UtcNow.AddHours(-2);
        await service.RecordPlayAsync(firstTrack.Id, playedAt, TimeSpan.FromMinutes(3), true);
        await service.RecordPlayAsync(firstTrack.Id, playedAt.AddMinutes(10), TimeSpan.FromMinutes(2), false);
        await service.RecordPlayAsync(secondTrack.Id, playedAt.AddMinutes(20), TimeSpan.FromMinutes(1), true);

        var statistics = await service.GetStatisticsAsync();
        Assert.Equal(3, statistics.TotalPlays);
        Assert.Equal(2, statistics.UniqueTracks);
        Assert.Equal(360_000, statistics.TotalListenedMilliseconds);
        Assert.Equal(2, statistics.TopTracks[0].PlayCount);
        Assert.Equal(3, statistics.TopArtists.Single().PlayCount);
        Assert.Single(statistics.DailyActivity);
        Assert.Equal(3, statistics.DailyActivity[0].PlayCount);
    }

    [Fact]
    public async Task ListeningHistoryAndAggregatesSurviveTrackDeletion()
    {
        await using var database = new TestDatabase();
        var track = CreateTrack() with { Genre = "Ambient" };
        await using (var db = database.CreateDbContext())
        {
            db.Tracks.Add(track);
            await db.SaveChangesAsync();
        }

        var service = new UserMusicDataService(new TestDbContextFactory(database.Options));
        var playedAt = DateTimeOffset.UtcNow.AddMinutes(-10);
        await service.RecordPlayAsync(track.Id, playedAt, TimeSpan.FromMinutes(2), true);

        await using (var db = database.CreateDbContext())
        {
            db.Tracks.Remove(await db.Tracks.SingleAsync(x => x.Id == track.Id));
            await db.SaveChangesAsync();
        }

        var history = await service.GetHistoryAsync();
        var entry = Assert.Single(history);
        Assert.Null(entry.Track);
        Assert.Null(entry.TrackId);
        Assert.Equal(track.Title, entry.DisplayTitle);
        Assert.Equal(track.Artist, entry.DisplayArtist);
        Assert.Equal(track.Album, entry.DisplayAlbum);
        Assert.Equal("Ambient", entry.TrackGenre);

        var statistics = await service.GetStatisticsAsync();
        Assert.Equal(1, statistics.TotalPlays);
        Assert.Equal(1, statistics.UniqueTracks);
        Assert.Equal(track.Title, Assert.Single(statistics.TopTracks).Track.Title);
        Assert.Equal(track.Artist, Assert.Single(statistics.TopArtists).Artist);

        var wrapped = await service.GetWrappedAsync(playedAt.AddHours(-1), playedAt.AddHours(1));
        Assert.Equal(1, wrapped.TotalPlays);
        Assert.Equal(1, wrapped.UniqueTracks);
        Assert.Equal(track.Title, Assert.Single(wrapped.TopTracks).Track.Title);
        Assert.Equal(track.Artist, Assert.Single(wrapped.TopArtists).Artist);
        Assert.Equal("Ambient", Assert.Single(wrapped.TopGenres).Genre);
    }

    [Fact]
    public async Task WrappedAggregatesPeriodAndExcludesBoundaryEntries()
    {
        await using var database = new TestDatabase();
        var firstTrack = CreateTrack() with { Genre = "Electronic" };
        var secondTrack = CreateTrack() with
        {
            FilePath = "/music/second.flac",
            Title = "Second",
            Artist = "Another Artist",
            Album = "Second Album",
            Genre = "Ambient"
        };
        await using (var db = database.CreateDbContext())
        {
            db.Tracks.AddRange(firstTrack, secondTrack);
            await db.SaveChangesAsync();
        }

        var service = new UserMusicDataService(new TestDbContextFactory(database.Options));
        var start = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
        var end = start.AddMonths(1);
        await service.RecordPlayAsync(firstTrack.Id, start.AddDays(2), TimeSpan.FromMinutes(4), true);
        await service.RecordPlayAsync(firstTrack.Id, start.AddDays(3), TimeSpan.FromMinutes(2), false);
        await service.RecordPlayAsync(secondTrack.Id, start.AddDays(4), TimeSpan.FromMinutes(1), true);
        await service.RecordPlayAsync(secondTrack.Id, end, TimeSpan.FromMinutes(9), true);

        var wrapped = await service.GetWrappedAsync(start, end);
        Assert.Equal(3, wrapped.TotalPlays);
        Assert.Equal(2, wrapped.UniqueTracks);
        Assert.Equal(2, wrapped.UniqueArtists);
        Assert.Equal(420_000, wrapped.TotalListenedMilliseconds);
        Assert.Equal(2, wrapped.CompletedPlays);
        Assert.Equal(2, wrapped.TopTracks[0].PlayCount);
        Assert.Equal(2, wrapped.TopGenres.Single(x => x.Genre == "Electronic").PlayCount);
        Assert.Equal(2, wrapped.TopAlbums.Count);
        Assert.NotNull(wrapped.PeakDay);
    }


    [Fact]
    public async Task MusicCalendarAggregatesLocalDaysAndUniqueTracks()
    {
        await using var database = new TestDatabase();
        var firstTrack = CreateTrack();
        var secondTrack = CreateTrack() with
        {
            FilePath = "/music/second-calendar.flac",
            Title = "Second calendar track",
            Artist = "Another Artist"
        };
        await using (var db = database.CreateDbContext())
        {
            db.Tracks.AddRange(firstTrack, secondTrack);
            await db.SaveChangesAsync();
        }

        var service = new UserMusicDataService(new TestDbContextFactory(database.Options));
        var localDay = DateOnly.FromDateTime(DateTime.Now);
        var localMidday = localDay.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Local);
        var playedAt = new DateTimeOffset(localMidday).ToUniversalTime();
        await service.RecordPlayAsync(firstTrack.Id, playedAt, TimeSpan.FromMinutes(2), false);
        await service.RecordPlayAsync(firstTrack.Id, playedAt.AddMinutes(10), TimeSpan.FromMinutes(3), false);
        await service.RecordPlayAsync(secondTrack.Id, playedAt.AddMinutes(20), TimeSpan.FromMinutes(1), true);

        var days = await service.GetCalendarMonthAsync(localDay.Year, localDay.Month);
        var day = Assert.Single(days);
        Assert.Equal(localDay, day.Date);
        Assert.Equal(3, day.PlayCount);
        Assert.Equal(2, day.UniqueTracks);
        Assert.Equal(360_000, day.ListenedMilliseconds);
    }

    private static Track CreateTrack() => new()
    {
        FilePath = "/music/favorite.flac",
        Title = "Favorite",
        Artist = "Test Artist",
        Album = "Test Album"
    };

    private sealed class TestDatabase : IAsyncDisposable
    {
        private readonly SqliteConnection _connection = new("Data Source=:memory:");
        public DbContextOptions<OblifyDbContext> Options { get; }

        public TestDatabase()
        {
            _connection.Open();
            Options = new DbContextOptionsBuilder<OblifyDbContext>().UseSqlite(_connection).Options;
            using var db = CreateDbContext();
            db.Database.EnsureCreated();
            db.Database.ExecuteSqlRaw("""
                CREATE VIRTUAL TABLE "ListeningHistoryFts" USING fts5(
                    "HistoryId" UNINDEXED, "TrackTitle", "TrackArtist", "TrackAlbum",
                    tokenize = 'unicode61 remove_diacritics 2'
                );
                CREATE TRIGGER "TR_ListeningHistory_Fts_Insert"
                AFTER INSERT ON "ListeningHistory"
                BEGIN
                    INSERT INTO "ListeningHistoryFts"("HistoryId", "TrackTitle", "TrackArtist", "TrackAlbum")
                    VALUES (CAST(new."Id" AS TEXT), new."TrackTitle", new."TrackArtist", new."TrackAlbum");
                END;
                CREATE TRIGGER "TR_ListeningHistory_Fts_Delete"
                AFTER DELETE ON "ListeningHistory"
                BEGIN
                    DELETE FROM "ListeningHistoryFts" WHERE "HistoryId" = CAST(old."Id" AS TEXT);
                END;
                CREATE TRIGGER "TR_ListeningHistory_Fts_Update"
                AFTER UPDATE OF "TrackTitle", "TrackArtist", "TrackAlbum" ON "ListeningHistory"
                BEGIN
                    DELETE FROM "ListeningHistoryFts" WHERE "HistoryId" = CAST(old."Id" AS TEXT);
                    INSERT INTO "ListeningHistoryFts"("HistoryId", "TrackTitle", "TrackArtist", "TrackAlbum")
                    VALUES (CAST(new."Id" AS TEXT), new."TrackTitle", new."TrackArtist", new."TrackAlbum");
                END;
                """);
        }

        public OblifyDbContext CreateDbContext() => new(Options);
        public ValueTask DisposeAsync() => _connection.DisposeAsync();
    }

    private sealed class TestDbContextFactory(DbContextOptions<OblifyDbContext> options)
        : IDbContextFactory<OblifyDbContext>
    {
        public OblifyDbContext CreateDbContext() => new(options);
        public Task<OblifyDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(CreateDbContext());
        }
    }
}
