using Microsoft.EntityFrameworkCore;
using OBLIFY.Core.Models;
namespace OBLIFY.Infrastructure.Database;

public sealed class OblifyDbContext(DbContextOptions<OblifyDbContext> options) : DbContext(options)
{
    public DbSet<Track> Tracks => Set<Track>();
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var track = modelBuilder.Entity<Track>();
        track.HasKey(x => x.Id);
        track.HasIndex(x => x.FilePath).IsUnique();
        track.Property(x => x.FilePath).HasMaxLength(2048).IsRequired();
        track.Property(x => x.Title).HasMaxLength(1024).IsRequired();
        track.Property(x => x.Artist).HasMaxLength(512).IsRequired();
        track.Property(x => x.Album).HasMaxLength(512).IsRequired();
    }
}
