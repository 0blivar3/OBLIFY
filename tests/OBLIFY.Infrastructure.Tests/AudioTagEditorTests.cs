using System.Security.Cryptography;
using OBLIFY.Infrastructure.Library;
using Xunit;

namespace OBLIFY.Infrastructure.Tests;

public sealed class AudioTagEditorTests
{
    [Fact]
    public async Task ApplyBatchAsync_RejectsFilesChangedAfterPreview()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"oblify-tag-stale-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, "track.wav");
        try
        {
            WritePcmWave(file);
            var editor = new AudioTagEditor(Path.Combine(directory, "backups"));
            var preview = editor.Preview(file, new AudioTagChanges(Title: "New title"));
            File.WriteAllBytes(file, File.ReadAllBytes(file).Concat(new byte[] { 0x42 }).ToArray());

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                editor.ApplyBatchAsync([preview], new AudioTagChanges(Title: "New title")));
            Assert.False(Directory.Exists(Path.Combine(directory, "backups")));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ApplyCsvBatchAsync_RejectsDuplicateFilePathsBeforeWriting()
    {
        var path = Path.Combine(Path.GetTempPath(), $"oblify-duplicate-{Guid.NewGuid():N}.wav");
        var rows = new[]
        {
            new AudioTagCsvRow(2, path, new AudioTagChanges(Title: "First")),
            new AudioTagCsvRow(3, path, new AudioTagChanges(Title: "Second"))
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new AudioTagEditor().ApplyCsvBatchAsync(rows));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void PreviewBatch_DoesNotModifySourceFiles()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"oblify-tag-preview-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var paths = new[] { Path.Combine(directory, "one.wav"), Path.Combine(directory, "two.wav") };
        try
        {
            foreach (var path in paths) WritePcmWave(path);
            var before = paths.Select(path => SHA256.HashData(File.ReadAllBytes(path))).ToArray();
            var editor = new AudioTagEditor(Path.Combine(directory, "backups"));

            var previews = editor.PreviewBatch(paths, new AudioTagChanges(Title: "New title", Artist: "New artist"));

            Assert.Equal(2, previews.Count);
            Assert.All(previews, preview => Assert.Equal("New title", preview.NewTitle));
            for (var index = 0; index < paths.Length; index++)
                Assert.Equal(before[index], SHA256.HashData(File.ReadAllBytes(paths[index])));
            Assert.False(Directory.Exists(Path.Combine(directory, "backups")));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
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
