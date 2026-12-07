#define TRACE
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Nova;

public static class Store
{
	public static string Root = (File.Exists(Path.Combine(AppContext.BaseDirectory, "installed.marker")) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NOVA Studio", "data") : Path.Combine(AppContext.BaseDirectory, "data"));

	public static readonly JsonSerializerOptions Json = new JsonSerializerOptions
	{
		WriteIndented = true,
		PropertyNameCaseInsensitive = true
	};

	private static readonly object logGate = new object();

	private static string lastError = "";

	private static long lastErrorTick;

	public static string Projects => Path.Combine(Root, "projects");

	public static string Assets => Path.Combine(Root, "assets");

	public static void Init()
	{
		Directory.CreateDirectory(Projects);
		Directory.CreateDirectory(Assets);
		Directory.CreateDirectory(Path.Combine(Root, "logs"));
	}

	public static string Serialize<T>(T o)
	{
		return JsonSerializer.Serialize(o, Json);
	}

	public static T Clone<T>(T o)
	{
		return JsonSerializer.Deserialize<T>(Serialize(o), Json);
	}

	public static void Atomic(string path, string text)
	{
		SafeFiles.Atomic(path, text);
	}

	public static void Save(Project p, string path)
	{
		Validate(p);
		Atomic(path, Serialize(p));
	}

	public static void Validate(Project p)
	{
		if (p.Version != 1 || ((p.Width != 320 || p.Height != 480) && (p.Width != 480 || p.Height != 320)))
		{
			throw new InvalidDataException("Resolución o versión no admitida.");
		}
		if (p.Layers == null || p.Layers.Count > 400)
		{
			throw new InvalidDataException("Máximo 400 capas; la lista no puede ser nula.");
		}
		bool flag = p.Name == null || p.Name.Length > 200 || p.BackgroundAsset == null || p.Background == null || !SafeFiles.Color(p.Background) || !double.IsFinite(p.RefreshHz);
		if (!flag)
		{
			double refreshHz = p.RefreshHz;
			bool flag2 = ((refreshHz < 0.01 || refreshHz > 60.0) ? true : false);
			flag = flag2;
		}
		if (flag)
		{
			throw new InvalidDataException("Propiedades del proyecto inválidas.");
		}
		HashSet<string> hashSet = new HashSet<string>();
		foreach (Layer layer in p.Layers)
		{
			if (layer == null || string.IsNullOrWhiteSpace(layer.Id) || !hashSet.Add(layer.Id))
			{
				throw new InvalidDataException("Identificadores de capa duplicados o vacíos.");
			}
			if (!new ReadOnlySpan<string>(new string[12]
			{
				"Text", "Sensor", "Image", "Rectangle", "Ellipse", "Line", "Icon", "Clock", "Analog", "Bar",
				"Gauge", "Chart"
			}).Contains(layer.Kind))
			{
				throw new InvalidDataException("Tipo de elemento no admitido.");
			}
			flag = !new double[11]
			{
				layer.X, layer.Y, layer.Width, layer.Height, layer.Rotation, layer.FontSize, layer.Opacity, layer.Stroke, layer.Radius, layer.Shadow,
				layer.Maximum
			}.All(double.IsFinite) || Math.Abs(layer.X) > 100000.0 || Math.Abs(layer.Y) > 100000.0 || Math.Abs(layer.Rotation) > 360000.0;
			if (!flag)
			{
				double refreshHz = layer.Width;
				bool flag3 = ((refreshHz < 1.0 || refreshHz > 4096.0) ? true : false);
				flag = flag3;
			}
			bool flag2 = flag;
			if (!flag2)
			{
				double refreshHz = layer.Height;
				bool flag3 = ((refreshHz < 1.0 || refreshHz > 4096.0) ? true : false);
				flag2 = flag3;
			}
			bool flag4 = flag2;
			if (!flag4)
			{
				double refreshHz = layer.FontSize;
				bool flag3 = ((refreshHz < 1.0 || refreshHz > 512.0) ? true : false);
				flag4 = flag3;
			}
			bool flag5 = flag4;
			if (!flag5)
			{
				double refreshHz = layer.Opacity;
				bool flag3 = ((refreshHz < 0.0 || refreshHz > 1.0) ? true : false);
				flag5 = flag3;
			}
			bool flag6 = flag5;
			if (!flag6)
			{
				double refreshHz = layer.Stroke;
				bool flag3 = ((refreshHz < 0.0 || refreshHz > 100.0) ? true : false);
				flag6 = flag3;
			}
			bool flag7 = flag6;
			if (!flag7)
			{
				double refreshHz = layer.Radius;
				bool flag3 = ((refreshHz < 0.0 || refreshHz > 4096.0) ? true : false);
				flag7 = flag3;
			}
			bool flag8 = flag7;
			if (!flag8)
			{
				double refreshHz = layer.Shadow;
				bool flag3 = ((refreshHz < 0.0 || refreshHz > 40.0) ? true : false);
				flag8 = flag3;
			}
			if (flag8 || layer.Maximum <= 0.0)
			{
				throw new InvalidDataException("Geometría o escala inválida.");
			}
			if (new string[11]
			{
				layer.Name, layer.Group, layer.Text, layer.Color, layer.Fill, layer.Font, layer.Align, layer.Sensor, layer.Format, layer.Unit,
				layer.Asset
			}.Any((string v) => v == null || v.Length > 16000) || layer.Format.Length > 128 || layer.Font.Length > 200 || layer.Font.IndexOfAny(new char[3] { ':', '/', '\\' }) >= 0 || !new ReadOnlySpan<string>(new string[3] { "Left", "Center", "Right" }).Contains(layer.Align) || !SafeFiles.Color(layer.Color) || !SafeFiles.Color(layer.Fill))
			{
				throw new InvalidDataException("Texto, color o tipografía inválidos.");
			}
			if (layer.Rules == null || layer.Rules.Count > 64 || layer.Rules.Any((Rule r) => r == null || !double.IsFinite(r.Above) || r.Color == null || !SafeFiles.Color(r.Color)))
			{
				throw new InvalidDataException("Reglas de color inválidas.");
			}
			if (layer.Kind == "Clock" && layer.Text.Length > 128)
			{
				throw new InvalidDataException("Formato de reloj demasiado largo.");
			}
			Match match = Regex.Match(layer.Format, "^[a-zA-Z](\\d+)$");
			if (match.Success && (!int.TryParse(match.Groups[1].Value, out var result) || result > 17))
			{
				throw new InvalidDataException("Precisión numérica máxima: 17 decimales.");
			}
		}
		foreach (string item in References(p))
		{
			Resolve(item);
		}
	}

	public static Project Load(string path)
	{
		if (new FileInfo(path).Length > 4000000)
		{
			throw new InvalidDataException("Proyecto demasiado grande.");
		}
		using FileStream input = File.OpenRead(path);
		Project? project = JsonSerializer.Deserialize<Project>(SafeFiles.ReadText(input, 4000000), Json) ?? throw new InvalidDataException("Proyecto vacío.");
		Validate(project);
		return project;
	}

	public static IEnumerable<string> References(Project p)
	{
		return (from a in p.Layers.Select((Layer l) => l.Asset).Append(p.BackgroundAsset)
			where !string.IsNullOrEmpty(a)
			select a).Distinct();
	}

	private static readonly HashSet<string> ReservedDeviceNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"CON", "PRN", "AUX", "NUL",
		"COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
		"LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
	};

	public static string Resolve(string asset)
	{
		if (string.IsNullOrEmpty(asset))
		{
			return "";
		}
		bool flag = asset.Length > 200;
		if (!flag)
		{
			bool flag2 = ((asset == "." || asset == "..") ? true : false);
			flag = flag2;
		}
		if (flag || Path.GetFileName(asset) != asset || asset.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || asset.EndsWith('.') || asset.EndsWith(' ') || asset.Contains('/') || asset.Contains('\\') || ReservedDeviceNames.Contains(Path.GetFileNameWithoutExtension(asset)))
		{
			throw new InvalidDataException("Recurso fuera del proyecto.");
		}
		return Path.Combine(Assets, asset);
	}

	public static string AddAsset(string path)
	{
		SafeFiles.Image(path);
		string text = Guid.NewGuid().ToString("N") + Path.GetExtension(path).ToLowerInvariant();
		File.Copy(path, Resolve(text));
		return text;
	}

	public static void Export(Project p, string path)
	{
		Validate(p);
		string text = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
		try
		{
			using (ZipArchive zipArchive = ZipFile.Open(text, ZipArchiveMode.Create))
			{
				using (StreamWriter streamWriter = new StreamWriter(zipArchive.CreateEntry("project.json").Open()))
				{
					streamWriter.Write(Serialize(p));
				}
				foreach (string item in References(p))
				{
					SafeFiles.Image(Resolve(item));
					zipArchive.CreateEntryFromFile(Resolve(item), "assets/" + item);
				}
			}
			File.Move(text, path, overwrite: true);
		}
		finally
		{
			if (File.Exists(text))
			{
				File.Delete(text);
			}
		}
	}

	public static Project Import(string path)
	{
		using ZipArchive zipArchive = ZipFile.OpenRead(path);
		if (zipArchive.Entries.Count > 500 || zipArchive.Entries.Any((ZipArchiveEntry zipArchiveEntry3) => zipArchiveEntry3.Length > 50000000) || zipArchive.Entries.Sum((ZipArchiveEntry zipArchiveEntry3) => zipArchiveEntry3.Length) > 100000000 || zipArchive.Entries.GroupBy((ZipArchiveEntry zipArchiveEntry3) => zipArchiveEntry3.FullName, StringComparer.OrdinalIgnoreCase).Any((IGrouping<string, ZipArchiveEntry> g) => g.Count() > 1))
		{
			throw new InvalidDataException("Paquete demasiado grande o con nombres duplicados.");
		}
		if (zipArchive.Entries.Any((ZipArchiveEntry zipArchiveEntry3) => zipArchiveEntry3.FullName.Contains('\\') || zipArchiveEntry3.FullName.Split('/').Any((string s) => (s == ".." || s == ".") ? true : false) || zipArchiveEntry3.FullName.StartsWith('/') || zipArchiveEntry3.FullName.Contains(':')))
		{
			throw new InvalidDataException("Ruta no permitida en el paquete.");
		}
		ZipArchiveEntry? zipArchiveEntry = zipArchive.GetEntry("project.json") ?? throw new InvalidDataException("Falta project.json.");
		if (zipArchiveEntry.Length > 4000000)
		{
			throw new InvalidDataException("Proyecto demasiado grande.");
		}
		using Stream input = zipArchiveEntry.Open();
		Project project = JsonSerializer.Deserialize<Project>(SafeFiles.ReadText(input, 4000000), Json) ?? throw new InvalidDataException("Proyecto vacío.");
		Validate(project);
		List<string> list = new List<string>();
		long num = 0L;
		Dictionary<string, string> dictionary = new Dictionary<string, string>();
		try
		{
			foreach (string item in References(project))
			{
				ZipArchiveEntry? zipArchiveEntry2 = zipArchive.GetEntry("assets/" + item) ?? throw new InvalidDataException("Falta recurso: " + item);
				string text = Guid.NewGuid().ToString("N") + Path.GetExtension(item).ToLowerInvariant();
				string text2 = Resolve(text);
				list.Add(text2);
				using (Stream input2 = zipArchiveEntry2.Open())
				{
					using FileStream output = new FileStream(text2, FileMode.CreateNew);
					num += SafeFiles.CopyLimited(input2, output, Math.Min(50000000L, 100000000 - num));
				}
				SafeFiles.Image(text2);
				dictionary[item] = text;
			}
			if (dictionary.TryGetValue(project.BackgroundAsset, out var value))
			{
				project.BackgroundAsset = value;
			}
			foreach (Layer layer in project.Layers)
			{
				if (dictionary.TryGetValue(layer.Asset, out var value2))
				{
					layer.Asset = value2;
				}
			}
			return project;
		}
		catch
		{
			foreach (string item2 in list)
			{
				try
				{
					File.Delete(item2);
				}
				catch (Exception e)
				{
					Log(e);
				}
			}
			throw;
		}
	}

	public static void Log(Exception e)
	{
		try
		{
			lock (logGate)
			{
				string text = e.ToString();
				long tickCount = Environment.TickCount64;
				if (!(text == lastError) || tickCount - lastErrorTick >= 30000)
				{
					lastError = text;
					lastErrorTick = tickCount;
					string text2 = Path.Combine(Root, "logs", "nova.log");
					if (File.Exists(text2) && new FileInfo(text2).Length > 5000000)
					{
						File.Move(text2, text2 + ".previous", overwrite: true);
					}
					File.AppendAllText(text2, DateTime.Now.ToString("s") + " " + text + Environment.NewLine);
				}
			}
		}
		catch (Exception ex)
		{
			Trace.TraceError("NOVA log: " + ex.Message);
		}
	}
}
