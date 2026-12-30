using OBLIFY.Core.Models;

namespace OBLIFY.Infrastructure.Library;

/// <summary>Reads technical properties and tags from an audio file without writing to it.</summary>
public sealed class AudioFileInspector
{
    public AudioFileInspection Inspect(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("An audio file path is required.", nameof(filePath));

        var fullPath = Path.GetFullPath(filePath);
        var info = new FileInfo(fullPath);
        if (!info.Exists)
            throw new FileNotFoundException("The audio file no longer exists.", fullPath);

        using var file = TagLib.File.Create(fullPath);
        var properties = file.Properties;
        var tag = file.Tag;
        return new AudioFileInspection
        {
            FileName = info.Name,
            FilePath = fullPath,
            Container = Path.GetExtension(fullPath).TrimStart('.').ToUpperInvariant() is { Length: > 0 } extension
                ? extension : "Unknown",
            MimeType = file.MimeType ?? "Unknown",
            Duration = properties.Duration.ToString(@"hh\:mm\:ss"),
            FileSizeBytes = info.Length,
            BitrateKbps = properties.AudioBitrate > 0 ? properties.AudioBitrate : null,
            SampleRateHz = properties.AudioSampleRate > 0 ? properties.AudioSampleRate : null,
            BitDepth = properties.BitsPerSample > 0 ? properties.BitsPerSample : null,
            Channels = properties.AudioChannels > 0 ? properties.AudioChannels : null,
            Title = string.IsNullOrWhiteSpace(tag.Title) ? "—" : tag.Title,
            Artist = string.IsNullOrWhiteSpace(tag.FirstPerformer) ? "—" : tag.FirstPerformer,
            Album = string.IsNullOrWhiteSpace(tag.Album) ? "—" : tag.Album,
            Genre = string.IsNullOrWhiteSpace(tag.FirstGenre) ? "—" : tag.FirstGenre,
            Year = tag.Year > 0 ? tag.Year : null,
            TrackNumber = tag.Track > 0 ? tag.Track : null,
            ModifiedUtc = info.LastWriteTimeUtc
        };
    }
}
