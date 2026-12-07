using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Nova;

public sealed class Renderer
{
	private sealed record Frames(BitmapSource[] Images, int[] Delays, int Total);

	private readonly record struct TextCacheKey(string Text, string Font, double FontSize, string Color, double Width, bool IsIcon);

	private readonly record struct StaticLayerSignature(
		string Kind,
		double Width,
		double Height,
		string Text,
		string Color,
		string Fill,
		string Font,
		double FontSize,
		string Align,
		double Stroke,
		double Radius,
		double Shadow);

	private readonly DrawingVisual renderVisual = new();

	private RenderTargetBitmap? reusable;

	private readonly ImageLruCache<Frames> images = new(48L * 1024L * 1024L);

	private readonly HashSet<string> pendingAsyncGifs = new(StringComparer.OrdinalIgnoreCase);

	private readonly Dictionary<TextCacheKey, FormattedText> texts = new();

	private readonly Dictionary<string, (StaticLayerSignature Sig, DrawingGroup Drawing)> staticLayers = new();

	private RenderTargetBitmap? background;

	private string bgColor = "";
	private string bgAsset = "";
	private int bgWidth;
	private int bgHeight;

	private readonly ConcurrentDictionary<string, long> failedImages = new(StringComparer.OrdinalIgnoreCase);

	private readonly List<double> chartScratch = new(128);

	private static readonly Dictionary<string, Brush> brushCache = new Dictionary<string, Brush>();

	private static readonly Dictionary<(string Color, double Width), Pen> penCache = new();

	private static readonly Dictionary<string, Typeface> typefaceCache = new(StringComparer.OrdinalIgnoreCase);

	private static readonly Dictionary<(double W, double H), RectangleGeometry> clipCache = new();

	private static Typeface GetTypeface(string fontFamily)
	{
		lock (typefaceCache)
		{
			if (!typefaceCache.TryGetValue(fontFamily, out Typeface? tf))
			{
				tf = new Typeface(fontFamily);
				if (typefaceCache.Count > 128)
				{
					typefaceCache.Clear();
				}
				typefaceCache[fontFamily] = tf;
			}
			return tf;
		}
	}

	private static RectangleGeometry GetClipRect(double w, double h)
	{
		(double, double) key = (w, h);
		lock (clipCache)
		{
			if (!clipCache.TryGetValue(key, out RectangleGeometry? geo))
			{
				geo = new RectangleGeometry(new Rect(0.0, 0.0, w, h));
				geo.Freeze();
				if (clipCache.Count > 256)
				{
					clipCache.Clear();
				}
				clipCache[key] = geo;
			}
			return geo;
		}
	}

	public bool AsyncGifLoading { get; set; }

	public event Action<string>? ImageReady;

	public long ImageCacheHits => images.Hits;
	public long ImageCacheMisses => images.Misses;
	public long ImageCacheBytes => images.TotalBytes;
	public int ImageCacheEntries => images.Count;

	private static Pen GetPen(string color, double width)
	{
		double w = Math.Max(0.0, Math.Round(width, 2));
		(string, double) key = (color, w);
		lock (penCache)
		{
			if (penCache.TryGetValue(key, out Pen? existing))
			{
				return existing;
			}
		}
		Pen p = new Pen(Brush(color), w);
		p.Freeze();
		lock (penCache)
		{
			if (penCache.Count > 512)
			{
				penCache.Clear();
			}
			penCache[key] = p;
		}
		return p;
	}

	public void Invalidate()
	{
		staticLayers.Clear();
		background = null;
		failedImages.Clear();
	}

	public void InvalidateLayer(string layerId)
	{
		if (!string.IsNullOrEmpty(layerId))
		{
			staticLayers.Remove(layerId);
		}
	}

	public int StaticLayerCacheCount => staticLayers.Count;

	private static int SelectGifFrameIndex(Frames frames)
	{
		if (frames.Images.Length <= 1 || frames.Total <= 0)
		{
			return 0;
		}
		long elapsed = Environment.TickCount64 % frames.Total;
		int idx = 0;
		while (idx < frames.Delays.Length - 1 && elapsed >= frames.Delays[idx])
		{
			elapsed -= frames.Delays[idx++];
		}
		return idx;
	}

	private void ConsiderGifInterval(string asset, ref int minInterval)
	{
		if (string.IsNullOrEmpty(asset) || !asset.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
		{
			return;
		}
		Image(asset);
		if (images.TryGet(asset, out Frames? value) && value != null)
		{
			for (int i = 0; i < value.Delays.Length; i++)
			{
				if (value.Delays[i] < minInterval)
				{
					minInterval = value.Delays[i];
				}
			}
		}
	}

	public int VisualInterval(Project p)
	{
		int num = 60000;
		ConsiderGifInterval(p.BackgroundAsset, ref num);
		List<Layer> layers = p.Layers;
		for (int i = 0; i < layers.Count; i++)
		{
			Layer layer = layers[i];
			if (!layer.Visible)
			{
				continue;
			}
			if (layer.Kind == "Image")
			{
				ConsiderGifInterval(layer.Asset, ref num);
			}
			else if (layer.Kind == "Analog")
			{
				num = Math.Min(num, 1000);
			}
			else if (layer.Kind == "Clock")
			{
				int val;
				if (layer.Text.Contains('f'))
				{
					val = 16;
				}
				else if (layer.Text.Contains('s') || new ReadOnlySpan<string>(new string[9] { "T", "F", "G", "o", "O", "r", "R", "u", "U" }).Contains(layer.Text))
				{
					val = 1000;
				}
				else
				{
					val = ((layer.Text.Contains('m') || layer.Text == "t" || layer.Text == "g") ? 1000 : 60000);
				}
				num = Math.Min(num, val);
			}
		}
		return num;
	}

	private void AccumulateGifStamp(string asset, ref long stamp)
	{
		if (string.IsNullOrEmpty(asset) || !asset.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
		{
			return;
		}
		Image(asset);
		if (images.TryGet(asset, out Frames? value) && value != null)
		{
			stamp = stamp * 397 + SelectGifFrameIndex(value);
		}
	}

	public long AnimationStamp(Project p)
	{
		long num = 0L;
		AccumulateGifStamp(p.BackgroundAsset, ref num);
		List<Layer> layers = p.Layers;
		for (int i = 0; i < layers.Count; i++)
		{
			Layer layer = layers[i];
			if (!layer.Visible)
			{
				continue;
			}
			if (layer.Kind == "Image")
			{
				AccumulateGifStamp(layer.Asset, ref num);
			}
			else if (layer.Kind == "Analog")
			{
				num = num * 397 + DateTime.Now.Second;
			}
			else if (layer.Kind == "Clock")
			{
				num = num * 397 + Clock(layer.Text).GetHashCode();
			}
		}
		return num;
	}

	public static Brush Brush(string c)
	{
		lock (brushCache)
		{
			if (brushCache.TryGetValue(c, out Brush value))
			{
				return value;
			}
		}
		try
		{
			SolidColorBrush solidColorBrush = (SolidColorBrush)new BrushConverter().ConvertFromString(c);
			solidColorBrush.Freeze();
			lock (brushCache)
			{
				if (brushCache.Count > 256)
				{
					brushCache.Clear();
				}
				brushCache[c] = solidColorBrush;
			}
			return solidColorBrush;
		}
		catch (Exception e)
		{
			Store.Log(e);
			return Brushes.Transparent;
		}
	}

	public bool Animated(Project p)
	{
		if (!string.IsNullOrEmpty(p.BackgroundAsset) && p.BackgroundAsset.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}
		List<Layer> layers = p.Layers;
		for (int i = 0; i < layers.Count; i++)
		{
			Layer l = layers[i];
			if (!l.Visible)
			{
				continue;
			}
			if (l.Kind is "Clock" or "Analog")
			{
				return true;
			}
			if (l.Kind == "Image" && !string.IsNullOrEmpty(l.Asset) && l.Asset.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
		}
		return false;
	}

	private static long EstimateBytes(BitmapSource[] frames)
	{
		long total = 0;
		for (int i = 0; i < frames.Length; i++)
		{
			total += (long)frames[i].PixelWidth * frames[i].PixelHeight * 4L;
		}
		return Math.Max(1, total);
	}

	private BitmapSource? Image(string asset)
	{
		if (string.IsNullOrEmpty(asset))
		{
			return null;
		}
		if (failedImages.TryGetValue(asset, out var value) && Environment.TickCount64 < value)
		{
			return null;
		}
		try
		{
			if (!images.TryGet(asset, out Frames? value2) || value2 == null)
			{
				if (asset.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
				{
					string resolvedGif = Store.Resolve(asset);
					if (AsyncGifLoading)
					{
						lock (pendingAsyncGifs)
						{
							if (pendingAsyncGifs.Add(asset))
							{
								_ = System.Threading.Tasks.Task.Run(() =>
								{
									try
									{
										(BitmapSource[] f, int[] d) = GifFrames.Decode(resolvedGif);
										Frames loaded = new(f, d, d.Sum());
										images.Put(asset, loaded, EstimateBytes(f));
										ImageReady?.Invoke(asset);
									}
									catch (Exception ex)
									{
										Store.Log(ex);
										failedImages[asset] = Environment.TickCount64 + 30000;
									}
									finally
									{
										lock (pendingAsyncGifs) pendingAsyncGifs.Remove(asset);
									}
								});
							}
						}
						return null;
					}
					(BitmapSource[] frames, int[] delays) = GifFrames.Decode(resolvedGif);
					value2 = new Frames(frames, delays, delays.Sum());
					images.Put(asset, value2, EstimateBytes(frames));
				}
				else
				{
					string resolved = Store.Resolve(asset);
					SafeFiles.Image(resolved);
					using FileStream bitmapStream = File.OpenRead(resolved);
					BitmapDecoder bitmapDecoder = BitmapDecoder.Create(bitmapStream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
					if (bitmapDecoder.Frames[0].PixelWidth > 8192 || bitmapDecoder.Frames[0].PixelHeight > 8192 || bitmapDecoder.Frames.Count > 600)
					{
						throw new InvalidDataException("Imagen demasiado grande.");
					}
					BitmapFrame bitmapFrame = bitmapDecoder.Frames[0];
					BitmapSource bitmapSource = bitmapFrame;
					if (Math.Max(bitmapFrame.PixelWidth, bitmapFrame.PixelHeight) > 960)
					{
						double num = 960.0 / (double)Math.Max(bitmapFrame.PixelWidth, bitmapFrame.PixelHeight);
						bitmapSource = new WriteableBitmap(new TransformedBitmap(bitmapFrame, new ScaleTransform(num, num)));
					}
					bitmapSource.Freeze();
					BitmapSource[] array = new BitmapSource[1] { bitmapSource };
					int[] array2 = new int[1] { 1000 };
					value2 = new Frames(array, array2, 1000);
					images.Put(asset, value2, EstimateBytes(array));
				}
			}
			if (value2.Images.Length == 1)
			{
				return value2.Images[0];
			}
			return value2.Images[SelectGifFrameIndex(value2)];
		}
		catch (Exception ex)
		{
			Store.Log(ex);
			SafeFiles.Notice("No se pudo cargar la imagen «" + asset + "»: " + ex.Message);
			failedImages[asset] = Environment.TickCount64 + 30000;
			return null;
		}
	}

	private void Picture(DrawingContext dc, string asset, Rect rect)
	{
		BitmapSource bitmapSource = Image(asset);
		if (bitmapSource != null)
		{
			double num = Math.Max(rect.Width / (double)bitmapSource.PixelWidth, rect.Height / (double)bitmapSource.PixelHeight);
			double num2 = (double)bitmapSource.PixelWidth * num;
			double num3 = (double)bitmapSource.PixelHeight * num;
			RectangleGeometry clip = (rect.X == 0.0 && rect.Y == 0.0) ? GetClipRect(rect.Width, rect.Height) : new RectangleGeometry(rect);
			dc.PushClip(clip);
			dc.DrawImage(bitmapSource, new Rect(rect.X + (rect.Width - num2) / 2.0, rect.Y + (rect.Height - num3) / 2.0, num2, num3));
			dc.Pop();
		}
	}

	public RenderTargetBitmap Render(Project p, Sensors sensors, bool reuse = false)
	{
		if (!reuse)
		{
			staticLayers.Clear();
		}
		DrawingVisual drawingVisual = reuse ? renderVisual : new DrawingVisual();
		Rect canvasRect = new Rect(0.0, 0.0, p.Width, p.Height);
		using (DrawingContext drawingContext = drawingVisual.RenderOpen())
		{
			if (!p.BackgroundAsset.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
			{
				if (background == null || bgWidth != p.Width || bgHeight != p.Height || bgColor != p.Background || bgAsset != p.BackgroundAsset)
				{
					DrawingVisual drawingVisual2 = new DrawingVisual();
					using (DrawingContext drawingContext2 = drawingVisual2.RenderOpen())
					{
						drawingContext2.DrawRectangle(Brushes.Black, null, canvasRect);
						drawingContext2.DrawRectangle(Brush(p.Background), null, canvasRect);
						Picture(drawingContext2, p.BackgroundAsset, canvasRect);
					}
					background = new RenderTargetBitmap(p.Width, p.Height, 96.0, 96.0, PixelFormats.Pbgra32);
					background.Render(drawingVisual2);
					background.Freeze();
					bgColor = p.Background;
					bgAsset = p.BackgroundAsset;
					bgWidth = p.Width;
					bgHeight = p.Height;
				}
				drawingContext.DrawImage(background, canvasRect);
			}
			else
			{
				drawingContext.DrawRectangle(Brushes.Black, null, canvasRect);
				drawingContext.DrawRectangle(Brush(p.Background), null, canvasRect);
				Picture(drawingContext, p.BackgroundAsset, canvasRect);
			}
			drawingContext.PushClip(GetClipRect(p.Width, p.Height));
			List<Layer> layers = p.Layers;
			if (staticLayers.Count > layers.Count + 64)
			{
				staticLayers.Clear();
			}
			for (int i = 0; i < layers.Count; i++)
			{
				Layer item = layers[i];
				if (!item.Visible)
				{
					continue;
				}
				bool pushedOpacity = item.Opacity < 0.999;
				if (pushedOpacity)
				{
					drawingContext.PushOpacity(item.Opacity);
				}
				bool pushedRotate = Math.Abs(item.Rotation) > 0.001;
				if (pushedRotate)
				{
					drawingContext.PushTransform(new RotateTransform(item.Rotation, item.X + item.Width / 2.0, item.Y + item.Height / 2.0));
				}
				bool pushedTranslate = Math.Abs(item.X) > 0.001 || Math.Abs(item.Y) > 0.001;
				if (pushedTranslate)
				{
					drawingContext.PushTransform(new TranslateTransform(item.X, item.Y));
				}
				bool isStatic = item.Kind is "Text" or "Icon" or "Rectangle" or "Ellipse" or "Line" && string.IsNullOrEmpty(item.Sensor);
				if (isStatic)
				{
					StaticLayerSignature sig = new(
						item.Kind,
						item.Width,
						item.Height,
						item.Text,
						item.Color,
						item.Fill,
						item.Font,
						item.FontSize,
						item.Align,
						item.Stroke,
						item.Radius,
						item.Shadow);
					if (!staticLayers.TryGetValue(item.Id, out (StaticLayerSignature Sig, DrawingGroup Drawing) cached) || cached.Sig != sig)
					{
						DrawingGroup built = new();
						using (DrawingContext dc = built.Open())
						{
							Draw(dc, item, sensors);
						}
						built.Freeze();
						cached = (sig, built);
						staticLayers[item.Id] = cached;
					}
					drawingContext.DrawDrawing(cached.Drawing);
				}
				else
				{
					Draw(drawingContext, item, sensors);
				}
				if (pushedTranslate)
				{
					drawingContext.Pop();
				}
				if (pushedRotate)
				{
					drawingContext.Pop();
				}
				if (pushedOpacity)
				{
					drawingContext.Pop();
				}
			}
			drawingContext.Pop();
		}
		RenderTargetBitmap renderTargetBitmap;
		if (reuse)
		{
			renderTargetBitmap = ((reusable != null && reusable.PixelWidth == p.Width && reusable.PixelHeight == p.Height) ? reusable : (reusable = new RenderTargetBitmap(p.Width, p.Height, 96.0, 96.0, PixelFormats.Pbgra32)));
		}
		else
		{
			renderTargetBitmap = new RenderTargetBitmap(p.Width, p.Height, 96.0, 96.0, PixelFormats.Pbgra32);
		}
		if (reuse)
		{
			renderTargetBitmap.Clear();
		}
		renderTargetBitmap.Render(drawingVisual);
		if (!reuse)
		{
			renderTargetBitmap.Freeze();
		}
		return renderTargetBitmap;
	}

	private void Draw(DrawingContext dc, Layer l, Sensors sensors)
	{
		Rect rect = new Rect(0.0, 0.0, l.Width, l.Height);
		Reading? reading = null;
		double? v = null;
		if (!string.IsNullOrEmpty(l.Sensor))
		{
			(reading, v) = sensors.GetWithVisual(l.Sensor);
		}
		string color = l.Color;
		double? num = reading?.Value;
		if (num.HasValue && l.Rules.Count > 0)
		{
			double valueOrDefault = num.GetValueOrDefault();
			double bestAbove = double.NegativeInfinity;
			for (int i = 0; i < l.Rules.Count; i++)
			{
				Rule item = l.Rules[i];
				if (valueOrDefault >= item.Above && item.Above >= bestAbove)
				{
					bestAbove = item.Above;
					color = item.Color;
				}
			}
		}
		Brush brush = Brush(color);
		Pen pen = GetPen(color, l.Stroke);
		double num2 = (v.HasValue ? Math.Clamp(v.Value / Math.Max(0.0001, l.Maximum), 0.0, 1.0) : 0.0);
		if (l.Shadow > 0.0)
		{
			dc.PushOpacity(0.2);
			dc.DrawRoundedRectangle(Brushes.Black, null, new Rect(l.Shadow, l.Shadow, l.Width, l.Height), l.Radius, l.Radius);
			dc.Pop();
		}
		bool staleVisual = reading is { IsStaleValue: true } && v.HasValue && l.Kind is "Bar" or "Gauge" or "Chart";
		if (staleVisual)
		{
			dc.PushOpacity(0.78);
		}
		switch (l.Kind)
		{
		case "Image":
			Picture(dc, l.Asset, rect);
			break;
		case "Rectangle":
			dc.DrawRoundedRectangle(Brush(l.Fill), pen, rect, l.Radius, l.Radius);
			break;
		case "Ellipse":
			dc.DrawEllipse(Brush(l.Fill), pen, new Point(l.Width / 2.0, l.Height / 2.0), l.Width / 2.0, l.Height / 2.0);
			break;
		case "Line":
			dc.DrawLine(pen, new Point(0.0, 0.0), new Point(l.Width, l.Height));
			break;
		case "Bar":
			dc.DrawRoundedRectangle(Brush(l.Fill), null, rect, l.Radius, l.Radius);
			dc.DrawRoundedRectangle(brush, null, new Rect(0.0, 0.0, l.Width * num2, l.Height), l.Radius, l.Radius);
			if (!v.HasValue)
			{
				DrawText(dc, "N/D", l, color, brush);
			}
			break;
		case "Gauge":
		{
			double num3 = Math.Max(1.0, Math.Min(l.Width, l.Height) / 2.0 - l.Stroke);
			Point center = new Point(l.Width / 2.0, l.Height / 2.0);
			double strokeW = Math.Max(1.0, l.Stroke);
			dc.DrawEllipse(null, GetPen(l.Fill, strokeW), center, num3, num3);
			if (num2 > 0.0)
			{
				double num4 = Math.Min(0.99999, num2) * Math.PI * 2.0;
				StreamGeometry streamGeometry = new StreamGeometry();
				using (StreamGeometryContext streamGeometryContext = streamGeometry.Open())
				{
					streamGeometryContext.BeginFigure(new Point(center.X, center.Y - num3), isFilled: false, isClosed: false);
					streamGeometryContext.ArcTo(new Point(center.X + Math.Sin(num4) * num3, center.Y - Math.Cos(num4) * num3), new Size(num3, num3), 0.0, num4 > Math.PI, SweepDirection.Clockwise, isStroked: true, isSmoothJoin: false);
				}
				streamGeometry.Freeze();
				dc.DrawGeometry(null, GetPen(color, strokeW), streamGeometry);
			}
			DrawText(dc, Number(v, l, reading), l, color, brush);
			break;
		}
		case "Chart":
		{
			dc.DrawRectangle(Brush(l.Fill), null, rect);
			if (reading != null && reading.Value.HasValue)
			{
				sensors.CopyTrail(l.Sensor, chartScratch);
			}
			else
			{
				chartScratch.Clear();
			}
			if (chartScratch.Count > 1)
			{
				StreamGeometry streamGeometry2 = new StreamGeometry();
				using (StreamGeometryContext streamGeometryContext2 = streamGeometry2.Open())
				{
					streamGeometryContext2.BeginFigure(new Point(0.0, l.Height * (1.0 - Math.Clamp(chartScratch[0] / Math.Max(0.001, l.Maximum), 0.0, 1.0))), isFilled: false, isClosed: false);
					for (int num5 = 1; num5 < chartScratch.Count; num5++)
					{
						streamGeometryContext2.LineTo(new Point((double)num5 * l.Width / (double)(chartScratch.Count - 1), l.Height * (1.0 - Math.Clamp(chartScratch[num5] / Math.Max(0.001, l.Maximum), 0.0, 1.0))), isStroked: true, isSmoothJoin: false);
					}
				}
				streamGeometry2.Freeze();
				dc.DrawGeometry(null, pen, streamGeometry2);
			}
			else
			{
				DrawText(dc, "N/D", l, color, brush);
			}
			break;
		}
		case "Analog":
		{
			double num6 = Math.Min(l.Width, l.Height) / 2.0 - 2.0;
			Point point = new Point(l.Width / 2.0, l.Height / 2.0);
			dc.DrawEllipse(Brush(l.Fill), pen, point, num6, num6);
			for (int num7 = 0; num7 < 12; num7++)
			{
				double num8 = (double)num7 * Math.PI / 6.0;
				dc.DrawLine(pen, new Point(point.X + Math.Sin(num8) * num6 * 0.87, point.Y - Math.Cos(num8) * num6 * 0.87), new Point(point.X + Math.Sin(num8) * num6 * 0.94, point.Y - Math.Cos(num8) * num6 * 0.94));
			}
			DateTime now = DateTime.Now;
			Hand(dc, point, num6 * 0.5, ((double)(now.Hour % 12) + (double)now.Minute / 60.0) * Math.PI / 6.0, color, 3.0);
			Hand(dc, point, num6 * 0.75, (double)now.Minute * Math.PI / 30.0, color, 2.0);
			Hand(dc, point, num6 * 0.8, (double)now.Second * Math.PI / 30.0, "#7ca9b8", 1.0);
			break;
		}
		default:
		{
			string s;
			if (l.Kind == "Sensor")
			{
				s = Number(v, l, reading);
			}
			else
			{
				s = ((l.Kind == "Clock") ? Clock(l.Text) : l.Text);
			}
			DrawText(dc, s, l, color, brush);
			break;
		}
		}
		if (staleVisual)
		{
			dc.Pop();
		}
	}

	private static void Hand(DrawingContext dc, Point p, double r, double angle, string color, double width)
	{
		dc.DrawLine(GetPen(color, width), p, new Point(p.X + Math.Sin(angle) * r, p.Y - Math.Cos(angle) * r));
	}

	private static string Clock(string format)
	{
		try
		{
			return DateTime.Now.ToString(format, CultureInfo.CurrentCulture);
		}
		catch
		{
			return "Formato inválido";
		}
	}

	private static string Number(double? v, Layer l, Reading? reading)
	{
		if (!v.HasValue)
		{
			return "N/D";
		}
		try
		{
			string formatted = v.Value.ToString(l.Format, CultureInfo.CurrentCulture) + (string.IsNullOrEmpty(l.Unit) ? "" : (" " + l.Unit));
			if (reading is { IsStaleValue: true } && l.Kind == "Sensor")
			{
				int age = Math.Max(1, reading.AgeSeconds(Environment.TickCount64));
				return $"{formatted} ({age}s)";
			}
			return formatted;
		}
		catch
		{
			return "Formato inválido";
		}
	}

	private void DrawText(DrawingContext dc, string s, Layer l, string color, Brush brush)
	{
		bool isIcon = l.Kind == "Icon";
		string font = isIcon ? "Segoe Fluent Icons" : l.Font;
		TextCacheKey key = new(s, font, l.FontSize, color, l.Width, isIcon);
		if (!texts.TryGetValue(key, out FormattedText? value))
		{
			value = new FormattedText(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, GetTypeface(font), Math.Clamp(l.FontSize, 1.0, 512.0), brush, 1.0)
			{
				MaxTextWidth = Math.Max(1.0, l.Width),
				Trimming = TextTrimming.CharacterEllipsis
			};
			if (texts.Count > 600)
			{
				texts.Clear();
			}
			texts[key] = value;
		}
		double x;
		if (l.Align == "Center")
		{
			x = (l.Width - value.Width) / 2.0;
		}
		else
		{
			x = ((l.Align == "Right") ? (l.Width - value.Width) : 0.0);
		}
		dc.PushClip(GetClipRect(l.Width, l.Height));
		dc.DrawText(value, new Point(x, Math.Max(0.0, (l.Height - value.Height) / 2.0)));
		dc.Pop();
	}

	public static byte[] RentPixels(BitmapSource frame)
	{
		byte[] array = ArrayPool<byte>.Shared.Rent(frame.PixelWidth * frame.PixelHeight * 4);
		frame.CopyPixels(array, frame.PixelWidth * 4, 0);
		return array;
	}

	public static byte[] Pixels(BitmapSource frame)
	{
		byte[] array = new byte[frame.PixelWidth * frame.PixelHeight * 4];
		frame.CopyPixels(array, frame.PixelWidth * 4, 0);
		return array;
	}

	public static void Save(BitmapSource frame, string path)
	{
		using FileStream stream = File.Create(path);
		PngBitmapEncoder pngBitmapEncoder = new PngBitmapEncoder();
		pngBitmapEncoder.Frames.Add(BitmapFrame.Create(frame));
		pngBitmapEncoder.Save(stream);
	}
}
