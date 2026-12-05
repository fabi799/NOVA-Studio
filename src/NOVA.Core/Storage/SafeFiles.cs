using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Nova;

public static class SafeFiles
{
	private static readonly object writeGate = new object();

	private static readonly ConcurrentDictionary<string, bool> recovered = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

	public sealed record NoticeEntry(string Message, DateTime UtcExpiresAt);

	public static readonly ConcurrentQueue<string> Notices = new ConcurrentQueue<string>();

	private static readonly ConcurrentQueue<NoticeEntry> TimedNotices = new ConcurrentQueue<NoticeEntry>();

	public static void Notice(string message)
	{
		Notice(message, TimeSpan.FromSeconds(12));
	}

	public static void Notice(string message, TimeSpan ttl)
	{
		Notices.Enqueue(message);
		while (Notices.Count > 16)
		{
			Notices.TryDequeue(out string _);
		}
		TimedNotices.Enqueue(new NoticeEntry(message, DateTime.UtcNow.Add(ttl)));
		while (TimedNotices.Count > 16)
		{
			TimedNotices.TryDequeue(out NoticeEntry _);
		}
	}

	public static bool ActiveNotice(out string message)
	{
		DateTime now = DateTime.UtcNow;
		while (TimedNotices.TryPeek(out NoticeEntry entry))
		{
			if (entry.UtcExpiresAt > now)
			{
				message = entry.Message;
				return true;
			}
			TimedNotices.TryDequeue(out NoticeEntry _);
		}
		message = "";
		return false;
	}

	public static void DismissNotice()
	{
		TimedNotices.TryDequeue(out NoticeEntry _);
		Notices.TryDequeue(out string _);
	}

	public static void Atomic(string path, string text)
	{
		AtomicCore(path, text, (Stream stream, byte[] bytes) =>
		{
			stream.Write(bytes);
		});
	}

	internal static void AtomicCore(string path, string text, Action<Stream, byte[]> write)
	{
		path = Path.GetFullPath(path);
		lock (writeGate)
		{
			Directory.CreateDirectory(Path.GetDirectoryName(path));
			string text2 = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
			try
			{
				using (FileStream fileStream = new FileStream(text2, FileMode.CreateNew, FileAccess.Write, FileShare.None))
				{
					byte[] bytes = Encoding.UTF8.GetBytes(text);
					write(fileStream, bytes);
					fileStream.Flush(flushToDisk: true);
				}
				if (File.Exists(path))
				{
					File.Replace(text2, path, recovered.ContainsKey(path) ? null : (path + ".bak"), ignoreMetadataErrors: true);
				}
				else
				{
					File.Move(text2, path);
				}
				recovered.TryRemove(path, out var _);
			}
			finally
			{
				if (File.Exists(text2))
				{
					File.Delete(text2);
				}
			}
		}
	}

	public static T Read<T>(string path, Action<T> validate) where T : new()
	{
		string[] array = new string[2]
		{
			path,
			path + ".bak"
		};
		foreach (string text in array)
		{
			if (!File.Exists(text))
			{
				continue;
			}
			try
			{
				if (new FileInfo(text).Length > 2000000)
				{
					throw new InvalidDataException("Configuración demasiado grande.");
				}
				using FileStream input = File.OpenRead(text);
				T val = JsonSerializer.Deserialize<T>(ReadText(input, 2000000), Store.Json);
				if (val == null)
				{
					throw new InvalidDataException("Configuración vacía.");
				}
				validate(val);
				if (text != path)
				{
					recovered[Path.GetFullPath(path)] = true;
					Notice("Se ha recuperado la copia de seguridad de " + Path.GetFileName(path));
				}
				return val;
			}
			catch (Exception ex) when ((ex is IOException || ex is UnauthorizedAccessException || ex is JsonException || ex is ArgumentException) ? true : false)
			{
				Store.Log(ex);
				Notice("No se pudo leer " + Path.GetFileName(text) + ": " + ex.Message);
			}
		}
		T val2 = new T();
		validate(val2);
		return val2;
	}

	public static bool Color(string text)
	{
		try
		{
			return ColorConverter.ConvertFromString(text) is Color;
		}
		catch (FormatException)
		{
			return false;
		}
	}

	public static long CopyLimited(Stream input, Stream output, long maximum)
	{
		byte[] array = ArrayPool<byte>.Shared.Rent(65536);
		long num = 0L;
		try
		{
			int num2;
			while ((num2 = input.Read(array, 0, array.Length)) != 0)
			{
				num += num2;
				if (num > maximum)
				{
					throw new InvalidDataException("El contenido descomprimido supera el límite permitido.");
				}
				output.Write(array, 0, num2);
			}
			return num;
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(array);
		}
	}

	public static string ReadText(Stream input, int maximum)
	{
		using MemoryStream memoryStream = new MemoryStream();
		CopyLimited(input, memoryStream, maximum);
		memoryStream.Position = 0L;
		using StreamReader streamReader = new StreamReader(memoryStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
		return streamReader.ReadToEnd();
	}

	public static void Image(string path)
	{
		FileInfo fileInfo = new FileInfo(path);
		string text = fileInfo.Extension.ToLowerInvariant();
		if (!new ReadOnlySpan<string>(new string[5] { ".png", ".jpg", ".jpeg", ".gif", ".bmp" }).Contains(text))
		{
			throw new InvalidDataException("Formato de imagen no admitido.");
		}
		long length = fileInfo.Length;
		if ((length <= 0 || length > 50000000) ? true : false)
		{
			throw new InvalidDataException("La imagen debe ocupar entre 1 byte y 50 MB.");
		}
		using FileStream bitmapStream = File.OpenRead(path);
		BitmapDecoder bitmapDecoder = BitmapDecoder.Create(bitmapStream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.None);
		BitmapFrame bitmapFrame = bitmapDecoder.Frames[0];
		if (bitmapFrame.PixelWidth > 8192 || bitmapFrame.PixelHeight > 8192 || (long)bitmapFrame.PixelWidth * (long)bitmapFrame.PixelHeight > 32000000 || bitmapDecoder.Frames.Count > 600)
		{
			throw new InvalidDataException("Imagen demasiado grande (8192 px, 32 millones de píxeles, 600 fotogramas como máximo).");
		}
		if (text == ".gif")
		{
			CheckGifBudget(bitmapFrame.PixelWidth, bitmapFrame.PixelHeight, bitmapDecoder.Frames.Count);
		}
		bitmapFrame.CopyPixels(new Int32Rect(0, 0, 1, 1), new byte[16], 16, 0);
	}

	public static void CheckGifBudget(int width, int height, int count)
	{
		double num = Math.Min(1.0, 640.0 / (double)Math.Max(width, height));
		if (count < 1 || count > 600 || (long)Math.Max(1, (int)((double)width * num)) * (long)Math.Max(1, (int)((double)height * num)) * count > 8000000)
		{
			throw new InvalidDataException("GIF demasiado grande: máximo 600 fotogramas y 8 millones de píxeles decodificados. Reduce su tamaño o duración.");
		}
	}
}
