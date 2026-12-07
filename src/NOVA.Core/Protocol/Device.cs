using System;
using System.Buffers;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Nova;

public sealed class Device : IDisposable
{
	private sealed record Frame(byte[] Pixels, int W, int H, bool Pooled);

	private readonly CancellationTokenSource stop = new CancellationTokenSource();

	private readonly ManualResetEventSlim stopEvent = new ManualResetEventSlim(false);

	private readonly AutoResetEvent wakeEvent = new AutoResetEvent(false);

	private readonly WaitHandle[] waitHandles;

	private readonly object gate = new object();

	private readonly byte[] payload = new byte[307200];

	private readonly (int minX, int minY, int maxX, int maxY)[] dirtyRegions = new (int, int, int, int)[32];

	private IScreenPort? serial;

	private readonly Func<string, IScreenPort> createPort;

	private readonly Func<string?> detect;

	private int disposed;

	private int hasPendingFrame;

	private Frame? latest;

	private Frame? previous;

	private readonly Thread workerThread;

	private int backoff = 1;

	private int lastBright = -1;

	private int lastRotate = -1;

	private int lastWidth;

	private volatile bool reset;

	private bool off;

	private string portSetting = "";

	private long nextSend;

	public Preferences Settings;

	public string Status = "Iniciando";

	public long BytesSent;

	public long FramesSent;

	public long Generation;

	public bool Connected => serial?.IsOpen ?? false;

	public bool HasPendingFrame => Volatile.Read(ref hasPendingFrame) != 0;

	public Device(Preferences p, Func<string, IScreenPort>? createPort = null, Func<string?>? detect = null)
	{
		Settings = p;
		this.createPort = createPort ?? ((Func<string, IScreenPort>)((string name) => new SerialScreenPort(name)));
		this.detect = detect ?? new Func<string>(Protocol.Detect);
		waitHandles = new WaitHandle[] { stopEvent.WaitHandle, wakeEvent };
		workerThread = new Thread(Loop)
		{
			Name = "NOVA-USB-Device",
			IsBackground = true,
			Priority = ThreadPriority.AboveNormal
		};
		workerThread.Start();
	}

	public void Submit(byte[] pixels, int width, int height, bool pooled = false)
	{
		if (((width != 320 || height != 480) && (width != 480 || height != 320)) || pixels.Length < width * height * 4)
		{
			if (pooled)
			{
				ArrayPool<byte>.Shared.Return(pixels);
			}
			throw new ArgumentException("Fotograma incompatible: se necesitan 320 × 480 píxeles BGRA.");
		}
		lock (gate)
		{
			if (Volatile.Read(in disposed) != 0)
			{
				if (pooled)
				{
					ArrayPool<byte>.Shared.Return(pixels);
				}
				return;
			}
			if (latest != null)
			{
				Release(latest);
				RuntimeState.Metrics.Dropped++;
			}
			latest = new Frame(pixels, width, height, pooled);
			Volatile.Write(ref hasPendingFrame, 1);
		}
		Notify();
	}

	public void Notify()
	{
		try
		{
			wakeEvent.Set();
		}
		catch (ObjectDisposedException)
		{
		}
	}

	private bool WaitWakeOrStop(int timeoutMs)
	{
		if (stop.IsCancellationRequested)
		{
			return false;
		}
		int idx = WaitHandle.WaitAny(waitHandles, Math.Max(0, timeoutMs));
		return idx != 0 && !stop.IsCancellationRequested;
	}

	private bool SleepOrStop(int delayMs)
	{
		if (delayMs <= 0)
		{
			return !stop.IsCancellationRequested;
		}
		return !stopEvent.Wait(delayMs);
	}

	private static void Release(Frame? f)
	{
		if ((object)f != null && f.Pooled)
		{
			ArrayPool<byte>.Shared.Return(f.Pixels);
		}
	}

	private void Loop()
	{
		while (!stop.IsCancellationRequested)
		{
			try
			{
				if (reset || portSetting != Settings.Port)
				{
					Close();
					reset = false;
					portSetting = Settings.Port;
					backoff = 1;
				}
				PerformanceOptions options = RuntimeState.Options;
				if (Settings.Simulation || RuntimeState.Suspended)
				{
					if (RuntimeState.Suspended && serial != null && serial.IsOpen && !off)
					{
						try
						{
							Write(Protocol.Command(108));
							off = true;
						}
						catch (Exception exSuspend)
						{
							Store.Log(exSuspend);
						}
					}
					Close();
					Release(previous);
					previous = null;
					backoff = 1;
					Status = (Settings.Simulation ? "Simulación · sin envío USB" : "Suspendido");
					WaitWakeOrStop(30000);
					continue;
				}
				if (serial != null)
				{
					goto IL_02a0;
				}
				string? text = ((Settings.Port == "AUTO") ? detect() : Settings.Port);
				if (text == null)
				{
					Status = "Pantalla no detectada · reintento progresivo";
					WaitWakeOrStop(backoff * 1000);
					backoff = Math.Min(60, backoff * 2);
					continue;
				}
				serial = createPort(text);
				serial.Open();
				Generation++;
				Write(Protocol.Command(109));
				lastBright = (lastRotate = -1);
				backoff = 1;
				Status = "Conectada · " + text;
				off = false;
				goto IL_02a0;
				IL_02a0:
				bool flag = options.ScreenOff || RuntimeState.OutputOff;
				if (off != flag)
				{
					Write(Protocol.Command((byte)(flag ? 108u : 109u)));
					off = flag;
				}
				if (lastBright != Settings.Brightness && !off)
				{
					Write(Protocol.Command(110, (int)(255.0 - (double)Math.Clamp(Settings.Brightness, 0, 100) * 2.55)));
					lastBright = Settings.Brightness;
				}
				if (options.Paused || off)
				{
					WaitWakeOrStop(1000);
					continue;
				}
				int gap = 1000 / Math.Clamp(options.SendHz, 1, 30);
				long tickCount = Environment.TickCount64;
				if (tickCount < nextSend)
				{
					SleepOrStop((int)(nextSend - tickCount));
					continue;
				}
				Frame? frame;
				lock (gate)
				{
					frame = latest;
					latest = null;
					Volatile.Write(ref hasPendingFrame, 0);
				}
				if (frame == null)
				{
					WaitWakeOrStop(1000);
					continue;
				}
				try
				{
					int num = ((frame.W == 480) ? (2 + Settings.Orientation % 2) : (Settings.Orientation % 2));
					if (lastRotate != num || lastWidth != frame.W)
					{
						Write(Protocol.Orientation(frame.W, frame.H, num));
						lastRotate = num;
						lastWidth = frame.W;
						Release(previous);
						previous = null;
						if (!SleepOrStop(15)) break;
					}
					byte[]? prevPixels = previous?.Pixels;
					int w = frame.W;
					int h = frame.H;
					Span<(int minX, int minY, int maxX, int maxY)> regions = dirtyRegions;
					int regionCount = ComputeDirtyRegions(frame.Pixels, prevPixels, w, h, options.BandDiff, regions);
					if (regionCount > 0)
					{
						Stopwatch stopwatch = Stopwatch.StartNew();
						double totalEncodeMs = 0.0;
						double totalSendMs = 0.0;
						for (int rIdx = 0; rIdx < regionCount; rIdx++)
						{
							var (rx, ry, rex, rey) = regions[rIdx];
							int rw = rex - rx + 1;
							int rh = rey - ry + 1;
							stopwatch.Restart();
							int byteCount = Protocol.EncodeRgb565(frame.Pixels, w, rx, ry, rw, rh, payload);
							totalEncodeMs += stopwatch.Elapsed.TotalMilliseconds;
							stopwatch.Restart();
							Write(Protocol.Command(197, rx, ry, rex, rey));
							for (int m = 0; m < byteCount; m += 2560)
							{
								stop.Token.ThrowIfCancellationRequested();
								int chunk = Math.Min(2560, byteCount - m);
								serial.Write(payload, m, chunk);
								BytesSent += chunk;
							}
							totalSendMs += stopwatch.Elapsed.TotalMilliseconds;
						}
						RuntimeState.Metrics.EncodeMs = totalEncodeMs;
						RuntimeState.Metrics.Encoded++;
						RuntimeState.Metrics.SendMs = totalSendMs;
						FramesSent++;
						RuntimeState.Metrics.Sent++;
						nextSend = Environment.TickCount64 + gap;
					}
					else
					{
						RuntimeState.Metrics.SameFrames++;
					}
					Release(previous);
					previous = frame;
					frame = null;
				}
				finally
				{
					Release(frame);
				}
				frame = null;
			}
			catch (OperationCanceledException)
			{
				break;
			}
			catch (Exception ex2)
			{
				RuntimeState.Metrics.UsbErrors++;
				Status = ((ex2 is UnauthorizedAccessException) ? "Puerto USB ocupado o sin permiso. Cierra la app original y pulsa Reconectar." : ("Error USB: " + ex2.Message));
				Store.Log(ex2);
				Close();
				if (!Settings.Reconnect)
				{
					Settings.Simulation = true;
				}
				if (!SleepOrStop(backoff * 1000))
				{
					break;
				}
				backoff = Math.Min(60, backoff * 2);
			}
			finally
			{
				RuntimeState.Metrics.UsbBytes = BytesSent;
				RuntimeState.Metrics.DeviceState = Status;
			}
		}
		Close();
		lock (gate)
		{
			Release(latest);
			latest = null;
		}
		Release(previous);
		previous = null;
	}

	private static unsafe int ComputeDirtyRegions(
		byte[] current,
		byte[]? previous,
		int width,
		int height,
		bool allowBandDiff,
		Span<(int minX, int minY, int maxX, int maxY)> output)
	{
		if (previous == null)
		{
			output[0] = (0, 0, width - 1, height - 1);
			return 1;
		}

		const int bandHeight = 16;
		int bandCount = (height + bandHeight - 1) / bandHeight;
		Span<(int minX, int minY, int maxX, int maxY)> bands = stackalloc (int, int, int, int)[32];
		for (int b = 0; b < bandCount; b++)
		{
			bands[b] = (width, height, -1, -1);
		}

		int gMinX = width;
		int gMinY = height;
		int gMaxX = -1;
		int gMaxY = -1;

		fixed (byte* curBase = current)
		fixed (byte* prevBase = previous)
		{
			uint* cur = (uint*)curBase;
			uint* prev = (uint*)prevBase;
			for (int y = 0; y < height; y++)
			{
				int rowOff = y * width;
				int rowMinX = width;
				int rowMaxX = -1;
				for (int x = 0; x < width; x++)
				{
					if (((cur[rowOff + x] ^ prev[rowOff + x]) & 0x00F8FCF8u) != 0u)
					{
						if (rowMinX == width) rowMinX = x;
						rowMaxX = x;
					}
				}
				if (rowMaxX >= 0)
				{
					if (rowMinX < gMinX) gMinX = rowMinX;
					if (rowMaxX > gMaxX) gMaxX = rowMaxX;
					if (y < gMinY) gMinY = y;
					gMaxY = y;

					int bi = y / bandHeight;
					ref var band = ref bands[bi];
					if (rowMinX < band.minX) band.minX = rowMinX;
					if (rowMaxX > band.maxX) band.maxX = rowMaxX;
					if (y < band.minY) band.minY = y;
					band.maxY = y;
				}
			}
		}

		if (gMaxX < 0)
		{
			return 0;
		}

		if (!allowBandDiff)
		{
			output[0] = (gMinX, gMinY, gMaxX, gMaxY);
			return 1;
		}

		// Merge contiguous or cost-effective dirty bands
		int mergedCount = 0;
		for (int b = 0; b < bandCount; b++)
		{
			var curBand = bands[b];
			if (curBand.maxX < 0) continue;

			if (mergedCount > 0)
			{
				var prevBand = output[mergedCount - 1];
				int mergedMinX = Math.Min(prevBand.minX, curBand.minX);
				int mergedMaxX = Math.Max(prevBand.maxX, curBand.maxX);
				int mergedMinY = prevBand.minY;
				int mergedMaxY = curBand.maxY;
				long combinedBytes = 6L + (long)(mergedMaxX - mergedMinX + 1) * (mergedMaxY - mergedMinY + 1) * 2L;
				long separateBytes = (6L + (long)(prevBand.maxX - prevBand.minX + 1) * (prevBand.maxY - prevBand.minY + 1) * 2L)
					+ (6L + (long)(curBand.maxX - curBand.minX + 1) * (curBand.maxY - curBand.minY + 1) * 2L);
				if (combinedBytes <= separateBytes)
				{
					output[mergedCount - 1] = (mergedMinX, mergedMinY, mergedMaxX, mergedMaxY);
					continue;
				}
			}
			output[mergedCount++] = curBand;
		}

		long singleRectBytes = 6L + (long)(gMaxX - gMinX + 1) * (gMaxY - gMinY + 1) * 2L;
		long totalBandsBytes = 0;
		for (int i = 0; i < mergedCount; i++)
		{
			var r = output[i];
			totalBandsBytes += 6L + (long)(r.maxX - r.minX + 1) * (r.maxY - r.minY + 1) * 2L;
		}

		if (mergedCount > 1 && totalBandsBytes < singleRectBytes)
		{
			return mergedCount;
		}

		output[0] = (gMinX, gMinY, gMaxX, gMaxY);
		return 1;
	}

	private void Write(byte[] bytes)
	{
		serial.Write(bytes, 0, bytes.Length);
		BytesSent += bytes.Length;
	}

	private void Close()
	{
		try
		{
			serial?.Dispose();
		}
		catch (Exception e)
		{
			Store.Log(e);
		}
		serial = null;
		lastRotate = -1;
	}

	public void Reconnect()
	{
		reset = true;
		Notify();
	}

	public void Dispose()
	{
		if (Interlocked.Exchange(ref disposed, 1) == 0)
		{
			Volatile.Write(ref hasPendingFrame, 0);
			stop.Cancel();
			stopEvent.Set();
			Notify();
			if (!workerThread.Join(8000))
			{
				Store.Log(new TimeoutException("USB no terminó en 8 segundos; el proceso liberará el puerto al salir."));
				return;
			}
			wakeEvent.Dispose();
			stopEvent.Dispose();
			stop.Dispose();
		}
	}
}
