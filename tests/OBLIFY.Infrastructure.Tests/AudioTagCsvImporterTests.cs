using OBLIFY.Infrastructure.Library;
using Xunit;

namespace OBLIFY.Infrastructure.Tests;

public sealed class AudioTagCsvImporterTests
{
    [Fact]
    public async Task ImportAsync_ParsesQuotedValuesAndRelativePaths()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"oblify-csv-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var csv = Path.Combine(directory, "changes.csv");
            await File.WriteAllTextAsync(csv,
                "FilePath,Title,Artist,Album,Composer,Year,TrackNumber,DiscNumber,BeatsPerMinute\n" +
                "\"music/song, one.flac\",\"A \"\"quoted\"\" title\",Artist,Album,Composer,2024,3,1,128\n");

            var rows = await new AudioTagCsvImporter().ImportAsync(csv);

            Assert.Single(rows);
            Assert.Equal(Path.Combine(directory, "music", "song, one.flac"), rows[0].FilePath);
            Assert.Equal("A \"quoted\" title", rows[0].Changes.Title);
            Assert.Equal("Composer", rows[0].Changes.Composer);
            Assert.Equal(2024u, rows[0].Changes.Year);
            Assert.Equal(128u, rows[0].Changes.BeatsPerMinute);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ImportAsync_RejectsDuplicatePathsAndUnsupportedExtensions()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"oblify-csv-paths-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var csv = Path.Combine(directory, "changes.csv");
            await File.WriteAllTextAsync(csv,
                "FilePath,Title\nsong.flac,First\n./song.flac,Second\n");
            await Assert.ThrowsAsync<FormatException>(() => new AudioTagCsvImporter().ImportAsync(csv));

            await File.WriteAllTextAsync(csv, "FilePath,Title\nclip.mp4,Video\n");
            await Assert.ThrowsAsync<FormatException>(() => new AudioTagCsvImporter().ImportAsync(csv));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ImportAsync_RejectsInvalidNumericValues()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"oblify-csv-invalid-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var csv = Path.Combine(directory, "changes.csv");
            await File.WriteAllTextAsync(csv, "FilePath,Year\nsong.flac,not-a-year\n");

            await Assert.ThrowsAsync<FormatException>(() => new AudioTagCsvImporter().ImportAsync(csv));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }
}
