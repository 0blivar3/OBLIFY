using System.Security.Cryptography;
using OBLIFY.Core.Models;

namespace OBLIFY.Infrastructure.Library;

public sealed record AudioTagChanges(
    string? Title = null,
    string? Artist = null,
    string? Album = null,
    string? AlbumArtist = null,
    string? Genre = null,
    uint? Year = null,
    uint? TrackNumber = null,
    string? Composer = null,
    uint? DiscNumber = null,
    uint? BeatsPerMinute = null);

public sealed record AudioTagEditPreview(
    string FilePath,
    string? CurrentTitle,
    string? NewTitle,
    string? CurrentArtist,
    string? NewArtist,
    string? CurrentAlbum,
    string? NewAlbum,
    string? CurrentAlbumArtist,
    string? NewAlbumArtist,
    string? CurrentGenre,
    string? NewGenre,
    string? CurrentComposer,
    string? NewComposer,
    uint CurrentYear,
    uint? NewYear,
    uint CurrentTrackNumber,
    uint? NewTrackNumber,
    uint CurrentDiscNumber,
    uint? NewDiscNumber,
    uint CurrentBpm,
    uint? NewBpm,
    long SourceLength,
    long SourceLastWriteUtcTicks);

/// <summary>
/// Previews and explicitly applies tag edits. A byte-for-byte backup is created
/// before the first write; preview operations never modify source files.
/// </summary>
public sealed class AudioTagEditor
{
    private readonly string _backupDirectory;

    public AudioTagEditor(string? backupDirectory = null)
    {
        _backupDirectory = backupDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OBLIFY", "TagBackups");
    }

    public AudioTagEditPreview Preview(string filePath, AudioTagChanges changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var fullPath = Path.GetFullPath(filePath);
        if (!File.Exists(fullPath))
            throw new FileNotFoundException("The audio file no longer exists.", fullPath);

        var sourceInfo = new FileInfo(fullPath);
        var sourceLength = sourceInfo.Length;
        var sourceLastWriteUtcTicks = sourceInfo.LastWriteTimeUtc.Ticks;
        using var file = TagLib.File.Create(fullPath);
        var tag = file.Tag;
        var afterRead = new FileInfo(fullPath);
        if (afterRead.Length != sourceLength || afterRead.LastWriteTimeUtc.Ticks != sourceLastWriteUtcTicks)
            throw new IOException("Audio file changed while its tag preview was being read.");
        return new AudioTagEditPreview(
            fullPath,
            tag.Title,
            Normalize(changes.Title),
            tag.FirstPerformer,
            Normalize(changes.Artist),
            tag.Album,
            Normalize(changes.Album),
            tag.FirstAlbumArtist,
            Normalize(changes.AlbumArtist),
            tag.FirstGenre,
            Normalize(changes.Genre),
            tag.FirstComposer,
            Normalize(changes.Composer),
            tag.Year,
            changes.Year,
            tag.Track,
            changes.TrackNumber,
            tag.Disc,
            changes.DiscNumber,
            tag.BeatsPerMinute,
            changes.BeatsPerMinute,
            sourceLength,
            sourceLastWriteUtcTicks);
    }

    public IReadOnlyList<AudioTagEditPreview> PreviewBatch(
        IEnumerable<string> filePaths, AudioTagChanges changes)
    {
        ArgumentNullException.ThrowIfNull(filePaths);
        return filePaths.Select(path => Preview(path, changes)).ToArray();
    }

    public Task<IReadOnlyList<string>> ApplyBatchAsync(
        IEnumerable<AudioTagEditPreview> previews,
        AudioTagChanges changes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(previews);
        var reviewed = previews.ToArray();
        foreach (var preview in reviewed)
            EnsurePreviewIsCurrent(preview);
        return ApplyBatchAsync(reviewed.Select(preview => preview.FilePath), changes, cancellationToken);
    }

    private static void EnsurePreviewIsCurrent(AudioTagEditPreview preview)
    {
        var info = new FileInfo(preview.FilePath);
        if (!info.Exists || info.Length != preview.SourceLength ||
            info.LastWriteTimeUtc.Ticks != preview.SourceLastWriteUtcTicks)
            throw new InvalidOperationException($"'{preview.FilePath}' changed after preview. Create a new preview before applying tags.");
    }

    public async Task<IReadOnlyList<string>> ApplyBatchAsync(
        IEnumerable<string> filePaths,
        AudioTagChanges changes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filePaths);
        var paths = filePaths.Select(Path.GetFullPath)
            .Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
            .ToArray();
        if (paths.Length == 0)
            return [];

        var backups = new List<(string Path, string BackupPath)>();
        try
        {
            foreach (var path in paths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var backupPath = await ApplyAsync(path, changes, cancellationToken).ConfigureAwait(false);
                backups.Add((path, backupPath));
            }

            return backups.Select(item => item.BackupPath).ToArray();
        }
        catch (Exception batchException)
        {
            // A batch is all-or-rollback: restore every file already modified,
            // even if the original cancellation token has been cancelled.
            Exception? rollbackException = null;
            foreach (var item in backups.AsEnumerable().Reverse())
            {
                try
                {
                    await using var backup = new FileStream(item.BackupPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                    await using var destination = new FileStream(item.Path, FileMode.Create, FileAccess.Write, FileShare.None);
                    await backup.CopyToAsync(destination, CancellationToken.None).ConfigureAwait(false);
                    await destination.FlushAsync(CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    rollbackException ??= exception;
                }
            }

            if (rollbackException is not null)
                throw new IOException("Batch tag editing failed and at least one file could not be restored from its backup.", new AggregateException(batchException, rollbackException));
            throw;
        }
    }

    public Task<IReadOnlyList<string>> ApplyCsvBatchAsync(
        IEnumerable<AudioTagCsvRow> rows,
        IEnumerable<AudioTagCsvPreviewRow> previews,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(previews);
        var edits = rows.ToArray();
        var reviewed = previews.ToArray();
        if (edits.Length != reviewed.Length)
            throw new InvalidOperationException("The CSV rows no longer match the reviewed preview.");
        for (var index = 0; index < edits.Length; index++)
        {
            if (edits[index].RowNumber != reviewed[index].RowNumber ||
                !string.Equals(Path.GetFullPath(edits[index].FilePath), Path.GetFullPath(reviewed[index].Preview.FilePath),
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                throw new InvalidOperationException("The CSV rows no longer match the reviewed preview.");
            EnsurePreviewIsCurrent(reviewed[index].Preview);
        }
        return ApplyCsvBatchAsync(edits, cancellationToken);
    }

    public async Task<IReadOnlyList<string>> ApplyCsvBatchAsync(
        IEnumerable<AudioTagCsvRow> rows,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var edits = rows.ToArray();
        var paths = edits.Select(row => Path.GetFullPath(row.FilePath)).ToArray();
        if (paths.Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal).Count() != paths.Length)
            throw new InvalidOperationException("CSV contains the same file path more than once.");

        var backups = new List<(string Path, string BackupPath)>();
        try
        {
            foreach (var row in edits)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var path = Path.GetFullPath(row.FilePath);
                var backupPath = await ApplyAsync(path, row.Changes, cancellationToken).ConfigureAwait(false);
                backups.Add((path, backupPath));
            }
            return backups.Select(item => item.BackupPath).ToArray();
        }
        catch (Exception batchException)
        {
            Exception? rollbackException = null;
            foreach (var item in backups.AsEnumerable().Reverse())
            {
                try
                {
                    await using var backup = new FileStream(item.BackupPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                    await using var destination = new FileStream(item.Path, FileMode.Create, FileAccess.Write, FileShare.None);
                    await backup.CopyToAsync(destination, CancellationToken.None).ConfigureAwait(false);
                    await destination.FlushAsync(CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    rollbackException ??= exception;
                }
            }

            if (rollbackException is not null)
                throw new IOException("CSV tag editing failed and at least one file could not be restored.", new AggregateException(batchException, rollbackException));
            throw;
        }
    }

    public async Task<string> ApplyAsync(
        string filePath,
        AudioTagChanges changes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var fullPath = Path.GetFullPath(filePath);
        if (!File.Exists(fullPath))
            throw new FileNotFoundException("The audio file no longer exists.", fullPath);

        // Validate/read the file before creating a backup or opening it for mutation.
        using (TagLib.File.Create(fullPath)) { }
        Directory.CreateDirectory(_backupDirectory);
        var pathHash = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(fullPath)));
        var backupPath = Path.Combine(_backupDirectory, $"{pathHash}-{DateTime.UtcNow:yyyyMMddHHmmssfff}.bak");
        try
        {
            await using var source = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read,
                1024 * 128, FileOptions.Asynchronous | FileOptions.SequentialScan);
            await using var backup = new FileStream(backupPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                1024 * 128, FileOptions.Asynchronous | FileOptions.SequentialScan);
            await source.CopyToAsync(backup, cancellationToken).ConfigureAwait(false);
            await backup.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            if (File.Exists(backupPath)) File.Delete(backupPath);
            throw;
        }

        try
        {
            using var file = TagLib.File.Create(fullPath);
            var tag = file.Tag;
            if (changes.Title is not null) tag.Title = changes.Title.Trim();
            if (changes.Artist is not null) tag.Performers = [changes.Artist.Trim()];
            if (changes.Album is not null) tag.Album = changes.Album.Trim();
            if (changes.AlbumArtist is not null) tag.AlbumArtists = [changes.AlbumArtist.Trim()];
            if (changes.Genre is not null) tag.Genres = [changes.Genre.Trim()];
            if (changes.Year.HasValue) tag.Year = changes.Year.Value;
            if (changes.TrackNumber.HasValue) tag.Track = changes.TrackNumber.Value;
            if (changes.Composer is not null) tag.Composers = [changes.Composer.Trim()];
            if (changes.DiscNumber.HasValue) tag.Disc = changes.DiscNumber.Value;
            if (changes.BeatsPerMinute.HasValue) tag.BeatsPerMinute = changes.BeatsPerMinute.Value;
            file.Save();
            return backupPath;
        }
        catch
        {
            // Restore the original bytes if TagLib fails after beginning a write.
            await using var backup = new FileStream(backupPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            await using var destination = new FileStream(fullPath, FileMode.Create, FileAccess.Write, FileShare.None);
            await backup.CopyToAsync(destination, CancellationToken.None).ConfigureAwait(false);
            await destination.FlushAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    private static string? Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
