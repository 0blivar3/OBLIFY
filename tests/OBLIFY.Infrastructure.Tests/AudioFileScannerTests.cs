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
    public async Task ScanFilesAsync_RefreshesOnlyRequestedFile()
    {
        using var folder = new TemporaryDirectory();
        var file = Path.Combine(folder.Path, "single.wav");
        WritePcmWave(file);
        var scanner = new AudioFileScanner(NullLogger<AudioFileScanner>.Instance);

        var tracks = await scanner.ScanFilesAsync([file], Path.Combine(folder.Path, "artwork"));

        var track = Assert.Single(tracks);
        Assert.Equal(Path.GetFullPath(file), track.FilePath);
        Assert.Equal(TimeSpan.FromSeconds(1), track.Duration);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public async Task ScanFilesAsync_MissingFileThrows()
    {
        using var folder = new TemporaryDirectory();
        var scanner = new AudioFileScanner(NullLogger<AudioFileScanner>.Instance);
        var missing = Path.Combine(folder.Path, "gone.wav");

        await Assert.ThrowsAsync<FileNotFoundException>(() =>
            scanner.ScanFilesAsync([missing], Path.Combine(folder.Path, "artwork")));
    }

    private static void WritePcmWave(string path)
    {
        const int sampleRate = 8_000;
        const short channels = 1;
        const short bitsPerSample = 16;
        const int dataLength = sampleRate * channels * (bitsPerSample / 8);
        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(36 + dataLength);
        writer.Write("WAVE"u8);
        writer.Write("fmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write(channels);
        writer.Write(sampleRate);
        writer.Write(sampleRate * channels * (bitsPerSample / 8));
        writer.Write((short)(channels * (bitsPerSample / 8)));
        writer.Write(bitsPerSample);
        writer.Write("data"u8);
        writer.Write(dataLength);
        writer.Write(new byte[dataLength]);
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
