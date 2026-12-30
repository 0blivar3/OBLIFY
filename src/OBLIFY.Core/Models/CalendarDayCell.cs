namespace OBLIFY.Core.Models;

public sealed record CalendarDayCell(
    DateOnly? Date,
    int PlayCount,
    int UniqueTracks,
    long ListenedMilliseconds,
    string DayLabel,
    bool IsPlaceholder = false)
{
    public double Opacity => IsPlaceholder ? 0 : 1;
    public string UniqueTracksLabel => $"{UniqueTracks} tracks";
}
