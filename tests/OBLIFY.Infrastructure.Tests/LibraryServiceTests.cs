using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using OBLIFY.App.Services;
using OBLIFY.Core.Models;
using OBLIFY.Infrastructure.Database;
using OBLIFY.Infrastructure.Library;
using Xunit;

namespace OBLIFY.Infrastructure.Tests;

public sealed class LibraryServiceTests
{
    [Fact]
    public async Task ScanFolder_RemovesOnlyTracksConfirmedMissingByCompleteScan()
    {
        using var folder = new TemporaryDirectory();
        await using var database = new TestDatabase();
        var brokenPath = Path.Combine(folder.Path, "broken.mp3");
        var missingPath = Path.Combine(folder.Path, "missing.flac");
        await File.WriteAllTextAsync(brokenPath, "not a valid audio file");

        await using (var db = database.CreateDbContext())
        {
            db.Tracks.AddRange(
                CreateTrack(brokenPath, "Broken but present"),
                CreateTrack(missingPath, "Actually missing"));
            await db.SaveChangesAsync();
        }

        var service = database.CreateLibraryService();
        var result = await service.ScanFolderAsync(folder.Path);

        Assert.True(result.IsComplete);
        Assert.Equal(1, result.Failed);
        Assert.Equal(1, result.Removed);

        await using var verify = database.CreateDbContext();
        var remaining = await verify.Tracks.AsNoTracking().ToListAsync();
        var track = Assert.Single(remaining);
        Assert.Equal(Path.GetFullPath(brokenPath), track.FilePath);
        Assert.Equal("Broken but present", track.Title);
    }

    [Fact]
    public async Task GetTracksPageAsync_ReturnsStablePagesAndFiltersAcrossAllTracks()
    {
        using var folder = new TemporaryDirectory();
        await using var database = new TestDatabase();
        await using (var db = database.CreateDbContext())
        {
            for (var index = 0; index < 205; index++)
            {
                db.Tracks.Add(CreateTrack(
                    Path.Combine(folder.Path, $"{index:D3}.mp3"),
                    $"Track {index:D3}",
                    index % 2 == 0 ? "Even Artist" : "Odd Artist"));
            }
            await db.SaveChangesAsync();
        }

        var service = database.CreateLibraryService();
        Assert.Equal(205, await service.GetTrackCountAsync());
        var first = await service.GetTracksPageAsync(0, 100);
        var second = await service.GetTracksPageAsync(1, 100);
        var third = await service.GetTracksPageAsync(2, 100);

        Assert.Equal(100, first.Count);
        Assert.Equal(100, second.Count);
        Assert.Equal(5, third.Count);
        Assert.Empty(first.Select(track => track.Id).Intersect(second.Select(track => track.Id)));
        Assert.Equal(103, await service.GetTrackCountAsync("Even Artist"));
        Assert.All(await service.GetTracksPageAsync(0, 50, "Even Artist"),
            track => Assert.Equal("Even Artist", track.Artist));
    }

    private static Track CreateTrack(string path, string title, string artist = "Test Artist") => new()
    {
        FilePath = Path.GetFullPath(path),
        Title = title,
        Artist = artist,
        Album = "Test Album"
    };

    private sealed class TestDatabase : IAsyncDisposable
    {
        private readonly SqliteConnection _connection = new("Data Source=:memory:");
        private readonly DbContextOptions<OblifyDbContext> _options;

        public TestDatabase()
        {
            _connection.Open();
            _options = new DbContextOptionsBuilder<OblifyDbContext>()
                .UseSqlite(_connection)
                .Options;
            using var db = CreateDbContext();
            db.Database.EnsureCreated();
        }

        public OblifyDbContext CreateDbContext() => new(_options);

        public LibraryService CreateLibraryService() => new(
            new TestDbContextFactory(_options),
            new AudioFileScanner(NullLogger<AudioFileScanner>.Instance),
            NullLogger<LibraryService>.Instance);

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

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), $"oblify-library-tests-{Guid.NewGuid():N}");

        public TemporaryDirectory() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            if (Directory.Exists(Path))
                Directory.Delete(Path, recursive: true);
        }
    }
}
