using OBLIFY.Core.Models;

namespace OBLIFY.App.Services;

public sealed record AlbumListeningStat(string Album, string Artist, int PlayCount, long ListenedMilliseconds);
public sealed record GenreListeningStat(string Genre, int PlayCount);

public sealed record WrappedSnapshot(
    DateOnly PeriodStart,
    DateOnly PeriodEndInclusive,
    int TotalPlays,
    int UniqueTracks,
    int UniqueArtists,
    long TotalListenedMilliseconds,
    int CompletedPlays,
    DateOnly? PeakDay,
    int? PeakHour,
    IReadOnlyList<TrackListeningStat> TopTracks,
    IReadOnlyList<ArtistListeningStat> TopArtists,
    IReadOnlyList<AlbumListeningStat> TopAlbums,
    IReadOnlyList<GenreListeningStat> TopGenres);
