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
    public async Task ScanFolder_RestoresFavoritePlaylistAndHistoryByExactFilePath()
    {
        using var folder = new TemporaryDirectory();
        await using var database = new TestDatabase();
        var audioPath = Path.Combine(folder.Path, "revived.wav");
        await File.WriteAllBytesAsync(audioPath, CreateWaveFile());
        var originalTrack = CreateTrack(audioPath, "Archived title", "Archived artist");
        await using (var db = database.CreateDbContext())
        {
            db.Tracks.Add(originalTrack);
            await db.SaveChangesAsync();
        }

        var factory = new TestDbContextFactory(database.Options);
        var userData = new UserMusicDataService(factory);
        var playlists = new PlaylistService(factory);
        var playlist = await playlists.CreatePlaylistAsync("Archived playlist");
        await userData.SetFavoriteAsync(originalTrack.Id, true);
        await playlists.AddTracksAsync(playlist.Id, [originalTrack.Id]);
        await userData.RecordPlayAsync(originalTrack.Id, DateTimeOffset.UtcNow.AddMinutes(-5),
            TimeSpan.FromMinutes(2), completed: true);

        await using (var db = database.CreateDbContext())
        {
            db.Tracks.Remove(await db.Tracks.SingleAsync(track => track.Id == originalTrack.Id));
            await db.SaveChangesAsync();
        }

        var result = await database.CreateLibraryService().ScanFolderAsync(folder.Path);
        Assert.True(result.IsComplete);
        Assert.Equal(1, result.Added);
        Assert.Equal(3, result.Relinked);

        await using var verify = database.CreateDbContext();
        var restoredTrack = await verify.Tracks.SingleAsync();
        Assert.NotEqual(originalTrack.Id, restoredTrack.Id);
        Assert.Equal(Path.GetFullPath(audioPath), restoredTrack.FilePath);

        var favorite = Assert.Single(await userData.GetFavoritesAsync());
        Assert.Equal(restoredTrack.Id, favorite.Id);
        var playlistEntry = Assert.Single((await playlists.GetPlaylistAsync(playlist.Id))!.Entries);
        Assert.Equal(restoredTrack.Id, playlistEntry.TrackId);
        Assert.Equal(restoredTrack.Title, playlistEntry.DisplayTrack.Title);
        var historyEntry = Assert.Single(await userData.GetHistoryAsync());
        Assert.Equal(restoredTrack.Id, historyEntry.TrackId);
        Assert.Equal(Path.GetFullPath(audioPath), historyEntry.TrackFilePath);
    }

    [Fact]
    public async Task ScanFolder_PreservesTrackIdentityAndSavedReferencesWhenFileMoves()
    {
        using var folder = new TemporaryDirectory();
        await using var database = new TestDatabase();
        var oldDirectory = Directory.CreateDirectory(Path.Combine(folder.Path, "old")).FullName;
        var newDirectory = Directory.CreateDirectory(Path.Combine(folder.Path, "new")).FullName;
        var oldPath = Path.Combine(oldDirectory, "song.wav");
        var newPath = Path.Combine(newDirectory, "song.wav");
        await File.WriteAllBytesAsync(oldPath, CreateWaveFile());

        var library = database.CreateLibraryService();
        var initialScan = await library.ScanFolderAsync(folder.Path);
        Assert.Equal(1, initialScan.Added);

        var factory = new TestDbContextFactory(database.Options);
        var userData = new UserMusicDataService(factory);
        var playlists = new PlaylistService(factory);
        var originalTrack = await library.GetTracksAsync();
        var track = Assert.Single(originalTrack);
        var playlist = await playlists.CreatePlaylistAsync("Moved track");
        await userData.SetFavoriteAsync(track.Id, true);
        await playlists.AddTracksAsync(playlist.Id, [track.Id]);
        await userData.RecordPlayAsync(track.Id, DateTimeOffset.UtcNow.AddMinutes(-2),
            TimeSpan.FromSeconds(30), completed: false);

        File.Move(oldPath, newPath);
        var result = await library.ScanFolderAsync(folder.Path);

        Assert.True(result.IsComplete);
        Assert.Equal(1, result.Moved);
        Assert.Equal(0, result.Added);
        Assert.Equal(0, result.Removed);

        await using var verify = database.CreateDbContext();
        var persistedTrack = await verify.Tracks.SingleAsync();
        Assert.Equal(track.Id, persistedTrack.Id);
        Assert.Equal(Path.GetFullPath(newPath), persistedTrack.FilePath);

        var favorite = Assert.Single(await userData.GetFavoritesAsync());
        Assert.Equal(track.Id, favorite.Id);
        Assert.Equal(Path.GetFullPath(newPath), favorite.FilePath);

        var playlistEntry = Assert.Single((await playlists.GetPlaylistAsync(playlist.Id))!.Entries);
        Assert.Equal(track.Id, playlistEntry.TrackId);
        Assert.Equal(Path.GetFullPath(newPath), playlistEntry.TrackFilePath);

        var historyEntry = Assert.Single(await userData.GetHistoryAsync());
        Assert.Equal(track.Id, historyEntry.TrackId);
        Assert.Equal(Path.GetFullPath(newPath), historyEntry.TrackFilePath);
    }

    private static byte[] CreateWaveFile()
    {
        const int sampleRate = 8000;
        const short channels = 1;
        const short bitsPerSample = 16;
        const int dataLength = sampleRate * channels * bitsPerSample / 8;
        var data = new byte[44 + dataLength];
        static void WriteAscii(byte[] target, int offset, string value) =>
            System.Text.Encoding.ASCII.GetBytes(value).CopyTo(target, offset);
        static void WriteInt32(byte[] target, int offset, int value) =>
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(target.AsSpan(offset, 4), value);
        static void WriteInt16(byte[] target, int offset, short value) =>
            System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(target.AsSpan(offset, 2), value);

        WriteAscii(data, 0, "RIFF");
        WriteInt32(data, 4, data.Length - 8);
        WriteAscii(data, 8, "WAVE");
        WriteAscii(data, 12, "fmt ");
        WriteInt32(data, 16, 16);
        WriteInt16(data, 20, 1);
        WriteInt16(data, 22, channels);
        WriteInt32(data, 24, sampleRate);
        WriteInt32(data, 28, sampleRate * channels * bitsPerSample / 8);
        WriteInt16(data, 32, (short)(channels * bitsPerSample / 8));
        WriteInt16(data, 34, bitsPerSample);
        WriteAscii(data, 36, "data");
        WriteInt32(data, 40, dataLength);
        return data;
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
        public DbContextOptions<OblifyDbContext> Options => _options;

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
