namespace OBLIFY.Core.Models;

/// <summary>A local folder registered as a source for the music library.</summary>
public sealed record LibraryFolder
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string Path { get; init; }
    public required string DisplayName { get; init; }
    public DateTimeOffset DateAddedUtc { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastScannedUtc { get; init; }
}
