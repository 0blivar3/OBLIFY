using System.Security.Cryptography;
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
    MissingTrackNumber
}

public sealed record LibraryAuditIssue(
    Guid TrackId,
    string FilePath,
    LibraryIssueKind Kind,
    string Description,
    string? ContentHash = null);

public sealed record LibraryAuditResult(
    IReadOnlyList<LibraryAuditIssue> Issues,
    int CheckedFiles,
    int UnavailableFiles,
    int DuplicateGroups)
{
    public int MetadataIssues => Issues.Count(issue => issue.Kind is
        LibraryIssueKind.MissingTitle or LibraryIssueKind.MissingArtist or
        LibraryIssueKind.MissingAlbum or LibraryIssueKind.MissingAlbumArtist or
        LibraryIssueKind.MissingGenre or LibraryIssueKind.MissingYear or
        LibraryIssueKind.MissingTrackNumber);
}

/// <summary>
/// Performs an explicit, on-demand library audit. Full SHA-256 hashing is deliberately
/// not part of normal library scanning because it reads every byte of every audio file.
/// </summary>
public sealed class AudioLibraryAuditService
{
    public async Task<LibraryAuditResult> AuditAsync(
        IReadOnlyCollection<Track> tracks,
        IProgress<(int Completed, int Total, string CurrentFile)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        var issues = new List<LibraryAuditIssue>();
        var hashes = new Dictionary<string, List<Track>>(StringComparer.OrdinalIgnoreCase);
        var checkedFiles = 0;
        var unavailable = 0;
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
                var hash = await ComputeHashAsync(path, cancellationToken).ConfigureAwait(false);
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
                checkedFiles++;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                               TagLib.UnsupportedFormatException or TagLib.CorruptFileException or
                                               ArgumentException)
            {
                unavailable++;
                issues.Add(new(track.Id, path, LibraryIssueKind.UnreadableFile,
                    $"File could not be inspected: {exception.Message}"));
            }

            progress?.Report((checkedFiles + unavailable, total, Path.GetFileName(path)));
        }

        var duplicateGroups = 0;
        foreach (var (hash, group) in hashes.Where(pair => pair.Value.Count > 1))
        {
            duplicateGroups++;
            foreach (var duplicate in group)
            {
                issues.Add(new(duplicate.Id, Path.GetFullPath(duplicate.FilePath),
                    LibraryIssueKind.ExactDuplicate,
                    $"Identical file content found in a group of {group.Count} files.", hash));
            }
        }

        progress?.Report((total, total, string.Empty));
        return new LibraryAuditResult(issues, checkedFiles, unavailable, duplicateGroups);
    }

    private static async Task<string> ComputeHashAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            1024 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash);
    }

    private static void AddMissing(
        ICollection<LibraryAuditIssue> issues, Track track, string path,
        bool missing, LibraryIssueKind kind, string field)
    {
        if (missing)
            issues.Add(new(track.Id, path, kind, $"Missing metadata: {field}."));
    }
}
