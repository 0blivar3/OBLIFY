using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using OBLIFY.Core.Models;
using TagLib;

namespace OBLIFY.Infrastructure.Library;

public sealed record AudioScanResult(IReadOnlyList<Track> Tracks, IReadOnlySet<string> DiscoveredPaths, int Failed, bool IsComplete);

/// <summary>Scans local audio files and extracts common tags without modifying source files.</summary>
public sealed class AudioFileScanner(ILogger<AudioFileScanner> logger)
{
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".flac", ".wav", ".ogg", ".oga", ".opus", ".m4a", ".aac",
        ".wma", ".aiff", ".aif", ".ape", ".wv", ".mpc", ".tta", ".dsf", ".dff", ".m4b", ".m4p", ".mpp"
    };

    public static IReadOnlyCollection<string> SupportedFileExtensions => SupportedExtensions;

    public async Task<AudioScanResult> ScanFolderAsync(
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
        return await Task.Run(() =>
        {
            var enumeration = EnumerateAudioFiles(folderPath, cancellationToken);
            var paths = enumeration.Paths;
            var tracks = new List<Track>(paths.Count);
            var failed = 0;

            for (var index = 0; index < paths.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var path = paths[index];
                if (index == 0 || (index + 1) % 50 == 0 || index == paths.Count - 1)
                    progress?.Report((index, paths.Count, Path.GetFileName(path)));

                try
                {
                    var track = ReadTrack(path, artworkCacheDirectory);
                    tracks.Add(track);
                }
                catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
                {
                    failed++;
                    logger.LogWarning(exception, "Could not read audio metadata from {AudioFile}.", path);
                }
            }

            progress?.Report((paths.Count, paths.Count, string.Empty));
            return new AudioScanResult(tracks, new HashSet<string>(paths, OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal), failed, enumeration.IsComplete);
        }, cancellationToken);
    }

    public async Task<IReadOnlyList<Track>> ScanFilesAsync(
        IEnumerable<string> filePaths,
        string artworkCacheDirectory,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filePaths);
        Directory.CreateDirectory(artworkCacheDirectory);
        var paths = filePaths.Select(Path.GetFullPath)
            .Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
            .ToArray();

        return await Task.Run(() =>
        {
            var tracks = new List<Track>(paths.Length);
            foreach (var path in paths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!System.IO.File.Exists(path))
                    throw new FileNotFoundException("Audio file disappeared before metadata refresh.", path);
                tracks.Add(ReadTrack(path, artworkCacheDirectory));
            }
            return (IReadOnlyList<Track>)tracks;
        }, cancellationToken).ConfigureAwait(false);
    }

    private static (List<string> Paths, bool IsComplete) EnumerateAudioFiles(string rootPath, CancellationToken cancellationToken)
    {
        var files = new List<string>();
        var isComplete = true;
        var visitedDirectories = new HashSet<string>(OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var pendingDirectories = new Stack<string>();
        pendingDirectories.Push(Path.GetFullPath(rootPath));

        while (pendingDirectories.TryPop(out var directory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!visitedDirectories.Add(directory))
                continue;

            try
            {
                foreach (var file in Directory.EnumerateFiles(directory))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (SupportedExtensions.Contains(Path.GetExtension(file)))
                        files.Add(file);
                }

                foreach (var subdirectory in Directory.EnumerateDirectories(directory))
                {
                    try
                    {
                        if ((System.IO.File.GetAttributes(subdirectory) & FileAttributes.ReparsePoint) == 0)
                            pendingDirectories.Push(subdirectory);
                    }
                    catch (IOException) { isComplete = false; }
                    catch (UnauthorizedAccessException) { isComplete = false; }
                }
            }
            catch (UnauthorizedAccessException)
            {
                // Skip folders that the current user cannot read and continue scanning the rest.
                isComplete = false;
            }
            catch (DirectoryNotFoundException)
            {
                // A removable drive or folder may disappear during a scan.
                isComplete = false;
            }
            catch (IOException)
            {
                // Skip inaccessible or transiently unavailable folders.
                isComplete = false;
            }
        }

        return (files, isComplete);
    }

    private static Track ReadTrack(string path, string artworkCacheDirectory)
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
            Title = title!,
            Artist = FirstNonEmpty(tag.FirstPerformer, "Unknown Artist")!,
            Album = FirstNonEmpty(tag.Album, "Unknown Album")!,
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
        if (!System.IO.File.Exists(outputPath))
            System.IO.File.WriteAllBytes(outputPath, data);

        return outputPath;
    }

    private static string? FirstNonEmpty(string? value, string? fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
}
