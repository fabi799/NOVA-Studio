using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Nova;

/// <summary>
/// Asynchronous, memory-bounded LRU thumbnail generator for Library assets and projects.
/// Enforces a configurable memory cap (default 24 MiB), file-mtime invalidation,
/// DecodePixelWidth=120 scaling, and bounded concurrent decoding.
/// </summary>
public sealed class ThumbnailService
{
    private sealed record CachedThumb(long VersionTicks, BitmapSource Image);

    private readonly ImageLruCache<CachedThumb> cache;
    private readonly SemaphoreSlim decodeLimiter;

    public int DecodeWidth { get; set; } = 120;
    public long MaxBytes => cache.MaxBytes;
    public long TotalBytes => cache.TotalBytes;
    public long Hits => cache.Hits;
    public long Misses => cache.Misses;
    public int Count => cache.Count;

    public ThumbnailService(long maxBytes = 24L * 1024L * 1024L, int maxConcurrentDecodes = 2)
    {
        cache = new ImageLruCache<CachedThumb>(Math.Max(64L * 1024L, maxBytes));
        decodeLimiter = new SemaphoreSlim(Math.Max(1, maxConcurrentDecodes), Math.Max(1, maxConcurrentDecodes));
    }

    public BitmapSource? GetAssetThumbnail(string filePath)
    {
        if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
        {
            return null;
        }

        long ticks = File.GetLastWriteTimeUtc(filePath).Ticks;
        if (cache.TryGet(filePath, out CachedThumb? cached) && cached != null && cached.VersionTicks == ticks)
        {
            return cached.Image;
        }

        BitmapImage bi = new();
        bi.BeginInit();
        bi.CacheOption = BitmapCacheOption.OnLoad;
        bi.DecodePixelWidth = Math.Max(16, DecodeWidth);
        bi.UriSource = new Uri(filePath, UriKind.Absolute);
        bi.EndInit();
        bi.Freeze();

        cache.Put(filePath, new CachedThumb(ticks, bi), EstimateBytes(bi));
        return bi;
    }

    public async Task<BitmapSource?> GetAssetThumbnailAsync(string filePath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
        {
            return null;
        }

        long ticks = File.GetLastWriteTimeUtc(filePath).Ticks;
        if (cache.TryGet(filePath, out CachedThumb? cached) && cached != null && cached.VersionTicks == ticks)
        {
            return cached.Image;
        }

        await decodeLimiter.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            return await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                return GetAssetThumbnail(filePath);
            }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            decodeLimiter.Release();
        }
    }

    /// <summary>
    /// Returns a scaled, frozen thumbnail for a project or template, cached by versionTicks inside the bounded LRU.
    /// Must be invoked on an STA/WPF thread when renderFactory creates WPF visuals.
    /// </summary>
    public BitmapSource? GetProjectThumbnail(string key, long versionTicks, Func<BitmapSource?> renderFactory)
    {
        if (string.IsNullOrEmpty(key))
        {
            return null;
        }

        if (cache.TryGet(key, out CachedThumb? cached) && cached != null && cached.VersionTicks == versionTicks)
        {
            return cached.Image;
        }

        BitmapSource? rendered = renderFactory();
        if (rendered == null)
        {
            return null;
        }

        BitmapSource thumb = ScaleDown(rendered, Math.Max(16, DecodeWidth));
        cache.Put(key, new CachedThumb(versionTicks, thumb), EstimateBytes(thumb));
        return thumb;
    }

    private static BitmapSource ScaleDown(BitmapSource source, int targetWidth)
    {
        if (source.PixelWidth <= targetWidth)
        {
            if (!source.IsFrozen && source.CanFreeze)
            {
                source.Freeze();
            }
            return source;
        }

        double scale = (double)targetWidth / source.PixelWidth;
        TransformedBitmap scaled = new(source, new ScaleTransform(scale, scale));
        WriteableBitmap materialized = new(scaled);
        materialized.Freeze();
        return materialized;
    }

    private static long EstimateBytes(BitmapSource bmp)
        => Math.Max(1024L, (long)bmp.PixelWidth * bmp.PixelHeight * 4L);

    public bool Invalidate(string key) => cache.Remove(key);

    public void Clear() => cache.Clear();
}
