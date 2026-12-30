namespace OBLIFY.Core.Models;

/// <summary>Separates user preference from scanned file metadata.</summary>
public sealed record TrackFavorite
{
    public Guid TrackId { get; init; }
    public DateTimeOffset AddedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public Track? Track { get; init; }
}
