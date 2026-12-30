namespace OBLIFY.Core.Models;

public sealed record ListeningHistoryEntry
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid? TrackId { get; init; }
    public string TrackTitle { get; init; } = string.Empty;
    public string TrackArtist { get; init; } = string.Empty;
    public string TrackAlbum { get; init; } = string.Empty;
    public string? TrackGenre { get; init; }
    public string? TrackFilePath { get; init; }
    public string DisplayTitle => Track?.Title ?? (string.IsNullOrWhiteSpace(TrackTitle) ? "Unavailable track" : TrackTitle);
    public string DisplayArtist => Track?.Artist ?? TrackArtist;
    public string DisplayAlbum => Track?.Album ?? TrackAlbum;
    public DateTimeOffset PlayedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public long ListenedMilliseconds { get; init; }
    public bool Completed { get; init; }
    public Track? Track { get; init; }
}
