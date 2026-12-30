namespace OBLIFY.Core.Models;

public sealed record CalendarDayStat(
    DateOnly Date,
    int PlayCount,
    long ListenedMilliseconds,
    int UniqueTracks);
