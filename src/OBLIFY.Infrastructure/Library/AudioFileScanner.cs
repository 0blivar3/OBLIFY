using System.Security.Cryptography;
using OBLIFY.Core.Models;
using TagLib;

namespace OBLIFY.Infrastructure.Library;

/// <summary>Scans local audio files and extracts common tags without modifying source files.</summary>
public sealed class AudioFileScanner
{
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".flac", ".wav", ".ogg", ".oga", ".opus", ".m4a", ".mp4", ".aac",
        ".wma", ".aiff", ".aif", ".ape", ".wv", ".mpc", ".tta"
    };

    public static IReadOnlyCollection<string> SupportedFileExtensions => SupportedExtensions;

    public async Task<IReadOnlyList<Track>> ScanFolderAsync(
        string folderPath,
        string artworkCacheDirectory,
        IProgress<(int Completed, int Total, string CurrentFile)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
            throw new ArgumentException("A folder path is required.", nameof(folderPath));
        if (!Directory.Exists(folderPath))
            throw new DirectoryNotFoundException($"Music folder does not exist: {folderPath}");

        Directory.CreateDirectory(artworkCacheDirectory);
        var paths = await Task.Run(() => Directory.EnumerateFiles(folderPath, "*", SearchOption.AllDirectories)
            .Where(path => SupportedExtensions.Contains(Path.GetExtension(path)))
            .ToArray(), cancellationToken);

        var tracks = new List<Track>(paths.Length);
        for (var index = 0; index < paths.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = paths[index];
            progress?.Report((index, paths.Length, Path.GetFileName(path)));

            try
            {
                var track = await Task.Run(() => ReadTrack(path, artworkCacheDirectory), cancellationToken);
                if (track is not null)
                    tracks.Add(track);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // One damaged or unsupported file must not abort the whole library scan.
            }
        }

        progress?.Report((paths.Length, paths.Length, string.Empty));
        return tracks;
    }

    private static Track? ReadTrack(string path, string artworkCacheDirectory)
    {
        var fullPath = Path.GetFullPath(path);
        using var file = TagLib.File.Create(fullPath);
        var tag = file.Tag;
        var properties = file.Properties;
        var title = FirstNonEmpty(tag.Title, Path.GetFileNameWithoutExtension(fullPath));

        var artworkPath = SaveArtwork(tag.Pictures, artworkCacheDirectory);
        var fileInfo = new FileInfo(fullPath);

        return new Track
        {
            FilePath = fullPath,
            Title = title,
            Artist = FirstNonEmpty(tag.FirstPerformer, "Unknown Artist"),
            Album = FirstNonEmpty(tag.Album, "Unknown Album"),
            AlbumArtist = FirstNonEmpty(tag.FirstAlbumArtist, null),
            Genre = FirstNonEmpty(tag.FirstGenre, null),
            Year = tag.Year is > 0 and <= int.MaxValue ? (int)tag.Year : null,
            TrackNumber = tag.Track is > 0 and <= int.MaxValue ? (int)tag.Track : null,
            Duration = properties.Duration,
            ArtworkPath = artworkPath,
            FileSizeBytes = fileInfo.Length,
            BitrateKbps = properties.AudioBitrate > 0 ? properties.AudioBitrate : null,
            SampleRateHz = properties.AudioSampleRate > 0 ? properties.AudioSampleRate : null,
            BitDepth = properties.BitsPerSample > 0 ? properties.BitsPerSample : null
        };
    }

    private static string? SaveArtwork(IPicture[] pictures, string cacheDirectory)
    {
        var picture = pictures.FirstOrDefault(item => item.Data is { Count: > 0 });
        if (picture is null)
            return null;

        var data = picture.Data.ToArray();
        var extension = picture.MimeType?.ToLowerInvariant() switch
        {
            "image/png" => ".png",
            "image/webp" => ".webp",
            "image/gif" => ".gif",
            _ => ".jpg"
        };
        var fileName = Convert.ToHexString(SHA256.HashData(data)) + extension;
        var outputPath = Path.Combine(cacheDirectory, fileName);
        if (!File.Exists(outputPath))
            System.IO.File.WriteAllBytes(outputPath, data);

        return outputPath;
    }

    private static string? FirstNonEmpty(string? value, string? fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
}
