namespace OBLIFY.Core.Models;

public sealed record AudioFileInspection
{
    public required string FileName { get; init; }
    public required string FilePath { get; init; }
    public required string Container { get; init; }
    public required string MimeType { get; init; }
    public required string Duration { get; init; }
    public required long FileSizeBytes { get; init; }
    public string Codec { get; init; } = "Not reported";
    public string MetadataQualityStatus { get; init; } = "Not checked";
    public string MetadataWarnings { get; init; } = string.Empty;
    public bool HasMetadataWarnings => !string.IsNullOrWhiteSpace(MetadataWarnings);
    public int? BitrateKbps { get; init; }
    public int? SampleRateHz { get; init; }
    public int? BitDepth { get; init; }
    public int? Channels { get; init; }
    public string Title { get; init; } = "—";
    public string Artist { get; init; } = "—";
    public string Album { get; init; } = "—";
    public string Genre { get; init; } = "—";
    public uint? Year { get; init; }
    public uint? TrackNumber { get; init; }
    public DateTimeOffset ModifiedUtc { get; init; }
    public string FileSizeDisplay => FileSizeBytes < 1024 * 1024
        ? $"{FileSizeBytes / 1024d:N1} KB"
        : $"{FileSizeBytes / (1024d * 1024d):N2} MB";
    public string BitrateDisplay => BitrateKbps is > 0 ? $"{BitrateKbps:N0} kbps" : "Not reported";
    public string SampleRateDisplay => SampleRateHz is > 0 ? $"{SampleRateHz:N0} Hz" : "Not reported";
    public string BitDepthDisplay => BitDepth is > 0 ? $"{BitDepth} bit" : "Not reported";
    public string ChannelsDisplay => Channels is > 0 ? Channels switch { 1 => "Mono", 2 => "Stereo", _ => $"{Channels} channels" } : "Not reported";
    public string GenreYearDisplay => $"{Genre} · {(Year is > 0 ? Year.Value.ToString() : "Unknown year")}";
    public string TrackNumberDisplay => TrackNumber is > 0 ? TrackNumber.Value.ToString() : "Not reported";
    public string ModifiedDisplay => ModifiedUtc.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture);
}
