using System.Globalization;
using System.Text;

namespace OBLIFY.Infrastructure.Library;

public sealed record AudioTagCsvRow(int RowNumber, string FilePath, AudioTagChanges Changes);
public sealed record AudioTagCsvPreviewRow(int RowNumber, AudioTagEditPreview Preview);

/// <summary>Imports explicit per-file tag changes from a UTF-8 RFC-4180-style CSV.</summary>
public sealed class AudioTagCsvImporter
{
    private static readonly string[] SupportedColumns =
        ["FilePath", "Title", "Artist", "Album", "AlbumArtist", "Genre", "Year", "TrackNumber", "Composer", "DiscNumber", "BeatsPerMinute"];

    public async Task<IReadOnlyList<AudioTagCsvRow>> ImportAsync(
        string csvPath, CancellationToken cancellationToken = default)
    {
        var fullCsvPath = Path.GetFullPath(csvPath);
        var text = await File.ReadAllTextAsync(fullCsvPath, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        var records = ParseRecords(text);
        if (records.Count < 2)
            throw new FormatException("CSV must contain a header row and at least one data row.");

        var headers = records[0].Select(value => value.Trim()).ToArray();
        if (headers.Length == 0 || !headers.Contains("FilePath", StringComparer.OrdinalIgnoreCase))
            throw new FormatException("CSV must contain a FilePath column.");

        var duplicateHeader = headers.GroupBy(value => value, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicateHeader is not null)
            throw new FormatException($"CSV contains a duplicate column: {duplicateHeader.Key}.");

        var unknown = headers.Where(header => !SupportedColumns.Contains(header, StringComparer.OrdinalIgnoreCase)).ToArray();
        if (unknown.Length > 0)
            throw new FormatException($"Unsupported CSV column(s): {string.Join(", ", unknown)}.");

        var columns = headers.Select((name, index) => (name, index))
            .ToDictionary(item => item.name, item => item.index, StringComparer.OrdinalIgnoreCase);
        var rows = new List<AudioTagCsvRow>();
        var seenPaths = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        for (var recordIndex = 1; recordIndex < records.Count; recordIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var record = records[recordIndex];
            if (record.All(string.IsNullOrWhiteSpace)) continue;
            if (record.Count != headers.Length)
                throw new FormatException($"CSV record {recordIndex + 1} has {record.Count} fields; expected {headers.Length}.");

            string? Get(string name) => columns.TryGetValue(name, out var index)
                ? NullIfBlank(record[index]) : null;
            uint? ParseNumber(string name)
            {
                var value = Get(name);
                if (value is null) return null;
                if (!uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
                    throw new FormatException($"CSV record {recordIndex + 1}: {name} must be a non-negative integer.");
                return parsed;
            }

            var filePath = Get("FilePath");
            if (filePath is null)
                throw new FormatException($"CSV record {recordIndex + 1}: FilePath is required.");
            if (!Path.IsPathRooted(filePath))
                filePath = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(fullCsvPath)!, filePath));
            else
                filePath = Path.GetFullPath(filePath);

            if (!AudioFileScanner.SupportedFileExtensions.Contains(Path.GetExtension(filePath), StringComparer.OrdinalIgnoreCase))
                throw new FormatException($"CSV record {recordIndex + 1}: unsupported audio file extension.");
            if (!seenPaths.Add(filePath))
                throw new FormatException($"CSV record {recordIndex + 1}: the same file path appears more than once.");

            var changes = new AudioTagChanges(
                Title: Get("Title"),
                Artist: Get("Artist"),
                Album: Get("Album"),
                AlbumArtist: Get("AlbumArtist"),
                Genre: Get("Genre"),
                Year: ParseNumber("Year"),
                TrackNumber: ParseNumber("TrackNumber"),
                Composer: Get("Composer"),
                DiscNumber: ParseNumber("DiscNumber"),
                BeatsPerMinute: ParseNumber("BeatsPerMinute"));

            if (changes == new AudioTagChanges())
                throw new FormatException($"CSV record {recordIndex + 1}: at least one tag value is required.");
            rows.Add(new AudioTagCsvRow(recordIndex + 1, filePath, changes));
        }

        if (rows.Count == 0)
            throw new FormatException("CSV does not contain any tag changes.");
        return rows;
    }

    private static string? NullIfBlank(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static List<List<string>> ParseRecords(string text)
    {
        var records = new List<List<string>>();
        var fields = new List<string>();
        var field = new StringBuilder();
        var quoted = false;

        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (quoted)
            {
                if (character == '"')
                {
                    if (index + 1 < text.Length && text[index + 1] == '"')
                    {
                        field.Append('"');
                        index++;
                    }
                    else quoted = false;
                }
                else field.Append(character);
                continue;
            }

            switch (character)
            {
                case '"':
                    if (field.Length != 0)
                        throw new FormatException("Unexpected quote in an unquoted CSV field.");
                    quoted = true;
                    break;
                case ',':
                    fields.Add(field.ToString());
                    field.Clear();
                    break;
                case '\r':
                    if (index + 1 < text.Length && text[index + 1] == '\n') index++;
                    fields.Add(field.ToString());
                    field.Clear();
                    records.Add(fields);
                    fields = [];
                    break;
                case '\n':
                    fields.Add(field.ToString());
                    field.Clear();
                    records.Add(fields);
                    fields = [];
                    break;
                default:
                    field.Append(character);
                    break;
            }
        }

        if (quoted)
            throw new FormatException("CSV ends inside a quoted field.");
        if (field.Length > 0 || fields.Count > 0)
        {
            fields.Add(field.ToString());
            records.Add(fields);
        }

        return records;
    }
}
