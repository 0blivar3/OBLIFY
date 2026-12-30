using System.Security.Cryptography;
using System.Text.Json;
using OBLIFY.Core.Models;

namespace OBLIFY.Infrastructure.Library;

public enum LibraryIssueKind
{
    ExactDuplicate,
    MissingFile,
    UnreadableFile,
    MissingTitle,
    MissingArtist,
    MissingAlbum,
    MissingAlbumArtist,
    MissingGenre,
    MissingYear,
    MissingTrackNumber,
    MissingComposer,
    MissingBpm,
    MissingDiscNumber,
    MissingArtwork,
    InvalidArtwork
}

public sealed record LibraryAuditIssue(
    Guid TrackId,
    string FilePath,
    LibraryIssueKind Kind,
    string Description,
    string? ContentHash = null);

public sealed record DuplicateFileGroup(string ContentHash, IReadOnlyList<Guid> TrackIds, IReadOnlyList<string> FilePaths);

public sealed record LibraryAuditResult(
    IReadOnlyList<LibraryAuditIssue> Issues,
    int CheckedFiles,
    int UnavailableFiles,
    int DuplicateGroups,
    IReadOnlyList<DuplicateFileGroup> DuplicateFileGroups,
    int CachedHashes)
{
    public int MetadataIssues => Issues.Count(issue => issue.Kind is
        LibraryIssueKind.MissingTitle or LibraryIssueKind.MissingArtist or
        LibraryIssueKind.MissingAlbum or LibraryIssueKind.MissingAlbumArtist or
        LibraryIssueKind.MissingGenre or LibraryIssueKind.MissingYear or
        LibraryIssueKind.MissingTrackNumber or LibraryIssueKind.MissingComposer or
        LibraryIssueKind.MissingBpm or LibraryIssueKind.MissingDiscNumber or
        LibraryIssueKind.MissingArtwork or LibraryIssueKind.InvalidArtwork);
}

public sealed class AudioLibraryAuditService
{
    private sealed record CachedHash(long Length, long LastWriteUtcTicks, string Sha256);

    private readonly string _cachePath;
    private readonly SemaphoreSlim _cacheGate = new(1, 1);
    private Dictionary<string, CachedHash>? _hashCache;

    public AudioLibraryAuditService(string? cachePath = null)
    {
        _cachePath = cachePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OBLIFY", "Cache", "audio-hashes.json");
    }

    public async Task<LibraryAuditResult> AuditAsync(
        IReadOnlyCollection<Track> tracks,
        IProgress<(int Completed, int Total, string CurrentFile)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        await EnsureCacheLoadedAsync(cancellationToken).ConfigureAwait(false);

        var issues = new List<LibraryAuditIssue>();
        var hashes = new Dictionary<string, List<Track>>(StringComparer.OrdinalIgnoreCase);
        var checkedFiles = 0;
        var unavailable = 0;
        var cachedHashes = 0;
        var total = tracks.Count;

        foreach (var track in tracks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = Path.GetFullPath(track.FilePath);
            if (!File.Exists(path))
            {
                unavailable++;
                issues.Add(new(track.Id, path, LibraryIssueKind.MissingFile, "File is missing."));
                continue;
            }

            try
            {
                var (hash, wasCached) = await GetHashAsync(path, cancellationToken).ConfigureAwait(false);
                if (wasCached) cachedHashes++;
                if (!hashes.TryGetValue(hash, out var group))
                    hashes[hash] = group = [];
                group.Add(track);

                using var taggedFile = TagLib.File.Create(path);
                var tag = taggedFile.Tag;
                AddMissing(issues, track, path, string.IsNullOrWhiteSpace(tag.Title), LibraryIssueKind.MissingTitle, "Title");
                AddMissing(issues, track, path, string.IsNullOrWhiteSpace(tag.FirstPerformer), LibraryIssueKind.MissingArtist, "Artist");
                AddMissing(issues, track, path, string.IsNullOrWhiteSpace(tag.Album), LibraryIssueKind.MissingAlbum, "Album");
                AddMissing(issues, track, path, string.IsNullOrWhiteSpace(tag.FirstAlbumArtist), LibraryIssueKind.MissingAlbumArtist, "Album artist");
                AddMissing(issues, track, path, string.IsNullOrWhiteSpace(tag.FirstGenre), LibraryIssueKind.MissingGenre, "Genre");
                AddMissing(issues, track, path, tag.Year == 0, LibraryIssueKind.MissingYear, "Year");
                AddMissing(issues, track, path, tag.Track == 0, LibraryIssueKind.MissingTrackNumber, "Track number");
                AddMissing(issues, track, path, string.IsNullOrWhiteSpace(tag.FirstComposer), LibraryIssueKind.MissingComposer, "Composer");
                AddMissing(issues, track, path, tag.BeatsPerMinute == 0, LibraryIssueKind.MissingBpm, "BPM");
                AddMissing(issues, track, path, tag.Disc == 0, LibraryIssueKind.MissingDiscNumber, "Disc number");

                var pictures = tag.Pictures ?? [];
                if (pictures.Length == 0)
                {
                    issues.Add(new(track.Id, path, LibraryIssueKind.MissingArtwork, "No embedded artwork was found."));
                }
                else if (pictures.Any(picture => !IsValidArtwork(picture)))
                {
                    issues.Add(new(track.Id, path, LibraryIssueKind.InvalidArtwork,
                        "Embedded artwork has an invalid image signature, empty payload, oversized data or unsupported MIME type."));
                }

                checkedFiles++;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                               TagLib.UnsupportedFormatException or TagLib.CorruptFileException or
                                               ArgumentException or OverflowException)
            {
                unavailable++;
                issues.Add(new(track.Id, path, LibraryIssueKind.UnreadableFile,
                    $"File could not be inspected: {exception.Message}"));
            }

            progress?.Report((checkedFiles + unavailable, total, Path.GetFileName(path)));
        }

        var duplicateFileGroups = hashes
            .Where(pair => pair.Value.Count > 1)
            .Select(pair => new DuplicateFileGroup(
                pair.Key,
                pair.Value.Select(track => track.Id).ToArray(),
                pair.Value.Select(track => Path.GetFullPath(track.FilePath)).ToArray()))
            .ToArray();

        foreach (var duplicateGroup in duplicateFileGroups)
        {
            for (var index = 0; index < duplicateGroup.TrackIds.Count; index++)
            {
                issues.Add(new(duplicateGroup.TrackIds[index], duplicateGroup.FilePaths[index],
                    LibraryIssueKind.ExactDuplicate,
                    $"Identical file content found in duplicate group ({duplicateGroup.TrackIds.Count} files).",
                    duplicateGroup.ContentHash));
            }
        }

        try
        {
            await SaveCacheAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // An unavailable cache must never prevent the audit itself from completing.
        }
        catch (UnauthorizedAccessException)
        {
            // Hashes are still valid for this run; only persistence of the optional cache failed.
        }
        progress?.Report((total, total, string.Empty));
        return new LibraryAuditResult(issues, checkedFiles, unavailable,
            duplicateFileGroups.Length, duplicateFileGroups, cachedHashes);
    }

    private async Task<(string Hash, bool WasCached)> GetHashAsync(string path, CancellationToken cancellationToken)
    {
        var before = new FileInfo(path);
        var fullPath = Path.GetFullPath(path);
        var key = OperatingSystem.IsWindows() ? fullPath.ToUpperInvariant() : fullPath;

        await _cacheGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_hashCache!.TryGetValue(key, out var cached) &&
                cached.Length == before.Length &&
                cached.LastWriteUtcTicks == before.LastWriteTimeUtc.Ticks)
                return (cached.Sha256, true);
        }
        finally
        {
            _cacheGate.Release();
        }

        await using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read,
            1024 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
        var after = new FileInfo(fullPath);
        if (before.Length != after.Length || before.LastWriteTimeUtc.Ticks != after.LastWriteTimeUtc.Ticks)
            throw new IOException("File changed while its content hash was being calculated.");

        await _cacheGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _hashCache![key] = new CachedHash(after.Length, after.LastWriteTimeUtc.Ticks, hash);
        }
        finally
        {
            _cacheGate.Release();
        }

        return (hash, false);
    }

    private async Task EnsureCacheLoadedAsync(CancellationToken cancellationToken)
    {
        if (_hashCache is not null) return;
        await _cacheGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_hashCache is not null) return;
            if (File.Exists(_cachePath))
            {
                try
                {
                    await using var stream = new FileStream(_cachePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                        16 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
                    _hashCache = await JsonSerializer.DeserializeAsync<Dictionary<string, CachedHash>>(stream,
                        cancellationToken: cancellationToken).ConfigureAwait(false);
                }
                catch (JsonException)
                {
                    // A damaged cache is disposable; the source audio files remain untouched.
                }
                catch (IOException)
                {
                    // Rebuild the cache if it cannot be read.
                }
                catch (UnauthorizedAccessException)
                {
                    // The cache is optional; hash source files directly when it is inaccessible.
                }
            }

            _hashCache ??= new Dictionary<string, CachedHash>(OperatingSystem.IsWindows()
                ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        }
        finally
        {
            _cacheGate.Release();
        }
    }

    private async Task SaveCacheAsync(CancellationToken cancellationToken)
    {
        await _cacheGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var directory = Path.GetDirectoryName(_cachePath)!;
            Directory.CreateDirectory(directory);
            var temporaryPath = _cachePath + ".tmp";
            try
            {
                await using (var stream = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None,
                                 16 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    await JsonSerializer.SerializeAsync(stream, _hashCache, cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                    await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                }

                File.Move(temporaryPath, _cachePath, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            }
        }
        finally
        {
            _cacheGate.Release();
        }
    }

    private static bool IsValidArtwork(TagLib.IPicture picture)
    {
        if (picture.Data is null || picture.Data.Count < 8 || picture.Data.Count > 20 * 1024 * 1024)
            return false;

        var data = picture.Data.ToArray();
        var mime = picture.MimeType?.ToLowerInvariant();
        return mime switch
        {
            "image/png" => data.AsSpan().StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }),
            "image/jpeg" or "image/jpg" => data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF,
            "image/gif" => data.Length >= 6 &&
                (System.Text.Encoding.ASCII.GetString(data, 0, 6) is "GIF87a" or "GIF89a"),
            "image/webp" => data.Length >= 12 &&
                System.Text.Encoding.ASCII.GetString(data, 0, 4) == "RIFF" &&
                System.Text.Encoding.ASCII.GetString(data, 8, 4) == "WEBP",
            "image/bmp" or "image/x-ms-bmp" => data[0] == (byte)'B' && data[1] == (byte)'M',
            "image/tiff" => data.Length >= 4 &&
                ((data[0] == (byte)'I' && data[1] == (byte)'I' && data[2] == 42 && data[3] == 0) ||
                 (data[0] == (byte)'M' && data[1] == (byte)'M' && data[2] == 0 && data[3] == 42)),
            _ => false
        };
    }

    private static void AddMissing(
        ICollection<LibraryAuditIssue> issues, Track track, string path,
        bool missing, LibraryIssueKind kind, string field)
    {
        if (missing)
            issues.Add(new(track.Id, path, kind, $"Missing metadata: {field}."));
    }
}
