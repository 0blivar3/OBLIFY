namespace OBLIFY.Core.Models;

/// <summary>An ordered reference from a playlist to a library track.</summary>
public sealed record PlaylistTrack
{
    public Guid PlaylistId { get; init; }
    public Guid TrackId { get; init; }
    public int Position { get; init; }
    public DateTimeOffset DateAddedUtc { get; init; } = DateTimeOffset.UtcNow;
    public Playlist? Playlist { get; init; }
    public Track? Track { get; init; }
}
