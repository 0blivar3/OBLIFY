using OBLIFY.Infrastructure.Library;
using Xunit;

namespace OBLIFY.Infrastructure.Tests;

public sealed class AudioFileInspectorTests
{
    [Fact]
    public void InspectWaveFile_ReportsTechnicalPropertiesAndMissingEssentialTags()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"oblify-inspector-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "untagged.wav");
        try
        {
            WritePcmWave(path);
            var inspection = new AudioFileInspector().Inspect(path);

            Assert.Equal("untagged.wav", inspection.FileName);
            Assert.Equal("WAV", inspection.Container);
            Assert.Equal(new FileInfo(path).Length, inspection.FileSizeBytes);
            Assert.Equal(44_100, inspection.SampleRateHz);
            Assert.Equal(16, inspection.BitDepth);
            Assert.Equal(2, inspection.Channels);
            Assert.Equal("No essential tags", inspection.MetadataQualityStatus);
            Assert.Contains("Title", inspection.MetadataWarnings);
            Assert.Contains("Artist", inspection.MetadataWarnings);
            Assert.Contains("Album", inspection.MetadataWarnings);
            Assert.Equal("00:00:01", inspection.Duration);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Inspect_MissingFileThrowsFileNotFound()
    {
        var path = Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.wav");
        Assert.Throws<FileNotFoundException>(() => new AudioFileInspector().Inspect(path));
    }

    private static void WritePcmWave(string path)
    {
        const int sampleRate = 44_100;
        const short channels = 2;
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
