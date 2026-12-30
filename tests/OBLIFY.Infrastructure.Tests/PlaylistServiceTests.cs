using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using OBLIFY.App.Services;
using OBLIFY.Core.Models;
using OBLIFY.Infrastructure.Database;
using Xunit;

namespace OBLIFY.Infrastructure.Tests;

public sealed class PlaylistServiceTests
{
    [Fact]
    public async Task PlaylistSupportsAddReorderAndRemoveWithoutDuplicateEntries()
    {
        await using var database = new TestDatabase();
        var tracks = new[]
        {
            CreateTrack("First"),
            CreateTrack("Second"),
            CreateTrack("Third")
        };
        await using (var db = database.CreateDbContext())
        {
            db.Tracks.AddRange(tracks);
            await db.SaveChangesAsync();
        }

        var service = new PlaylistService(new TestDbContextFactory(database.Options));
        var playlist = await service.CreatePlaylistAsync("  Road trip  ");

        Assert.Equal("Road trip", playlist.Name);
        Assert.Equal(3, await service.AddTracksAsync(playlist.Id, tracks.Select(track => track.Id)));
        Assert.Equal(0, await service.AddTracksAsync(playlist.Id, tracks.Select(track => track.Id)));

        await service.MoveTrackAsync(playlist.Id, tracks[2].Id, 0);
        var afterMove = await service.GetPlaylistAsync(playlist.Id);
        Assert.Equal(new[] { "Third", "First", "Second" },
            afterMove!.Entries.OrderBy(entry => entry.Position).Select(entry => entry.Track!.Title));

        await service.RemoveTrackAsync(playlist.Id, tracks[0].Id);
        var afterRemove = await service.GetPlaylistAsync(playlist.Id);
        Assert.Equal(new[] { "Third", "Second" },
            afterRemove!.Entries.OrderBy(entry => entry.Position).Select(entry => entry.Track!.Title));
        Assert.Equal(new[] { 0, 1 }, afterRemove.Entries.OrderBy(entry => entry.Position).Select(entry => entry.Position));
    }

    [Fact]
    public async Task DeletingPlaylistDoesNotDeleteLibraryTracks()
    {
        await using var database = new TestDatabase();
        var track = CreateTrack("Keep me");
        await using (var db = database.CreateDbContext())
        {
            db.Tracks.Add(track);
            await db.SaveChangesAsync();
        }

        var service = new PlaylistService(new TestDbContextFactory(database.Options));
        var playlist = await service.CreatePlaylistAsync("Temporary");
        await service.AddTracksAsync(playlist.Id, [track.Id]);
        await service.DeletePlaylistAsync(playlist.Id);

        await using var verify = database.CreateDbContext();
        Assert.True(await verify.Tracks.AnyAsync(item => item.Id == track.Id));
        Assert.False(await verify.Playlists.AnyAsync(item => item.Id == playlist.Id));
    }

    [Fact]
    public async Task PlaylistEntriesSurviveDeletingTheirLibraryTracks()
    {
        await using var database = new TestDatabase();
        var track = CreateTrack("Archived track");
        await using (var db = database.CreateDbContext())
        {
            db.Tracks.Add(track);
            await db.SaveChangesAsync();
        }

        var service = new PlaylistService(new TestDbContextFactory(database.Options));
        var playlist = await service.CreatePlaylistAsync("Long term");
        await service.AddTracksAsync(playlist.Id, [track.Id]);

        await using (var db = database.CreateDbContext())
        {
            db.Tracks.Remove(await db.Tracks.SingleAsync(item => item.Id == track.Id));
            await db.SaveChangesAsync();
        }

        var reloaded = await service.GetPlaylistAsync(playlist.Id);
        var entry = Assert.Single(reloaded!.Entries);
        Assert.Equal(track.Id, entry.TrackId);
        Assert.Null(entry.Track);
        Assert.Equal("Archived track", entry.DisplayTrack.Title);
        Assert.Equal("Test Artist", entry.DisplayTrack.Artist);

        await service.RemoveTrackAsync(playlist.Id, track.Id);
        Assert.Empty((await service.GetPlaylistAsync(playlist.Id))!.Entries);
    }

    [Fact]
    public async Task MigrationsPreserveFavoritesAndPlaylistEntriesAfterTrackDeletion()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<OblifyDbContext>()
            .UseSqlite(connection)
            .Options;
        await using (var db = new OblifyDbContext(options))
        {
            var migrationsAssembly = db.GetService<IMigrationsAssembly>();
            var latestMigrationInfo = migrationsAssembly.Migrations.Last();
            var latestMigration = migrationsAssembly.CreateMigration(latestMigrationInfo.Value, db.Database.ProviderName!);
            var targetRuntimeModel = db.GetService<IModelRuntimeInitializer>()
                .Initialize(latestMigration.TargetModel, designTime: false);
            var designTimeModel = db.GetService<IDesignTimeModel>().Model;
            var differ = db.GetService<IMigrationsModelDiffer>();
            var differences = differ.GetDifferences(targetRuntimeModel.GetRelationalModel(), designTimeModel.GetRelationalModel());
            Assert.True(differences.Count == 0,
                "Latest migration model differs from runtime model: " +
                string.Join("; ", differences.Select(operation => operation switch
                {
                    AlterColumnOperation column => $"AlterColumn {column.Table}.{column.Name} type={column.ColumnType} nullable={column.IsNullable} generated={column["Sqlite:Autoincrement"]} default={column.DefaultValue ?? "<null>"} defaultSql={column.DefaultValueSql ?? "<null>"} oldType={column.OldColumn.ColumnType} oldNullable={column.OldColumn.IsNullable} oldGenerated={column.OldColumn["Sqlite:Autoincrement"]} oldDefault={column.OldColumn.DefaultValue ?? "<null>"} oldDefaultSql={column.OldColumn.DefaultValueSql ?? "<null>"} annotations={string.Join(",", column.GetAnnotations().Select(annotation => annotation.Name + "=" + annotation.Value))}",
                    CreateIndexOperation index => $"CreateIndex {index.Name} on {index.Table}({string.Join(",", index.Columns)}) unique={index.IsUnique}",
                    _ => operation.GetType().Name
                })));
            await db.Database.MigrateAsync();
        }

        var track = CreateTrack("Migrated track");
        var playlist = new Playlist { Name = "Migrated playlist" };
        await using (var db = new OblifyDbContext(options))
        {
            db.Tracks.Add(track);
            db.Playlists.Add(playlist);
            await db.SaveChangesAsync();
            // Recreate the pre-007 schema with existing rows to verify migration backfill.
            await db.Database.ExecuteSqlRawAsync("""
                DROP TABLE "TrackFavorites";
                CREATE TABLE "TrackFavorites" (
                    "TrackId" TEXT NOT NULL CONSTRAINT "PK_TrackFavorites" PRIMARY KEY,
                    "AddedAtUtc" TEXT NOT NULL,
                    CONSTRAINT "FK_TrackFavorites_Tracks_TrackId"
                        FOREIGN KEY ("TrackId") REFERENCES "Tracks" ("Id") ON DELETE CASCADE
                );
                DROP TABLE "PlaylistTracks";
                CREATE TABLE "PlaylistTracks" (
                    "PlaylistId" TEXT NOT NULL,
                    "TrackId" TEXT NOT NULL,
                    "Position" INTEGER NOT NULL,
                    "DateAddedUtc" TEXT NOT NULL,
                    CONSTRAINT "PK_PlaylistTracks" PRIMARY KEY ("PlaylistId", "TrackId"),
                    CONSTRAINT "FK_PlaylistTracks_Playlists_PlaylistId"
                        FOREIGN KEY ("PlaylistId") REFERENCES "Playlists" ("Id") ON DELETE CASCADE,
                    CONSTRAINT "FK_PlaylistTracks_Tracks_TrackId"
                        FOREIGN KEY ("TrackId") REFERENCES "Tracks" ("Id") ON DELETE CASCADE
                );
                CREATE UNIQUE INDEX "IX_PlaylistTracks_PlaylistId_Position"
                    ON "PlaylistTracks" ("PlaylistId", "Position");
                CREATE INDEX "IX_PlaylistTracks_TrackId"
                    ON "PlaylistTracks" ("TrackId");
                """);
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO \"TrackFavorites\" (\"TrackId\", \"AddedAtUtc\") VALUES ({track.Id}, {DateTimeOffset.UtcNow})");
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO \"PlaylistTracks\" (\"PlaylistId\", \"TrackId\", \"Position\", \"DateAddedUtc\") VALUES ({playlist.Id}, {track.Id}, {0}, {DateTimeOffset.UtcNow})");
            await db.Database.ExecuteSqlRawAsync("""
                DROP INDEX IF EXISTS "IX_ListeningHistory_TrackFilePath";
                ALTER TABLE "ListeningHistory" DROP COLUMN "TrackFilePath";
                """);
            await db.Database.ExecuteSqlRawAsync(
                "DELETE FROM \"__EFMigrationsHistory\" WHERE \"MigrationId\" IN ('202612300007_PreserveFavoritesAndPlaylists', '202612300008_AddTrackFilePathIdentity')");
            await db.Database.MigrateAsync();
        }

        var factory = new TestDbContextFactory(options);
        var favorites = new UserMusicDataService(factory);
        var playlists = new PlaylistService(factory);

        await using (var db = new OblifyDbContext(options))
        {
            db.Tracks.Remove(await db.Tracks.SingleAsync(item => item.Id == track.Id));
            await db.SaveChangesAsync();
        }

        Assert.Equal(track.Title, Assert.Single(await favorites.GetFavoritesAsync()).Title);
        var savedEntry = Assert.Single((await playlists.GetPlaylistAsync(playlist.Id))!.Entries);
        Assert.Equal(track.Title, savedEntry.DisplayTrack.Title);
        Assert.Null(savedEntry.Track);
    }

    private static Track CreateTrack(string title) => new()
    {
        FilePath = $"/music/{title}.flac",
        Title = title,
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
            Options = new DbContextOptionsBuilder<OblifyDbContext>()
                .UseSqlite(_connection)
                .Options;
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
