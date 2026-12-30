using SkiaSharp;

namespace OBLIFY.App.Services;

/// <summary>Exports a Wrapped recap as a shareable PNG card or a single-page PDF.</summary>
public sealed class WrappedExportService
{
    private const int CanvasWidth = 1200;
    private const int CanvasHeight = 1600;

    public string ExportPng(WrappedSnapshot snapshot, string title)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var path = CreateExportPath(title, "png");
        using var surface = SKSurface.Create(new SKImageInfo(CanvasWidth, CanvasHeight, SKColorType.Rgba8888, SKAlphaType.Premul));
        DrawRecap(surface.Canvas, snapshot, title);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(path);
        data.SaveTo(stream);
        return path;
    }

    public string ExportPdf(WrappedSnapshot snapshot, string title)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var path = CreateExportPath(title, "pdf");
        using var document = SKDocument.CreatePdf(path);
        var canvas = document.BeginPage(595, 842);
        canvas.Scale(595f / CanvasWidth, 842f / CanvasHeight);
        DrawRecap(canvas, snapshot, title);
        document.EndPage();
        document.Close();
        return path;
    }

    private static string CreateExportPath(string title, string extension)
    {
        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "OBLIFY", "Exports");
        Directory.CreateDirectory(directory);
        var safeTitle = string.Concat(title.Select(character =>
            Path.GetInvalidFileNameChars().Contains(character) ? '_' : character));
        return Path.Combine(directory, $"{safeTitle}-{DateTime.Now:yyyyMMdd-HHmmss}.{extension}");
    }

    private static void DrawRecap(SKCanvas canvas, WrappedSnapshot snapshot, string title)
    {
        canvas.Clear(new SKColor(15, 16, 22));
        using var background = new SKPaint { IsAntialias = true };
        background.Shader = SKShader.CreateLinearGradient(
            new SKPoint(0, 0), new SKPoint(CanvasWidth, CanvasHeight),
            [new SKColor(46, 30, 82), new SKColor(15, 16, 22), new SKColor(20, 52, 58)],
            null, SKShaderTileMode.Clamp);
        canvas.DrawRect(0, 0, CanvasWidth, CanvasHeight, background);

        DrawText(canvas, "OBLIFY", 72, 92, 28, new SKColor(190, 156, 255), true);
        DrawText(canvas, title.ToUpperInvariant(), 72, 174, 52, SKColors.White, true);
        DrawText(canvas, $"{snapshot.PeriodStart:dd MMM yyyy}  -  {snapshot.PeriodEndInclusive:dd MMM yyyy}",
            72, 222, 22, new SKColor(185, 185, 198));

        DrawCard(canvas, 64, 270, 1072, 250);
        DrawText(canvas, "YOUR LISTENING STORY", 100, 324, 20, new SKColor(177, 162, 208), true);
        DrawText(canvas, $"{snapshot.TotalPlays:N0} PLAYS", 100, 405, 64, SKColors.White, true);
        DrawText(canvas, $"{FormatDuration(snapshot.TotalListenedMilliseconds)} OF MUSIC", 100, 462, 26, new SKColor(225, 225, 232));
        DrawText(canvas, $"{snapshot.UniqueTracks:N0} tracks   |   {snapshot.UniqueArtists:N0} artists   |   {snapshot.CompletedPlays:N0} completed",
            100, 495, 19, new SKColor(185, 185, 198));

        DrawCard(canvas, 64, 550, 520, 300);
        DrawCard(canvas, 616, 550, 520, 300);
        DrawText(canvas, "TOP TRACKS", 100, 604, 22, new SKColor(190, 156, 255), true);
        DrawText(canvas, "TOP ARTISTS", 652, 604, 22, new SKColor(190, 156, 255), true);
        for (var index = 0; index < Math.Min(5, snapshot.TopTracks.Count); index++)
        {
            var item = snapshot.TopTracks[index];
            var y = 660 + index * 34;
            DrawText(canvas, $"{index + 1}. {Clip(item.Track.Title, 27)}", 100, y, 18, SKColors.White, true);
            DrawText(canvas, $"{item.PlayCount:N0} plays", 100, y + 22, 14, new SKColor(170, 170, 185));
        }
        for (var index = 0; index < Math.Min(5, snapshot.TopArtists.Count); index++)
        {
            var item = snapshot.TopArtists[index];
            var y = 660 + index * 34;
            DrawText(canvas, $"{index + 1}. {Clip(item.Artist, 27)}", 652, y, 18, SKColors.White, true);
            DrawText(canvas, $"{item.PlayCount:N0} plays", 652, y + 22, 14, new SKColor(170, 170, 185));
        }

        DrawCard(canvas, 64, 880, 1072, 250);
        DrawText(canvas, "MUSIC DNA", 100, 934, 22, new SKColor(190, 156, 255), true);
        var genres = snapshot.TopGenres.Count == 0
            ? "No genre tags available"
            : string.Join("  /  ", snapshot.TopGenres.Take(5).Select(item => item.Genre));
        DrawText(canvas, Clip(genres, 72), 100, 1005, 28, SKColors.White, true);
        DrawText(canvas, $"Peak day: {snapshot.PeakDay?.ToString("dd MMM yyyy") ?? "N/A"}",
            100, 1060, 19, new SKColor(185, 185, 198));
        DrawText(canvas, $"Most active hour: {(snapshot.PeakHour is int hour ? $"{hour:00}:00" : "N/A")}",
            100, 1095, 19, new SKColor(185, 185, 198));

        DrawCard(canvas, 64, 1160, 1072, 300);
        DrawText(canvas, "TOP ALBUMS", 100, 1214, 22, new SKColor(190, 156, 255), true);
        for (var index = 0; index < Math.Min(5, snapshot.TopAlbums.Count); index++)
        {
            var item = snapshot.TopAlbums[index];
            var y = 1270 + index * 34;
            DrawText(canvas, $"{index + 1}. {Clip(item.Album, 44)}", 100, y, 18, SKColors.White, true);
            DrawText(canvas, $"{Clip(item.Artist, 44)}  -  {item.PlayCount:N0} plays", 100, y + 22, 14, new SKColor(170, 170, 185));
        }

        DrawText(canvas, "Made with OBLIFY  |  Your music stays yours.", 72, 1535, 18, new SKColor(150, 150, 165));
    }

    private static void DrawCard(SKCanvas canvas, float x, float y, float width, float height)
    {
        using var paint = new SKPaint { Color = new SKColor(27, 28, 38, 238), IsAntialias = true };
        canvas.DrawRoundRect(new SKRoundRect(new SKRect(x, y, x + width, y + height), 24), paint);
    }

    private static void DrawText(SKCanvas canvas, string text, float x, float y, float size, SKColor color, bool bold = false)
    {
        using var paint = new SKPaint
        {
            Color = color,
            TextSize = size,
            IsAntialias = true,
            Typeface = SKTypeface.FromFamilyName("Arial", bold ? SKFontStyle.Bold : SKFontStyle.Normal)
        };
        canvas.DrawText(text, x, y, paint);
    }

    private static string FormatDuration(long milliseconds)
    {
        var duration = TimeSpan.FromMilliseconds(Math.Max(0, milliseconds));
        if (duration.TotalDays >= 1) return $"{(int)duration.TotalDays}d {duration.Hours}h {duration.Minutes}m";
        if (duration.TotalHours >= 1) return $"{(int)duration.TotalHours}h {duration.Minutes}m";
        return $"{Math.Max(0, duration.TotalMinutes):0}m";
    }

    private static string Clip(string value, int maxLength) =>
        string.IsNullOrWhiteSpace(value) ? "Unknown" :
        value.Length <= maxLength ? value : value[..(maxLength - 1)] + "…";
}
