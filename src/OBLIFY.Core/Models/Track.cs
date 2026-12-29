namespace OBLIFY.Core.Models;

public sealed record Track
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string FilePath { get; init; }
    public required string Title { get; init; }
    public string Artist { get; init; } = "Unknown Artist";
    public string Album { get; init; } = "Unknown Album";
    public string? AlbumArtist { get; init; }
    public string? Genre { get; init; }
    public int? Year { get; init; }
    public int? TrackNumber { get; init; }
    public TimeSpan Duration { get; init; }
    public string? ArtworkPath { get; init; }
    public long FileSizeBytes { get; init; }
    public int? BitrateKbps { get; init; }
    public int? SampleRateHz { get; init; }
    public int? BitDepth { get; init; }
    public DateTimeOffset DateAddedUtc { get; init; } = DateTimeOffset.UtcNow;
}
