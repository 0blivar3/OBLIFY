using OBLIFY.Core.Models;
using OBLIFY.Infrastructure.Library;
using Xunit;

namespace OBLIFY.Infrastructure.Tests;

public sealed class AudioLibraryAuditServiceTests
{
    [Fact]
    public async Task AuditAsync_FindsExactDuplicatesAndMissingMetadata()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"oblify-audit-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var first = Path.Combine(directory, "first.wav");
        var second = Path.Combine(directory, "second.wav");
        try
        {
            WritePcmWave(first);
            File.Copy(first, second);
            var tracks = new[]
            {
                new Track { FilePath = first, Title = "First" },
                new Track { FilePath = second, Title = "Second" }
            };

            var result = await new AudioLibraryAuditService().AuditAsync(tracks);

            Assert.Equal(2, result.CheckedFiles);
            Assert.Equal(1, result.DuplicateGroups);
            Assert.Equal(2, result.Issues.Count(issue => issue.Kind == LibraryIssueKind.ExactDuplicate));
            Assert.Contains(result.Issues, issue => issue.Kind == LibraryIssueKind.MissingTitle);
            Assert.Contains(result.Issues, issue => issue.Kind == LibraryIssueKind.MissingArtist);
            Assert.Contains(result.Issues, issue => issue.Kind == LibraryIssueKind.MissingAlbum);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task AuditAsync_ReusesHashCacheWhenFileMetadataIsUnchanged()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"oblify-audit-cache-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, "cached.wav");
        var cache = Path.Combine(directory, "cache", "hashes.json");
        try
        {
            WritePcmWave(file);
            var track = new Track { FilePath = file, Title = "Cached" };
            var service = new AudioLibraryAuditService(cache);

            var first = await service.AuditAsync([track]);
            var second = await service.AuditAsync([track]);

            Assert.Equal(0, first.CachedHashes);
            Assert.Equal(1, second.CachedHashes);
            Assert.True(File.Exists(cache));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task AuditAsync_DistinguishesMissingFiles()
    {
        var missing = Path.Combine(Path.GetTempPath(), $"oblify-missing-{Guid.NewGuid():N}.flac");
        var track = new Track { FilePath = missing, Title = "Missing" };

        var result = await new AudioLibraryAuditService().AuditAsync([track]);

        Assert.Equal(1, result.UnavailableFiles);
        Assert.Contains(result.Issues, issue => issue.Kind == LibraryIssueKind.MissingFile);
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
}
