using OBLIFY.Core.Enums;
using OBLIFY.Core.Models;

namespace OBLIFY.Core.Playback;

/// <summary>In-memory playback queue with sequential, shuffle and repeat behavior.</summary>
public sealed class PlaybackQueue
{
    private readonly List<Track> _tracks = [];
    private readonly Stack<int> _shuffleHistory = [];
    private readonly Random _random;

    public PlaybackQueue(Random? random = null) => _random = random ?? Random.Shared;

    public IReadOnlyList<Track> Tracks => _tracks.AsReadOnly();
    public int CurrentIndex { get; private set; } = -1;
    public Track? Current => CurrentIndex >= 0 && CurrentIndex < _tracks.Count ? _tracks[CurrentIndex] : null;
    public bool ShuffleEnabled { get; set; }
    public PlaybackRepeatMode RepeatMode { get; set; }

    public void Replace(IEnumerable<Track> tracks, int startIndex = 0)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        var snapshot = tracks.ToList();
        _tracks.Clear();
        _tracks.AddRange(snapshot);
        _shuffleHistory.Clear();
        CurrentIndex = _tracks.Count == 0 ? -1 : Math.Clamp(startIndex, 0, _tracks.Count - 1);
    }

    public void Enqueue(Track track)
    {
        ArgumentNullException.ThrowIfNull(track);
        _tracks.Add(track);
        if (CurrentIndex < 0)
            CurrentIndex = 0;
    }

    public Track? Next() => Advance(reachedEnd: false);

    public Track? AdvanceOnEnd() => Advance(reachedEnd: true);

    public Track? Previous()
    {
        if (_tracks.Count == 0 || CurrentIndex < 0)
            return null;

        if (ShuffleEnabled)
        {
            if (_shuffleHistory.TryPop(out var previousIndex))
                CurrentIndex = previousIndex;
            return Current;
        }

        if (CurrentIndex > 0)
            CurrentIndex--;
        else if (RepeatMode == PlaybackRepeatMode.All)
            CurrentIndex = _tracks.Count - 1;

        return Current;
    }

    private Track? Advance(bool reachedEnd)
    {
        if (_tracks.Count == 0 || CurrentIndex < 0)
            return null;

        if (reachedEnd && RepeatMode == PlaybackRepeatMode.One)
            return Current;

        var nextIndex = ShuffleEnabled ? GetShuffleIndex() : GetSequentialIndex();
        if (nextIndex < 0)
            return null;

        _shuffleHistory.Push(CurrentIndex);
        CurrentIndex = nextIndex;
        return Current;
    }

    private int GetSequentialIndex()
    {
        if (CurrentIndex + 1 < _tracks.Count)
            return CurrentIndex + 1;

        return RepeatMode == PlaybackRepeatMode.All ? 0 : -1;
    }

    private int GetShuffleIndex()
    {
        if (_tracks.Count == 1)
            return RepeatMode == PlaybackRepeatMode.All ? CurrentIndex : -1;

        var candidates = Enumerable.Range(0, _tracks.Count)
            .Where(index => index != CurrentIndex)
            .ToArray();

        return candidates.Length == 0 ? -1 : candidates[_random.Next(candidates.Length)];
    }
}
