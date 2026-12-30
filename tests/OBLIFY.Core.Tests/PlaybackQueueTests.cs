using OBLIFY.Core.Enums;
using OBLIFY.Core.Models;
using OBLIFY.Core.Playback;
using Xunit;

namespace OBLIFY.Core.Tests;

public sealed class PlaybackQueueTests
{
    private static Track CreateTrack(string title) => new()
    {
        FilePath = $"/music/{title}.flac",
        Title = title
    };

    [Fact]
    public void Next_AdvancesInOrder_AndStopsAtEnd()
    {
        var first = CreateTrack("first");
        var second = CreateTrack("second");
        var queue = new PlaybackQueue();
        queue.Replace([first, second]);

        Assert.Same(second, queue.Next());
        Assert.Null(queue.Next());
    }

    [Fact]
    public void RepeatOne_RepeatsOnlyWhenTrackEnds()
    {
        var first = CreateTrack("first");
        var second = CreateTrack("second");
        var queue = new PlaybackQueue();
        queue.Replace([first, second]);
        queue.RepeatMode = PlaybackRepeatMode.One;

        Assert.Same(first, queue.AdvanceOnEnd());
        Assert.Same(second, queue.Next());
    }

    [Fact]
    public void RepeatAll_WrapsToFirstTrack()
    {
        var first = CreateTrack("first");
        var second = CreateTrack("second");
        var queue = new PlaybackQueue();
        queue.Replace([first, second]);
        queue.RepeatMode = PlaybackRepeatMode.All;

        Assert.Same(second, queue.Next());
        Assert.Same(first, queue.Next());
    }

    [Fact]
    public void Shuffle_PreviousReturnsThePreviouslyPlayedTrack()
    {
        var tracks = new[] { CreateTrack("one"), CreateTrack("two"), CreateTrack("three") };
        var queue = new PlaybackQueue(new Random(42));
        queue.Replace(tracks);
        queue.ShuffleEnabled = true;

        var next = queue.Next();

        Assert.NotNull(next);
        Assert.NotSame(tracks[0], next);
        Assert.Same(tracks[0], queue.Previous());
    }

    [Fact]
    public void Shuffle_VisitsEveryTrackBeforeStoppingWhenRepeatIsOff()
    {
        var tracks = new[] { CreateTrack("one"), CreateTrack("two"), CreateTrack("three") };
        var queue = new PlaybackQueue(new Random(7));
        queue.Replace(tracks);
        queue.ShuffleEnabled = true;

        var second = queue.Next();
        var third = queue.Next();

        Assert.NotNull(second);
        Assert.NotNull(third);
        Assert.NotSame(tracks[0], second);
        Assert.NotSame(tracks[0], third);
        Assert.NotSame(second, third);
        Assert.Null(queue.Next());
    }

    [Fact]
    public void ShuffleWithRepeatAll_StartsANewCycleWithoutRepeatingCurrentImmediately()
    {
        var tracks = new[] { CreateTrack("one"), CreateTrack("two"), CreateTrack("three") };
        var queue = new PlaybackQueue(new Random(7));
        queue.Replace(tracks);
        queue.ShuffleEnabled = true;
        queue.RepeatMode = PlaybackRepeatMode.All;

        queue.Next();
        queue.Next();
        var currentAtCycleEnd = queue.Current;

        var firstOfNextCycle = queue.Next();

        Assert.NotNull(firstOfNextCycle);
        Assert.NotSame(currentAtCycleEnd, firstOfNextCycle);
    }

    [Fact]
    public void ShufflePreviousWithoutHistory_KeepsCurrentTrack()
    {
        var tracks = new[] { CreateTrack("one"), CreateTrack("two") };
        var queue = new PlaybackQueue(new Random(42));
        queue.Replace(tracks);
        queue.ShuffleEnabled = true;

        Assert.Same(tracks[0], queue.Previous());
    }

    [Fact]
    public void ReplaceWithCurrentTracks_PreservesQueue()
    {
        var tracks = new[] { CreateTrack("one"), CreateTrack("two") };
        var queue = new PlaybackQueue();
        queue.Replace(tracks);

        queue.Replace(queue.Tracks);

        Assert.Equal(2, queue.Tracks.Count);
        Assert.Same(tracks[0], queue.Current);
    }

    [Fact]
    public void EmptyQueue_ReturnsNull()
    {
        var queue = new PlaybackQueue();

        Assert.Null(queue.Next());
        Assert.Null(queue.Previous());
        Assert.Null(queue.AdvanceOnEnd());
    }
    [Fact]
    public void RemoveAt_AdjustsCurrentIndexAndKeepsCurrentTrack()
    {
        var tracks = new[] { CreateTrack("one"), CreateTrack("two"), CreateTrack("three") };
        var queue = new PlaybackQueue();
        queue.Replace(tracks, startIndex: 2);

        queue.RemoveAt(0);

        Assert.Same(tracks[2], queue.Current);
        Assert.Equal(1, queue.CurrentIndex);
    }

    [Fact]
    public void RemoveAtCurrent_SelectsTheNextAvailableTrack()
    {
        var tracks = new[] { CreateTrack("one"), CreateTrack("two"), CreateTrack("three") };
        var queue = new PlaybackQueue();
        queue.Replace(tracks, startIndex: 1);

        queue.RemoveAt(1);

        Assert.Same(tracks[2], queue.Current);
        Assert.Equal(1, queue.CurrentIndex);
    }

    [Fact]
    public void Move_PreservesCurrentTrackIdentity()
    {
        var tracks = new[] { CreateTrack("one"), CreateTrack("two"), CreateTrack("three"), CreateTrack("four") };
        var queue = new PlaybackQueue();
        queue.Replace(tracks, startIndex: 2);

        Assert.True(queue.Move(0, 3));

        Assert.Same(tracks[2], queue.Current);
        Assert.Equal(1, queue.CurrentIndex);
        Assert.Equal(new[] { tracks[1], tracks[2], tracks[3], tracks[0] }, queue.Tracks);
    }

    [Fact]
    public void Clear_ResetsQueueAndCurrentIndex()
    {
        var queue = new PlaybackQueue();
        queue.Replace([CreateTrack("one")]);

        queue.Clear();

        Assert.Empty(queue.Tracks);
        Assert.Null(queue.Current);
        Assert.Equal(-1, queue.CurrentIndex);
    }

}
