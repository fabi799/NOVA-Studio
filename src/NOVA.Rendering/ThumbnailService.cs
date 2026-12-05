using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace Nova;

/// <summary>
/// Asynchronous thumbnail generator for Library assets and projects with file-mtime caching
/// and DecodePixelWidth=120 to avoid decoding full-resolution bitmaps on the UI thread.
/// </summary>
public sealed class ThumbnailService
{
    private sealed record CachedThumb(long LastWriteTicks, BitmapSource Image);

    private readonly ConcurrentDictionary<string, CachedThumb> cache = new(StringComparer.OrdinalIgnoreCase);

    public int DecodeWidth { get; set; } = 120;

    public BitmapSource? GetAssetThumbnail(string filePath)
    {
        if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
        {
            return null;
        }

        long ticks = File.GetLastWriteTimeUtc(filePath).Ticks;
        if (cache.TryGetValue(filePath, out CachedThumb? cached) && cached.LastWriteTicks == ticks)
        {
            return cached.Image;
        }

        BitmapImage bi = new();
        bi.BeginInit();
        bi.CacheOption = BitmapCacheOption.OnLoad;
        bi.DecodePixelWidth = DecodeWidth;
        bi.UriSource = new Uri(filePath, UriKind.Absolute);
        bi.EndInit();
        bi.Freeze();

        cache[filePath] = new CachedThumb(ticks, bi);
        return bi;
    }

    public Task<BitmapSource?> GetAssetThumbnailAsync(string filePath, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return GetAssetThumbnail(filePath);
        }, cancellationToken);
    }

    public void Clear() => cache.Clear();
}
