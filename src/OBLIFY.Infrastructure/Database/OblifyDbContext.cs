using Microsoft.EntityFrameworkCore;
using OBLIFY.Core.Models;

namespace OBLIFY.Infrastructure.Database;

public sealed class OblifyDbContext(DbContextOptions<OblifyDbContext> options) : DbContext(options)
{
    public DbSet<Track> Tracks => Set<Track>();
    public DbSet<LibraryFolder> LibraryFolders => Set<LibraryFolder>();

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
    }
}
