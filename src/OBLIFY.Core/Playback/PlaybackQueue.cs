using OBLIFY.Core.Enums;
using OBLIFY.Core.Models;

namespace OBLIFY.Core.Playback;

/// <summary>In-memory playback queue with sequential, cycle-based shuffle and repeat behavior.</summary>
public sealed class PlaybackQueue
{
    private readonly List<Track> _tracks = [];
    private readonly Stack<int> _shuffleHistory = [];
    private readonly List<int> _shuffleBag = [];
    private readonly Random _random;
    private bool _shuffleEnabled;
    private bool _shuffleCycleStarted;

    public PlaybackQueue(Random? random = null) => _random = random ?? Random.Shared;

    public IReadOnlyList<Track> Tracks => _tracks.AsReadOnly();
    public int CurrentIndex { get; private set; } = -1;
    public Track? Current => CurrentIndex >= 0 && CurrentIndex < _tracks.Count ? _tracks[CurrentIndex] : null;

    public bool ShuffleEnabled
    {
        get => _shuffleEnabled;
        set
        {
            if (_shuffleEnabled == value)
                return;

            _shuffleEnabled = value;
            _shuffleBag.Clear();
            _shuffleHistory.Clear();
            _shuffleCycleStarted = false;
        }
    }

    public PlaybackRepeatMode RepeatMode { get; set; }

    public void Replace(IEnumerable<Track> tracks, int startIndex = 0)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        var snapshot = tracks.ToList();
        _tracks.Clear();
        _tracks.AddRange(snapshot);
        _shuffleHistory.Clear();
        _shuffleBag.Clear();
        _shuffleCycleStarted = false;
        CurrentIndex = _tracks.Count == 0 ? -1 : Math.Clamp(startIndex, 0, _tracks.Count - 1);
    }

    public void Enqueue(Track track)
    {
        ArgumentNullException.ThrowIfNull(track);
        _tracks.Add(track);
        if (CurrentIndex < 0)
            CurrentIndex = 0;
        else if (ShuffleEnabled && _shuffleCycleStarted)
            _shuffleBag.Add(_tracks.Count - 1);
    }

    public void EnqueueRange(IEnumerable<Track> tracks)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        foreach (var track in tracks)
            Enqueue(track);
    }

    public Track? RemoveAt(int index)
    {
        if (index < 0 || index >= _tracks.Count)
            return null;

        var removed = _tracks[index];
        _tracks.RemoveAt(index);
        if (_tracks.Count == 0)
        {
            CurrentIndex = -1;
            _shuffleBag.Clear();
            _shuffleHistory.Clear();
            _shuffleCycleStarted = false;
            return removed;
        }

        if (index < CurrentIndex)
            CurrentIndex--;
        else if (index == CurrentIndex)
            CurrentIndex = Math.Min(index, _tracks.Count - 1);

        ResetShuffleState();
        return removed;
    }

    public bool Move(int oldIndex, int newIndex)
    {
        if (oldIndex < 0 || oldIndex >= _tracks.Count ||
            newIndex < 0 || newIndex >= _tracks.Count)
            return false;
        if (oldIndex == newIndex)
            return true;

        var moving = _tracks[oldIndex];
        _tracks.RemoveAt(oldIndex);
        _tracks.Insert(newIndex, moving);

        if (CurrentIndex == oldIndex)
            CurrentIndex = newIndex;
        else if (oldIndex < CurrentIndex && newIndex >= CurrentIndex)
            CurrentIndex--;
        else if (oldIndex > CurrentIndex && newIndex <= CurrentIndex)
            CurrentIndex++;

        ResetShuffleState();
        return true;
    }

    public void Clear()
    {
        _tracks.Clear();
        CurrentIndex = -1;
        ResetShuffleState();
    }

    private void ResetShuffleState()
    {
        _shuffleBag.Clear();
        _shuffleHistory.Clear();
        _shuffleCycleStarted = false;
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

        if (_shuffleBag.Count == 0)
        {
            if (_shuffleCycleStarted && RepeatMode != PlaybackRepeatMode.All)
                return -1;

            RefillShuffleBag();
            _shuffleCycleStarted = true;
        }

        if (_shuffleBag.Count == 0)
            return -1;

        var last = _shuffleBag.Count - 1;
        var nextIndex = _shuffleBag[last];
        _shuffleBag.RemoveAt(last);
        return nextIndex;
    }

    private void RefillShuffleBag()
    {
        _shuffleBag.Clear();
        _shuffleBag.AddRange(Enumerable.Range(0, _tracks.Count).Where(index => index != CurrentIndex));

        for (var index = _shuffleBag.Count - 1; index > 0; index--)
        {
            var swapIndex = _random.Next(index + 1);
            (_shuffleBag[index], _shuffleBag[swapIndex]) = (_shuffleBag[swapIndex], _shuffleBag[index]);
        }
    }
}
