namespace OBLIFY.App.Services;

public sealed record ListeningHistoryPage(
    IReadOnlyList<OBLIFY.Core.Models.ListeningHistoryEntry> Entries,
    int TotalCount,
    int UniqueTrackCount,
    long TotalListenedMilliseconds,
    int PageIndex,
    int PageSize)
{
    public int PageCount => TotalCount == 0 ? 0 : (TotalCount + PageSize - 1) / PageSize;
}
