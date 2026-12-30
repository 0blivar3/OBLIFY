namespace OBLIFY.Core.Models;

/// <summary>A liked track with a metadata snapshot independent of the library.</summary>
public sealed record TrackFavorite
{
    public Guid TrackId { get; init; }
    public DateTimeOffset AddedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public string TrackTitle { get; init; } = string.Empty;
    public string TrackArtist { get; init; } = string.Empty;
    public string TrackAlbum { get; init; } = string.Empty;
    public string? TrackGenre { get; init; }
    public string? TrackFilePath { get; init; }
    public Track? Track { get; init; }
    public Track DisplayTrack => Track ?? new Track
    {
        Id = TrackId,
        FilePath = string.Empty,
        Title = string.IsNullOrWhiteSpace(TrackTitle) ? "Unavailable track" : TrackTitle,
        Artist = TrackArtist,
        Album = TrackAlbum,
        Genre = TrackGenre
    };
}
