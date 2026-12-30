using OBLIFY.Core.Models;

namespace OBLIFY.App.Services;

public sealed record DailyListeningStat(DateOnly Date, int PlayCount, long ListenedMilliseconds);
public sealed record TrackListeningStat(Track Track, int PlayCount, long ListenedMilliseconds);
public sealed record ArtistListeningStat(string Artist, int PlayCount, long ListenedMilliseconds);
public sealed record MusicStatisticsSnapshot(
    int TotalPlays,
    int UniqueTracks,
    long TotalListenedMilliseconds,
    IReadOnlyList<DailyListeningStat> DailyActivity,
    IReadOnlyList<TrackListeningStat> TopTracks,
    IReadOnlyList<ArtistListeningStat> TopArtists);
