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

	private readonly SemaphoreSlim wake = new SemaphoreSlim(0, 1);

	private readonly object gate = new object();

	private readonly byte[] payload = new byte[307200];

	private IScreenPort? serial;

	private readonly Func<string, IScreenPort> createPort;

	private readonly Func<string?> detect;

	private int disposed;

	private Frame? latest;

	private Frame? previous;

	private readonly Task worker;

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

	public Device(Preferences p, Func<string, IScreenPort>? createPort = null, Func<string?>? detect = null)
	{
		Settings = p;
		this.createPort = createPort ?? ((Func<string, IScreenPort>)((string name) => new SerialScreenPort(name)));
		this.detect = detect ?? new Func<string>(Protocol.Detect);
		worker = Task.Run((Func<Task?>)Loop);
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
		}
		Notify();
	}

	public void Notify()
	{
		try
		{
			if (wake.CurrentCount == 0)
			{
				wake.Release();
			}
		}
		catch (ObjectDisposedException)
		{
		}
		catch (SemaphoreFullException)
		{
		}
	}

	private static void Release(Frame? f)
	{
		if ((object)f != null && f.Pooled)
		{
			ArrayPool<byte>.Shared.Return(f.Pixels);
		}
	}

	private async Task Loop()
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
					Close();
					Status = (Settings.Simulation ? "Simulación · sin envío USB" : "Suspendido");
					await wake.WaitAsync(3000, stop.Token);
					continue;
				}
				if (serial != null)
				{
					goto IL_02a0;
				}
				string text = ((Settings.Port == "AUTO") ? detect() : Settings.Port);
				if (text == null)
				{
					Status = "Pantalla no detectada · reintento progresivo";
					await wake.WaitAsync(backoff * 1000, stop.Token);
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
					await wake.WaitAsync(1000, stop.Token);
					continue;
				}
				int gap = 1000 / Math.Clamp(options.SendHz, 1, 30);
				long tickCount = Environment.TickCount64;
				if (tickCount < nextSend)
				{
					await Task.Delay((int)(nextSend - tickCount), stop.Token);
					continue;
				}
				Frame frame;
				lock (gate)
				{
					frame = latest;
					latest = null;
				}
				if (frame == null)
				{
					await wake.WaitAsync(1000, stop.Token);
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
						await Task.Delay(15, stop.Token);
					}
					int num2 = frame.W;
					int num3 = frame.H;
					int num4 = -1;
					int num5 = -1;
					for (int i = 0; i < frame.H; i++)
					{
						for (int j = 0; j < frame.W; j++)
						{
							int num6 = (i * frame.W + j) * 4;
							byte[] pixels = frame.Pixels;
							byte[] array = previous?.Pixels;
							if (array == null || pixels[num6] >> 3 != array[num6] >> 3 || pixels[num6 + 1] >> 2 != array[num6 + 1] >> 2 || pixels[num6 + 2] >> 3 != array[num6 + 2] >> 3)
							{
								num2 = Math.Min(num2, j);
								num3 = Math.Min(num3, i);
								num4 = Math.Max(num4, j);
								num5 = Math.Max(num5, i);
							}
						}
					}
					if (num4 >= 0)
					{
						Stopwatch stopwatch = Stopwatch.StartNew();
						int num7 = 0;
						for (int k = num3; k <= num5; k++)
						{
							for (int l = num2; l <= num4; l++)
							{
								int num8 = (k * frame.W + l) * 4;
								byte[] pixels2 = frame.Pixels;
								ushort num9 = (ushort)((pixels2[num8 + 2] >> 3 << 11) | (pixels2[num8 + 1] >> 2 << 5) | (pixels2[num8] >> 3));
								payload[num7++] = (byte)num9;
								payload[num7++] = (byte)(num9 >> 8);
							}
						}
						RuntimeState.Metrics.EncodeMs = stopwatch.Elapsed.TotalMilliseconds;
						RuntimeState.Metrics.Encoded++;
						stopwatch.Restart();
						Write(Protocol.Command(197, num2, num3, num4, num5));
						for (int m = 0; m < num7; m += 2560)
						{
							stop.Token.ThrowIfCancellationRequested();
							int num10 = Math.Min(2560, num7 - m);
							serial.Write(payload, m, num10);
							BytesSent += num10;
						}
						RuntimeState.Metrics.SendMs = stopwatch.Elapsed.TotalMilliseconds;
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
				try
				{
					await Task.Delay(backoff * 1000, stop.Token);
				}
				catch (OperationCanceledException)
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
			stop.Cancel();
			Notify();
			if (!worker.Wait(8000))
			{
				Store.Log(new TimeoutException("USB no terminó en 8 segundos; el proceso liberará el puerto al salir."));
				return;
			}
			wake.Dispose();
			stop.Dispose();
		}
	}
}
