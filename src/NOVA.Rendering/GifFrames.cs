using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Nova;

public static class GifFrames
{
    public static void CheckBudget(int width, int height, int count)
    {
        SafeFiles.CheckGifBudget(width, height, count);
    }

    /// <summary>
    /// Decodes an animated GIF directly via GDI+ LockBits -> WPF BitmapSource.Create (Pbgra32),
    /// eliminating intermediate PNG encoding/decoding and per-frame Bitmap allocations.
    /// </summary>
    public static (BitmapSource[] Frames, int[] Delays) Decode(string file)
    {
        using Image image = Image.FromFile(file);
        int frameCount = image.GetFrameCount(FrameDimension.Time);
        CheckBudget(image.Width, image.Height, frameCount);

        double scale = Math.Min(1.0, 640.0 / Math.Max(image.Width, image.Height));
        int width = Math.Max(1, (int)(image.Width * scale));
        int height = Math.Max(1, (int)(image.Height * scale));

        byte[]? delayBytes = null;
        try
        {
            delayBytes = image.GetPropertyItem(20736)?.Value;
        }
        catch (ArgumentException)
        {
            delayBytes = null;
        }

        BitmapSource[] frames = new BitmapSource[frameCount];
        int[] delays = new int[frameCount];

        // Reuse a single 32bpp premultiplied ARGB surface across all frames
        using Bitmap surface = new(width, height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using Graphics graphics = Graphics.FromImage(surface);
        graphics.CompositingMode = CompositingMode.SourceCopy;
        graphics.InterpolationMode = scale < 1.0 ? InterpolationMode.Bilinear : InterpolationMode.NearestNeighbor;
        Rectangle lockRect = new(0, 0, width, height);

        for (int i = 0; i < frameCount; i++)
        {
            image.SelectActiveFrame(FrameDimension.Time, i);
            graphics.DrawImage(image, 0, 0, width, height);

            BitmapData data = surface.LockBits(lockRect, ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            try
            {
                BitmapSource frame = BitmapSource.Create(
                    width,
                    height,
                    96.0,
                    96.0,
                    PixelFormats.Pbgra32,
                    null,
                    data.Scan0,
                    data.Stride * height,
                    data.Stride);
                frame.Freeze();
                frames[i] = frame;
            }
            finally
            {
                surface.UnlockBits(data);
            }

            delays[i] = (delayBytes != null && delayBytes.Length > i * 4 + 3)
                ? Math.Clamp(BitConverter.ToInt32(delayBytes, i * 4), 2, 60000) * 10
                : 100;
        }

        return (Frames: frames, Delays: delays);
    }
}
