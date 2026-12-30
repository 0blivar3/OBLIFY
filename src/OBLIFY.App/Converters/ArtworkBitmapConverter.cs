using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media.Imaging;

namespace OBLIFY.App.Converters;

/// <summary>Loads artwork lazily and keeps a bounded cache of decoded thumbnails.</summary>
public sealed class ArtworkBitmapConverter : IValueConverter
{
    private const int CacheCapacity = 192;
    private static readonly object Sync = new();
    private static readonly Dictionary<string, LinkedListNode<CacheEntry>> Cache =
        new(StringComparer.Ordinal);
    private static readonly LinkedList<CacheEntry> Lru = [];

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string path || string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return null;

        var key = Path.GetFullPath(path);
        lock (Sync)
        {
            if (Cache.TryGetValue(key, out var cached))
            {
                Lru.Remove(cached);
                Lru.AddFirst(cached);
                return cached.Value.Bitmap;
            }

            try
            {
                using var stream = File.OpenRead(key);
                var bitmap = new Bitmap(stream);
                var node = Lru.AddFirst(new CacheEntry(key, bitmap));
                Cache[key] = node;

                if (Cache.Count > CacheCapacity)
                {
                    var last = Lru.Last!;
                    Lru.RemoveLast();
                    Cache.Remove(last.Value.Path);
                    last.Value.Bitmap.Dispose();
                }

                return bitmap;
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    private sealed record CacheEntry(string Path, Bitmap Bitmap);
}
