using Microsoft.Extensions.Logging.Abstractions;
using OBLIFY.Infrastructure.Library;
using Xunit;

namespace OBLIFY.Infrastructure.Tests;

public sealed class AudioFileScannerTests
{
    [Fact]
    public async Task ScanFolder_EmptyFolder_ReturnsNoTracks()
    {
        using var folder = new TemporaryDirectory();
        var scanner = new AudioFileScanner(NullLogger<AudioFileScanner>.Instance);

        var result = await scanner.ScanFolderAsync(folder.Path, Path.Combine(folder.Path, "artwork"));

        Assert.Empty(result.Tracks);
        Assert.Equal(0, result.Failed);
    }

    [Fact]
    public async Task ScanFolder_IgnoresUnsupportedFiles()
    {
        using var folder = new TemporaryDirectory();
        Directory.CreateDirectory(Path.Combine(folder.Path, "nested"));
        await File.WriteAllTextAsync(Path.Combine(folder.Path, "notes.txt"), "not music");
        await File.WriteAllTextAsync(Path.Combine(folder.Path, "nested", "cover.png"), "not music");
        await File.WriteAllTextAsync(Path.Combine(folder.Path, "nested", "video.mp4"), "not an audio-only file");
        var scanner = new AudioFileScanner(NullLogger<AudioFileScanner>.Instance);

        var result = await scanner.ScanFolderAsync(folder.Path, Path.Combine(folder.Path, "artwork"));

        Assert.Empty(result.Tracks);
        Assert.Equal(0, result.Failed);
    }

    [Fact]
    public async Task ScanFolder_OneBrokenFile_DoesNotAbortTheScan()
    {
        using var folder = new TemporaryDirectory();
        await File.WriteAllTextAsync(Path.Combine(folder.Path, "broken.mp3"), "not an audio stream");
        await File.WriteAllTextAsync(Path.Combine(folder.Path, "also-broken.flac"), "not a FLAC stream");
        await File.WriteAllTextAsync(Path.Combine(folder.Path, "ignore.txt"), "ignored");
        var scanner = new AudioFileScanner(NullLogger<AudioFileScanner>.Instance);

        var result = await scanner.ScanFolderAsync(folder.Path, Path.Combine(folder.Path, "artwork"));

        Assert.Empty(result.Tracks);
        Assert.Equal(2, result.Failed);
        Assert.Equal(2, result.DiscoveredPaths.Count);
        Assert.Contains(Path.Combine(folder.Path, "broken.mp3"), result.DiscoveredPaths);
        Assert.Contains(Path.Combine(folder.Path, "also-broken.flac"), result.DiscoveredPaths);
        Assert.True(result.IsComplete);
    }

    [Fact]
    public async Task ScanFolder_MissingFolder_ThrowsDirectoryNotFound()
    {
        using var folder = new TemporaryDirectory();
        var missing = Path.Combine(folder.Path, "missing");
        var scanner = new AudioFileScanner(NullLogger<AudioFileScanner>.Instance);

        await Assert.ThrowsAsync<DirectoryNotFoundException>(() =>
            scanner.ScanFolderAsync(missing, Path.Combine(folder.Path, "artwork")));
    }

    [Fact]
    public async Task ScanFolder_CancelledToken_ThrowsOperationCanceled()
    {
        using var folder = new TemporaryDirectory();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var scanner = new AudioFileScanner(NullLogger<AudioFileScanner>.Instance);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            scanner.ScanFolderAsync(folder.Path, Path.Combine(folder.Path, "artwork"), cancellationToken: cancellation.Token));
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), $"oblify-tests-{Guid.NewGuid():N}");

        public TemporaryDirectory() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            if (Directory.Exists(Path))
                Directory.Delete(Path, recursive: true);
        }
    }
}
