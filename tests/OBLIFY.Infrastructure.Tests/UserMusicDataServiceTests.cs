using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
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
        await service.SavePlayerStateAsync(queueIds, track.Id, 1, TimeSpan.FromSeconds(32), 75, true, 2);
        var state = await service.GetPlayerStateAsync();
        Assert.Equal(queueIds, UserMusicDataService.DeserializeQueueIds(state.QueueTrackIdsJson));
        Assert.Equal(track.Id, state.CurrentTrackId);
        Assert.Equal(1, state.CurrentQueueIndex);
        Assert.Equal(32_000, state.PositionMilliseconds);
        Assert.Equal(75, state.VolumePercent);
        Assert.True(state.ShuffleEnabled);
        Assert.Equal(2, state.RepeatMode);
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
