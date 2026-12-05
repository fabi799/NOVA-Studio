using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Media.Imaging;

namespace Nova;

public static class GifFrames
{
	public static void CheckBudget(int width, int height, int count)
	{
		double num = Math.Min(1.0, 640.0 / (double)Math.Max(width, height));
		if (count < 1 || count > 600 || (long)Math.Max(1, (int)((double)width * num)) * (long)Math.Max(1, (int)((double)height * num)) * count > 8000000)
		{
			throw new InvalidDataException("GIF demasiado grande: máximo 600 fotogramas y 8 millones de píxeles decodificados. Reduce su tamaño o duración.");
		}
	}

	public static (BitmapSource[] Frames, int[] Delays) Decode(string file)
	{
		using Image image = Image.FromFile(file);
		int frameCount = image.GetFrameCount(FrameDimension.Time);
		CheckBudget(image.Width, image.Height, frameCount);
		double num = Math.Min(1.0, 640.0 / (double)Math.Max(image.Width, image.Height));
		int width = Math.Max(1, (int)((double)image.Width * num));
		int height = Math.Max(1, (int)((double)image.Height * num));
		byte[] array = null;
		try
		{
			array = image.GetPropertyItem(20736)?.Value;
		}
		catch (ArgumentException)
		{
			array = null;
		}
		BitmapSource[] array2 = new BitmapSource[frameCount];
		int[] array3 = new int[frameCount];
		for (int i = 0; i < frameCount; i++)
		{
			image.SelectActiveFrame(FrameDimension.Time, i);
			using Bitmap bitmap = new Bitmap(width, height);
			using (Graphics graphics = Graphics.FromImage(bitmap))
			{
				graphics.DrawImage(image, 0, 0, width, height);
			}
			using MemoryStream memoryStream = new MemoryStream();
			bitmap.Save(memoryStream, ImageFormat.Png);
			memoryStream.Position = 0L;
			BitmapFrame bitmapFrame = BitmapFrame.Create(memoryStream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
			bitmapFrame.Freeze();
			array2[i] = bitmapFrame;
			array3[i] = ((array != null && array.Length > i * 4 + 3) ? (Math.Clamp(BitConverter.ToInt32(array, i * 4), 2, 60000) * 10) : 100);
		}
		return (Frames: array2, Delays: array3);
	}
}
