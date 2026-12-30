using Microsoft.EntityFrameworkCore;
using OBLIFY.Core.Models;

namespace OBLIFY.Infrastructure.Database;

public sealed class OblifyDbContext(DbContextOptions<OblifyDbContext> options) : DbContext(options)
{
    public DbSet<Track> Tracks => Set<Track>();
    public DbSet<LibraryFolder> LibraryFolders => Set<LibraryFolder>();
    public DbSet<Playlist> Playlists => Set<Playlist>();
    public DbSet<PlaylistTrack> PlaylistTracks => Set<PlaylistTrack>();
    public DbSet<ListeningHistoryEntry> ListeningHistory => Set<ListeningHistoryEntry>();
    public DbSet<TrackFavorite> TrackFavorites => Set<TrackFavorite>();
    public DbSet<PersistedPlayerState> PlayerStates => Set<PersistedPlayerState>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var track = modelBuilder.Entity<Track>();
        track.HasKey(x => x.Id);
        track.HasIndex(x => x.FilePath).IsUnique();
        track.Property(x => x.FilePath).HasMaxLength(2048).IsRequired();
        track.Property(x => x.Title).HasMaxLength(1024).IsRequired();
        track.Property(x => x.Artist).HasMaxLength(512).IsRequired();
        track.Property(x => x.Album).HasMaxLength(512).IsRequired();

        var folder = modelBuilder.Entity<LibraryFolder>();
        folder.HasKey(x => x.Id);
        folder.HasIndex(x => x.Path).IsUnique();
        folder.Property(x => x.Path).HasMaxLength(2048).IsRequired();
        folder.Property(x => x.DisplayName).HasMaxLength(512).IsRequired();

        var playlist = modelBuilder.Entity<Playlist>();
        playlist.HasKey(x => x.Id);
        playlist.Property(x => x.Name).HasMaxLength(128).IsRequired();
        playlist.Property(x => x.Description).HasMaxLength(2048);
        playlist.HasIndex(x => x.Name);
        playlist.HasMany(x => x.Entries).WithOne(x => x.Playlist)
            .HasForeignKey(x => x.PlaylistId).OnDelete(DeleteBehavior.Cascade);

        var playlistTrack = modelBuilder.Entity<PlaylistTrack>();
        playlistTrack.HasKey(x => new { x.PlaylistId, x.TrackId });
        playlistTrack.HasIndex(x => new { x.PlaylistId, x.Position }).IsUnique();
        playlistTrack.HasIndex(x => x.TrackId);
        playlistTrack.HasIndex(x => x.TrackFilePath);
        playlistTrack.Ignore(x => x.Track);
        playlistTrack.Ignore(x => x.DisplayTrack);

        var history = modelBuilder.Entity<ListeningHistoryEntry>();
        history.HasKey(x => x.Id);
        history.HasIndex(x => x.PlayedAtUtc);
        history.HasIndex(x => new { x.TrackId, x.PlayedAtUtc });
        history.HasIndex(x => x.TrackFilePath);
        history.HasOne(x => x.Track).WithMany().HasForeignKey(x => x.TrackId).OnDelete(DeleteBehavior.SetNull);

        var favorite = modelBuilder.Entity<TrackFavorite>();
        favorite.HasKey(x => x.TrackId);
        favorite.HasIndex(x => x.TrackFilePath);
        favorite.Ignore(x => x.Track);
        favorite.Ignore(x => x.DisplayTrack);

        var playerState = modelBuilder.Entity<PersistedPlayerState>();
        playerState.HasKey(x => x.Id);
        playerState.Property(x => x.Id).ValueGeneratedNever();
        playerState.Property(x => x.QueueTrackIdsJson).IsRequired();
        playerState.Property(x => x.AudioOutputDeviceId).HasMaxLength(1024);
    }
}
