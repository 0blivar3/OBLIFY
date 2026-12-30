namespace OBLIFY.Core.Models;

public sealed record Playlist
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string Name { get; init; }
    public string? Description { get; init; }
    public DateTimeOffset DateCreatedUtc { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset DateModifiedUtc { get; init; } = DateTimeOffset.UtcNow;
    public ICollection<PlaylistTrack> Entries { get; init; } = new List<PlaylistTrack>();
}
