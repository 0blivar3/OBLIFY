using OBLIFY.Core.Models;
using Xunit;
namespace OBLIFY.Core.Tests;
public sealed class TrackTests
{
    [Fact]
    public void NewTrack_HasStableDefaults()
    {
        var track = new Track { FilePath = "/music/song.flac", Title = "Song" };
        Assert.NotEqual(Guid.Empty, track.Id);
        Assert.Equal("Unknown Artist", track.Artist);
        Assert.Equal("Unknown Album", track.Album);
    }
}
