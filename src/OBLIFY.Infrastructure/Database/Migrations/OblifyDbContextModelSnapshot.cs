using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using OBLIFY.Infrastructure.Database;

#nullable disable

namespace OBLIFY.Infrastructure.Database.Migrations;

[DbContext(typeof(OblifyDbContext))]
public sealed class OblifyDbContextModelSnapshot : ModelSnapshot
{
    protected override void BuildModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasAnnotation("ProductVersion", "10.0.16");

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
