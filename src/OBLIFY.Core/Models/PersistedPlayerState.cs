namespace OBLIFY.Core.Models;

/// <summary>Serialized playback session restored without automatically starting audio.</summary>
public sealed record PersistedPlayerState
{
    public int Id { get; init; } = 1;
    public string QueueTrackIdsJson { get; init; } = "[]";
    public Guid? CurrentTrackId { get; init; }
    public int CurrentQueueIndex { get; init; } = -1;
    public long PositionMilliseconds { get; init; }
    public double VolumePercent { get; init; } = 100;
    public bool ShuffleEnabled { get; init; }
    public int RepeatMode { get; init; }
    public string? AudioOutputDeviceId { get; init; }
    public DateTimeOffset UpdatedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}
