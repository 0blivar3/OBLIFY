using Microsoft.EntityFrameworkCore;
using OBLIFY.Infrastructure.Database;

#nullable disable

namespace OBLIFY.Infrastructure.Database.Migrations;

public sealed partial class AddTrackFilePathIdentity
{
        protected override void BuildTargetModel(ModelBuilder modelBuilder)
        {
            modelBuilder.HasAnnotation("ProductVersion", "10.0.16");
    
    
            modelBuilder.Entity("OBLIFY.Core.Models.ListeningHistoryEntry", b =>
            {
                b.Property<Guid>("Id").HasColumnType("TEXT");
                b.Property<bool>("Completed").HasColumnType("INTEGER");
                b.Property<long>("ListenedMilliseconds").HasColumnType("INTEGER");
                b.Property<DateTimeOffset>("PlayedAtUtc").HasColumnType("TEXT");
                b.Property<Guid?>("TrackId").HasColumnType("TEXT");
                b.Property<string>("TrackTitle").IsRequired().HasColumnType("TEXT");
                b.Property<string>("TrackArtist").IsRequired().HasColumnType("TEXT");
                b.Property<string>("TrackAlbum").IsRequired().HasColumnType("TEXT");
                b.Property<string>("TrackGenre").HasColumnType("TEXT");
                b.Property<string>("TrackFilePath").HasColumnType("TEXT");
b.Property<string>("TrackFilePath").HasColumnType("TEXT");
                b.HasKey("Id");
                b.HasIndex("PlayedAtUtc");
                b.HasIndex("TrackFilePath");
b.HasIndex("TrackFilePath");
                b.HasIndex("TrackId", "PlayedAtUtc");
                b.ToTable("ListeningHistory");
            });
    
            modelBuilder.Entity("OBLIFY.Core.Models.PersistedPlayerState", b =>
            {
                b.Property<int>("Id").ValueGeneratedNever().HasColumnType("INTEGER");
                b.Property<Guid?>("CurrentTrackId").HasColumnType("TEXT");
                b.Property<int>("CurrentQueueIndex").HasColumnType("INTEGER");
                b.Property<double>("VolumePercent").HasColumnType("REAL");
                b.Property<long>("PositionMilliseconds").HasColumnType("INTEGER");
                b.Property<int>("RepeatMode").HasColumnType("INTEGER");
                b.Property<bool>("ShuffleEnabled").HasColumnType("INTEGER");
                b.Property<string>("QueueTrackIdsJson").IsRequired().HasColumnType("TEXT");
                b.Property<DateTimeOffset>("UpdatedAtUtc").HasColumnType("TEXT");
                b.HasKey("Id");
                b.ToTable("PlayerStates");
            });
    
            modelBuilder.Entity("OBLIFY.Core.Models.TrackFavorite", b =>
            {
                b.Property<Guid>("TrackId").HasColumnType("TEXT");
                b.Property<DateTimeOffset>("AddedAtUtc").HasColumnType("TEXT");
                b.Property<string>("TrackTitle").IsRequired().HasColumnType("TEXT");
                b.Property<string>("TrackArtist").IsRequired().HasColumnType("TEXT");
                b.Property<string>("TrackAlbum").IsRequired().HasColumnType("TEXT");
                b.Property<string>("TrackGenre").HasColumnType("TEXT");
                b.Property<string>("TrackFilePath").HasColumnType("TEXT");
b.Property<string>("TrackFilePath").HasColumnType("TEXT");
                b.HasKey("TrackId");
                b.HasIndex("TrackFilePath");
b.HasIndex("TrackFilePath");
                b.ToTable("TrackFavorites");
            });
    
            modelBuilder.Entity("OBLIFY.Core.Models.LibraryFolder", b =>
            {
                b.Property<Guid>("Id").HasColumnType("TEXT");
                b.Property<DateTimeOffset>("DateAddedUtc").HasColumnType("TEXT");
                b.Property<string>("DisplayName").IsRequired().HasMaxLength(512).HasColumnType("TEXT");
                b.Property<DateTimeOffset?>("LastScannedUtc").HasColumnType("TEXT");
                b.Property<string>("Path").IsRequired().HasMaxLength(2048).HasColumnType("TEXT");
                b.HasKey("Id");
                b.HasIndex("Path").IsUnique();
                b.ToTable("LibraryFolders");
            });
    
            modelBuilder.Entity("OBLIFY.Core.Models.Playlist", b =>
            {
                b.Property<Guid>("Id").HasColumnType("TEXT");
                b.Property<DateTimeOffset>("DateCreatedUtc").HasColumnType("TEXT");
                b.Property<DateTimeOffset>("DateModifiedUtc").HasColumnType("TEXT");
                b.Property<string>("Description").HasMaxLength(2048).HasColumnType("TEXT");
                b.Property<string>("Name").IsRequired().HasMaxLength(128).HasColumnType("TEXT");
                b.HasKey("Id");
                b.HasIndex("Name");
                b.ToTable("Playlists");
            });
    
            modelBuilder.Entity("OBLIFY.Core.Models.PlaylistTrack", b =>
            {
                b.Property<Guid>("PlaylistId").HasColumnType("TEXT");
                b.Property<Guid>("TrackId").HasColumnType("TEXT");
                b.Property<DateTimeOffset>("DateAddedUtc").HasColumnType("TEXT");
                b.Property<int>("Position").HasColumnType("INTEGER");
                b.Property<string>("TrackTitle").IsRequired().HasColumnType("TEXT");
                b.Property<string>("TrackArtist").IsRequired().HasColumnType("TEXT");
                b.Property<string>("TrackAlbum").IsRequired().HasColumnType("TEXT");
                b.Property<string>("TrackGenre").HasColumnType("TEXT");
                b.Property<string>("TrackFilePath").HasColumnType("TEXT");
b.Property<string>("TrackFilePath").HasColumnType("TEXT");
                b.HasKey("PlaylistId", "TrackId");
                b.HasIndex("PlaylistId", "Position").IsUnique();
            b.HasIndex("TrackId");
                b.HasIndex("TrackFilePath");
b.HasIndex("TrackFilePath");
                b.ToTable("PlaylistTracks");
            });
    
            modelBuilder.Entity("OBLIFY.Core.Models.ListeningHistoryEntry", b =>
            {
                b.HasOne("OBLIFY.Core.Models.Track", "Track")
                    .WithMany().HasForeignKey("TrackId").OnDelete(DeleteBehavior.SetNull);
                b.Navigation("Track");
            });
    
            modelBuilder.Entity("OBLIFY.Core.Models.PlaylistTrack", b =>
            {
                b.HasOne("OBLIFY.Core.Models.Playlist", "Playlist")
                    .WithMany("Entries").HasForeignKey("PlaylistId").OnDelete(DeleteBehavior.Cascade).IsRequired();
                b.Navigation("Playlist");
            });
    
            modelBuilder.Entity("OBLIFY.Core.Models.Playlist", b =>
            {
                b.Navigation("Entries");
            });
    
            modelBuilder.Entity("OBLIFY.Core.Models.Track", b =>
            {
                b.Property<Guid>("Id").HasColumnType("TEXT");
                b.Property<string>("Album").IsRequired().HasMaxLength(512).HasColumnType("TEXT");
                b.Property<string>("AlbumArtist").HasColumnType("TEXT");
                b.Property<string>("Artist").IsRequired().HasMaxLength(512).HasColumnType("TEXT");
                b.Property<string>("ArtworkPath").HasColumnType("TEXT");
                b.Property<int?>("BitDepth").HasColumnType("INTEGER");
                b.Property<int?>("BitrateKbps").HasColumnType("INTEGER");
                b.Property<DateTimeOffset>("DateAddedUtc").HasColumnType("TEXT");
                b.Property<TimeSpan>("Duration").HasColumnType("TEXT");
                b.Property<long>("FileSizeBytes").HasColumnType("INTEGER");
                b.Property<string>("FilePath").IsRequired().HasMaxLength(2048).HasColumnType("TEXT");
                b.Property<string>("Genre").HasColumnType("TEXT");
                b.Property<int?>("SampleRateHz").HasColumnType("INTEGER");
                b.Property<string>("Title").IsRequired().HasMaxLength(1024).HasColumnType("TEXT");
                b.Property<int?>("TrackNumber").HasColumnType("INTEGER");
                b.Property<int?>("Year").HasColumnType("INTEGER");
                b.HasKey("Id");
                b.HasIndex("FilePath").IsUnique();
                b.ToTable("Tracks");
            });
        }
}
