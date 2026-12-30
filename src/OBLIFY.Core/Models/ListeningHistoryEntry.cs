namespace OBLIFY.Core.Models;

public sealed record ListeningHistoryEntry
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid TrackId { get; init; }
    public DateTimeOffset PlayedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public long ListenedMilliseconds { get; init; }
    public bool Completed { get; init; }
    public Track? Track { get; init; }
}
