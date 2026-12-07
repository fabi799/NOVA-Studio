using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using LibreHardwareMonitor.Hardware;

namespace Nova;

public sealed class Sensors : IDisposable
{
	private struct Mem
	{
		public uint Length;

		public uint Load;

		public ulong Total;

		public ulong Available;

		public ulong TotalPage;

		public ulong AvailablePage;

		public ulong TotalVirtual;

		public ulong AvailableVirtual;

		public ulong Extended;
	}

	private readonly Computer computer = new Computer();

	private readonly bool elevated = Startup.Elevated;

	private readonly CancellationTokenSource stop = new CancellationTokenSource();

	private readonly ManualResetEventSlim stopEvent = new ManualResetEventSlim(false);

	private readonly AutoResetEvent wakeEvent = new AutoResetEvent(false);

	private readonly WaitHandle[] waitHandles;

	private readonly object sync = new object();

	private readonly PresentCapture presents = new PresentCapture();

	private readonly Dictionary<string, Reading> values = new Dictionary<string, Reading>();

	private readonly Dictionary<string, (IHardware hardware, ISensor sensor)> bindings = new Dictionary<string, (IHardware, ISensor)>();

	private readonly Dictionary<string, Queue<double>> history = new Dictionary<string, Queue<double>>();

	private readonly Dictionary<string, long> due = new Dictionary<string, long>();

	private readonly Dictionary<string, int> failures = new Dictionary<string, int>();

	private readonly Dictionary<string, (double value, long time)> smooth = new Dictionary<string, (double, long)>();

	private readonly HashSet<string> dueReset = new HashSet<string>();

	private readonly HashSet<string> pollActive = new HashSet<string>();

	private readonly List<string> pollDue = new List<string>(32);

	private readonly HashSet<IHardware> pollFailedHw = new HashSet<IHardware>();

	private readonly HashSet<IHardware> pollBatchHw = new HashSet<IHardware>();

	private readonly List<string> expireScratch = new List<string>(32);

	private HashSet<string> chartDemand = new HashSet<string>();

	private HashSet<string> demand = new HashSet<string>();

	private bool all;

	private bool fpsRunning;

	private volatile bool reschedule;

	private Thread? workerThread;

	private int diskReadInFlight;

	private long revision;

	private long nextExpiry;

	private int disposed;

	public int Interval = 1000;

	public string Status = "Inicializando sensores";

	public string? WorkerThreadName { get; private set; }

	public bool WorkerIsThreadPool { get; private set; }

	public Sensors()
	{
		waitHandles = new WaitHandle[] { stopEvent.WaitHandle, wakeEvent };
	}

	public long Revision
	{
		get
		{
			Expire();
			return Interlocked.Read(in revision);
		}
	}

	public IReadOnlyList<Reading> Snapshot
	{
		get
		{
			Expire();
			lock (sync)
			{
				return (from r in values.Values.Select(Fresh)
					orderby r.Device, r.Type, r.Name
					select r).ToArray();
			}
		}
	}

	public void SetCharts(IEnumerable<string> ids)
	{
		lock (sync)
		{
			chartDemand = ids.ToHashSet();
		}
	}

	public Reading? Get(string id)
	{
		Expire();
		lock (sync)
		{
			Reading value;
			return values.TryGetValue(id, out value) ? Fresh(value) : null;
		}
	}

	private static Reading Fresh(Reading r)
	{
		if (!r.Value.HasValue)
		{
			return r;
		}
		long now = Environment.TickCount64;
		int interval = RuntimeState.SensorInterval(r.Id, RuntimeState.Category(r));
		if (IsHardExpired(r, now, interval))
		{
			return r with
			{
				Value = null,
				IsStaleValue = false,
				State = "Obsoleto"
			};
		}
		if (IsSoftStale(r, now, interval))
		{
			int ageSec = Math.Max(1, r.AgeSeconds(now));
			return r with
			{
				IsStaleValue = true,
				State = $"En caché ({ageSec}s)"
			};
		}
		return r;
	}

	public double[] Trail(string id)
	{
		lock (sync)
		{
			Queue<double> value;
			return history.TryGetValue(id, out value) ? value.ToArray() : Array.Empty<double>();
		}
	}

	public void CopyTrail(string id, List<double> destination)
	{
		destination.Clear();
		lock (sync)
		{
			if (history.TryGetValue(id, out Queue<double>? value))
			{
				foreach (double sample in value)
				{
					destination.Add(sample);
				}
			}
		}
	}

	public (Reading? Reading, double? Visual) GetWithVisual(string id)
	{
		Expire();
		lock (sync)
		{
			if (!values.TryGetValue(id, out Reading? raw))
			{
				return (null, null);
			}
			Reading fresh = Fresh(raw);
			double? val = fresh.Value;
			if (!val.HasValue || RuntimeState.Options.SmoothMs == 0)
			{
				return (fresh, val);
			}
			long tickCount = Environment.TickCount64;
			if (!smooth.TryGetValue(id, out (double value, long time) prev))
			{
				smooth[id] = (val.Value, tickCount);
				return (fresh, val);
			}
			if (tickCount - prev.time < 16)
			{
				return (fresh, prev.value);
			}
			double alpha = 1.0 - Math.Exp((double)(-(tickCount - prev.time)) / (double)Math.Max(1, RuntimeState.Options.SmoothMs));
			double next = prev.value + (val.Value - prev.value) * alpha;
			smooth[id] = (next, tickCount);
			return (fresh, next);
		}
	}

	public double? Visual(string id)
	{
		return GetWithVisual(id).Visual;
	}

	public bool HasPendingSmoothing(IEnumerable<string> ids, double epsilon = 0.05)
	{
		if (RuntimeState.Options.SmoothMs <= 0)
		{
			return false;
		}
		lock (sync)
		{
			foreach (string id in ids)
			{
				if (values.TryGetValue(id, out Reading? r) && r.Value.HasValue && smooth.TryGetValue(id, out (double value, long time) s))
				{
					if (Math.Abs(r.Value.Value - s.value) > epsilon)
					{
						return true;
					}
				}
			}
			return false;
		}
	}

	public void RefreshIntervals()
	{
		reschedule = true;
		Signal();
	}

	public void SetDemand(IEnumerable<string> ids, bool includeAll = false)
	{
		lock (sync)
		{
			HashSet<string> hashSet = ids.Where((string i) => !string.IsNullOrEmpty(i)).ToHashSet();
			if (hashSet.SetEquals(demand) && all == includeAll)
			{
				return;
			}
			foreach (string item in hashSet.Except(demand))
			{
				dueReset.Add(item);
			}
			demand = hashSet;
			all = includeAll;
		}
		Signal();
	}

	private void Signal()
	{
		try
		{
			wakeEvent.Set();
		}
		catch (ObjectDisposedException)
		{
		}
	}

	public void Start(bool board)
	{
		if (workerThread != null)
		{
			return;
		}
		workerThread = new Thread(() => RunSensorLoop(board))
		{
			Name = "NOVA-Sensors",
			IsBackground = true,
			Priority = ThreadPriority.BelowNormal
		};
		workerThread.Start();
	}

	private void RunSensorLoop(bool board)
	{
		WorkerThreadName = Thread.CurrentThread.Name;
		WorkerIsThreadPool = Thread.CurrentThread.IsThreadPoolThread;
		try
		{
			computer.IsCpuEnabled = true;
			computer.IsGpuEnabled = true;
			computer.IsMemoryEnabled = true;
			computer.IsStorageEnabled = true;
			computer.IsNetworkEnabled = true;
			computer.IsMotherboardEnabled = board;
			computer.IsControllerEnabled = board;
			computer.Open();
			foreach (IHardware item in computer.Hardware)
			{
				Discover(item);
			}
			ScheduleDiskReadAsync();
			lock (sync)
			{
				SystemRead();
				Aliases();
				values["present.fps"] = new Reading("present.fps", "Presentaciones de la aplicación (ETW)", "Ventana en primer plano", "FPS", "FPS", null);
				values["present.ms"] = new Reading("present.ms", "Intervalo entre presentaciones (ETW)", "Ventana en primer plano", "FPS", "ms", null);
			}
			Interlocked.Increment(ref revision);
			Reading? valueOrDefault = values.GetValueOrDefault("cpu.temp");
			Status = ((((object)valueOrDefault == null || !valueOrDefault.Value.HasValue) && !Startup.Elevated) ? "CPU sin acceso: reinicia NOVA elevada (Rendimiento)" : "Sensores listos · actualización por demanda");
			while (!stop.IsCancellationRequested)
			{
				int value;
				try
				{
					value = Poll();
				}
				catch (Exception ex)
				{
					RuntimeState.Metrics.SensorErrors++;
					Store.Log(ex);
					Status = "Error temporal de sensores: " + ex.Message;
					long nowErr = Environment.TickCount64;
					lock (sync)
					{
						string[] array = values.Keys.ToArray();
						foreach (string key in array)
						{
							Reading prev = values[key];
							int interval = RuntimeState.SensorInterval(key, RuntimeState.Category(prev));
							if (prev.Value.HasValue && prev.LastValidTick > 0 && (nowErr - prev.LastValidTick) <= HoldLimitMs(interval))
							{
								int ageSec = Math.Max(1, prev.AgeSeconds(nowErr));
								values[key] = prev with
								{
									IsStaleValue = true,
									State = $"En caché ({ageSec}s)"
								};
								RuntimeState.Metrics.SensorStaleFallbacks++;
							}
							else
							{
								values[key] = prev with
								{
									Value = null,
									IsStaleValue = false,
									State = "Error de proveedor"
								};
							}
						}
						Interlocked.Increment(ref revision);
					}
					value = 5000;
				}
				int waitMs = Math.Clamp(value, 100, 60000);
				int idx = WaitHandle.WaitAny(waitHandles, waitMs);
				if (idx == 0)
				{
					break;
				}
			}
		}
		catch (OperationCanceledException)
		{
		}
		catch (Exception ex3)
		{
			RuntimeState.Metrics.SensorErrors++;
			Status = "Error de sensores: " + ex3.Message;
			Store.Log(ex3);
		}
		finally
		{
			presents.Dispose();
			try
			{
				computer.Close();
			}
			catch (Exception e)
			{
				Store.Log(e);
			}
		}
	}

	private static string Unit(SensorType t)
	{
		return t switch
		{
			SensorType.Temperature => "°C", 
			SensorType.Load => "%", 
			SensorType.Clock => "MHz", 
			SensorType.Voltage => "V", 
			SensorType.Power => "W", 
			SensorType.Fan => "RPM", 
			SensorType.Data => "GB", 
			SensorType.SmallData => "MB", 
			SensorType.Throughput => "B/s", 
			_ => "", 
		};
	}

	private void Discover(IHardware h)
	{
		try
		{
			h.Update();
			ISensor[] sensors = h.Sensors;
			foreach (ISensor sensor in sensors)
			{
				string text = sensor.Identifier.ToString();
				lock (sync)
				{
					bindings[text] = (h, sensor);
					values[text] = new Reading(text, sensor.Name, h.Name, sensor.SensorType.ToString(), Unit(sensor.SensorType), null);
				}
			}
			IHardware[] subHardware = h.SubHardware;
			foreach (IHardware h2 in subHardware)
			{
				Discover(h2);
			}
		}
		catch (Exception e)
		{
			Store.Log(e);
		}
	}

	private void Aliases()
	{
		Alias("cpu.load", HardwareType.Cpu, SensorType.Load, "CPU Total");
		Alias("cpu.temp", HardwareType.Cpu, SensorType.Temperature, "CPU Package", "Core (Tctl/Tdie)", "Core (Tdie)");
		Alias("cpu.power", HardwareType.Cpu, SensorType.Power, "CPU Package", "Package");
		Alias("gpu.load", HardwareType.GpuNvidia, SensorType.Load, "GPU Core");
		Alias("gpu.clock", HardwareType.GpuNvidia, SensorType.Clock, "GPU Core");
		Alias("gpu.voltage", HardwareType.GpuNvidia, SensorType.Voltage, "GPU Core Voltage", "GPU Core");
		Alias("gpu.temp", HardwareType.GpuNvidia, SensorType.Temperature, "GPU Core");
		Alias("gpu.power", HardwareType.GpuNvidia, SensorType.Power, "GPU Package", "GPU Power", "GPU Board Power");
		Alias("gpu.vram", HardwareType.GpuNvidia, SensorType.SmallData, "GPU Memory Used");
	}

	private void Alias(string id, HardwareType type, SensorType st, params string[] names)
	{
		foreach (IHardware item in (type == HardwareType.GpuNvidia) ? (from h in computer.Hardware.Where((IHardware h) =>
			{
				HardwareType hardwareType = h.HardwareType;
				return (uint)(hardwareType - 4) <= 2u;
			})
			orderby (h.HardwareType != HardwareType.GpuNvidia) ? ((h.HardwareType == HardwareType.GpuAmd) ? 1 : 2) : 0
			select h).Take(1) : computer.Hardware.Where((IHardware h) => h.HardwareType == type))
		{
			foreach (string name in names)
			{
				ISensor sensor = item.Sensors.FirstOrDefault((ISensor s) => s.SensorType == st && s.Name == name);
				if (sensor != null)
				{
					bindings[id] = (item, sensor);
					values[id] = new Reading(id, sensor.Name + " [" + sensor.Identifier?.ToString() + "]", item.Name, sensor.SensorType.ToString(), Unit(sensor.SensorType), null);
					return;
				}
			}
		}
	}

	private int Poll()
	{
		long now = Environment.TickCount64;
		if (reschedule)
		{
			due.Clear();
			reschedule = false;
		}
		pollActive.Clear();
		lock (sync)
		{
			foreach (string item in dueReset)
			{
				due.Remove(item);
			}
			dueReset.Clear();
			if (all)
			{
				foreach (string k in values.Keys)
				{
					pollActive.Add(k);
				}
			}
			else
			{
				foreach (string k in demand)
				{
					pollActive.Add(k);
				}
			}
		}
		if (RuntimeState.Suspended)
		{
			pollActive.Clear();
		}
		pollDue.Clear();
		bool wantSystem = false;
		bool wantDisk = false;
		bool wantPresent = false;
		foreach (string id in pollActive)
		{
			if (!wantPresent && id.StartsWith("present.", StringComparison.Ordinal))
			{
				wantPresent = true;
			}
			if (!due.TryGetValue(id, out long nextTick) || nextTick <= now)
			{
				pollDue.Add(id);
				if (!wantSystem && id.StartsWith("system.", StringComparison.Ordinal))
				{
					wantSystem = true;
				}
				else if (!wantDisk && id.StartsWith("disk.", StringComparison.Ordinal))
				{
					wantDisk = true;
				}
			}
		}
		RuntimeState.Metrics.ActiveSensors = pollActive.Count;
		long swStart = Stopwatch.GetTimestamp();
		pollFailedHw.Clear();
		pollBatchHw.Clear();
		for (int i = 0; i < pollDue.Count; i++)
		{
			if (bindings.TryGetValue(pollDue[i], out (IHardware, ISensor) value))
			{
				pollBatchHw.Add(value.Item1);
			}
		}
		foreach (IHardware item2 in pollBatchHw)
		{
			try
			{
				item2.Update();
				RuntimeState.Metrics.SensorBatches++;
			}
			catch (Exception e)
			{
				pollFailedHw.Add(item2);
				Store.Log(e);
			}
		}
		bool systemChanged = false;
		if (wantSystem)
		{
			lock (sync)
			{
				systemChanged = SystemRead();
			}
		}
		if (wantDisk)
		{
			ScheduleDiskReadAsync();
		}
		bool flag = RuntimeState.Options.CaptureFps && wantPresent;
		if (flag)
		{
			presents.Target(RuntimeState.ForegroundPid);
			presents.Start();
		}
		else if (fpsRunning)
		{
			presents.Dispose();
		}
		fpsRunning = flag;
		RuntimeState.Metrics.FpsState = presents.Status;
		bool presentReadDone = false;
		(double? Fps, double? Ms) presentSample = default;
		lock (sync)
		{
			for (int i = 0; i < pollDue.Count; i++)
			{
				string text = pollDue[i];
				if (!values.TryGetValue(text, out Reading? prev))
				{
					continue;
				}
				double? newVal = prev.Value;
				if (bindings.TryGetValue(text, out (IHardware hw, ISensor sensor) binding))
				{
					newVal = null;
					if (!pollFailedHw.Contains(binding.hw))
					{
						float? rawFloat = binding.sensor.Value;
						if (rawFloat.HasValue && float.IsFinite(rawFloat.GetValueOrDefault()))
						{
							newVal = rawFloat.GetValueOrDefault();
						}
					}
					if (!elevated && binding.hw.HardwareType == HardwareType.Cpu && newVal == 0.0)
					{
						SensorType st = binding.sensor.SensorType;
						if (st == SensorType.Voltage || st == SensorType.Power || st == SensorType.Temperature)
						{
							newVal = null;
						}
					}
				}
				else if (text.StartsWith("present.", StringComparison.Ordinal))
				{
					if (!presentReadDone)
					{
						presentSample = presents.Read();
						presentReadDone = true;
					}
					newVal = text == "present.fps" ? presentSample.Fps : presentSample.Ms;
				}

				int nextInterval = RuntimeState.SensorInterval(text, RuntimeState.Category(prev));
				long holdLimit = HoldLimitMs(nextInterval);
				Reading updated;
				if (newVal.HasValue)
				{
					updated = prev with
					{
						Value = newVal,
						SampledTick = now,
						LastValidTick = now,
						IsStaleValue = false,
						State = "Disponible"
					};
					failures[text] = 0;
					if (!history.TryGetValue(text, out Queue<double>? value6))
					{
						value6 = (history[text] = new Queue<double>());
					}
					value6.Enqueue(newVal.Value);
					while (value6.Count > 120)
					{
						value6.Dequeue();
					}
				}
				else
				{
					if (pollFailedHw.Count > 0 || prev.Value.HasValue)
					{
						RuntimeState.Metrics.SensorErrors++;
					}
					failures[text] = failures.GetValueOrDefault(text) + 1;
					if (prev.Value.HasValue && prev.LastValidTick > 0 && (now - prev.LastValidTick) <= holdLimit)
					{
						int ageSec = Math.Max(1, prev.AgeSeconds(now));
						updated = prev with
						{
							SampledTick = now,
							IsStaleValue = true,
							State = $"En caché ({ageSec}s)"
						};
						RuntimeState.Metrics.SensorStaleFallbacks++;
					}
					else
					{
						updated = prev with
						{
							Value = null,
							SampledTick = now,
							IsStaleValue = false,
							State = "N/D"
						};
						smooth.Remove(text);
						if (history.TryGetValue(text, out Queue<double>? value7))
						{
							value7.Clear();
						}
					}
				}
				bool changed = prev.Value != updated.Value || prev.State != updated.State || prev.IsStaleValue != updated.IsStaleValue;
				values[text] = updated;
				RuntimeState.Metrics.SensorPublications++;
				if (changed || chartDemand.Contains(text) || (systemChanged && text.StartsWith("system.", StringComparison.Ordinal)))
				{
					Interlocked.Increment(ref revision);
				}
				if (!text.StartsWith("present.", StringComparison.Ordinal) && failures.GetValueOrDefault(text) > 4)
				{
					nextInterval = Math.Max(nextInterval, 30000);
				}
				due[text] = now + nextInterval;
			}
			RuntimeState.Metrics.ActiveHardware = pollBatchHw.Count;
			if (pollActive.Contains("cpu.temp"))
			{
				Reading? cpuTemp = values.GetValueOrDefault("cpu.temp");
				Status = (cpuTemp != null && cpuTemp.Value.HasValue)
					? "Sensores listos · actualización por demanda"
					: (elevated ? "Temperatura CPU sin lectura en el proveedor" : "CPU sin lectura: abre NOVA con acceso elevado");
			}
			RuntimeState.Metrics.SensorMs = Stopwatch.GetElapsedTime(swStart).TotalMilliseconds;
			RuntimeState.Metrics.SensorState = Status;
			long minDue = now + 60000;
			foreach (string id in pollActive)
			{
				if (values.ContainsKey(id))
				{
					long d = due.GetValueOrDefault(id, now + 1000);
					if (d < minDue)
					{
						minDue = d;
					}
				}
			}
			return (int)Math.Clamp(minDue - now, 100L, 60000L);
		}
	}

	internal static long FreshThresholdMs(int interval)
		=> Math.Max(6000L, (long)interval * 3L);

	internal static long HoldLimitMs(int interval)
		=> Math.Max(30000L, (long)interval * 10L);

	internal static bool IsSoftStale(Reading r, long now, int interval)
	{
		long tick = r.LastValidTick > 0 ? r.LastValidTick : r.SampledTick;
		if (tick <= 0)
		{
			return false;
		}
		long age = now - tick;
		return age > FreshThresholdMs(interval) && age <= HoldLimitMs(interval);
	}

	internal static bool IsHardExpired(Reading r, long now, int interval)
	{
		long tick = r.LastValidTick > 0 ? r.LastValidTick : r.SampledTick;
		if (tick <= 0)
		{
			return false;
		}
		return (now - tick) > HoldLimitMs(interval);
	}

	internal static bool IsStale(Reading r, long now, int interval)
		=> IsHardExpired(r, now, interval);

	private void Expire()
	{
		long now = Environment.TickCount64;
		if (now < Volatile.Read(ref nextExpiry))
		{
			return;
		}
		lock (sync)
		{
			now = Environment.TickCount64;
			if (now < nextExpiry)
			{
				return;
			}
			nextExpiry = now + 1000;
			expireScratch.Clear();
			if (all)
			{
				foreach (string k in values.Keys)
				{
					expireScratch.Add(k);
				}
			}
			else
			{
				foreach (string k in demand)
				{
					expireScratch.Add(k);
				}
			}
			for (int i = 0; i < expireScratch.Count; i++)
			{
				string text = expireScratch[i];
				if (!values.TryGetValue(text, out Reading? value) || !value.Value.HasValue)
				{
					continue;
				}
				int interval = RuntimeState.SensorInterval(text, RuntimeState.Category(value));
				if (IsHardExpired(value, now, interval))
				{
					values[text] = value with
					{
						Value = null,
						IsStaleValue = false,
						State = "Obsoleto"
					};
					smooth.Remove(text);
					Interlocked.Increment(ref revision);
				}
				else if (IsSoftStale(value, now, interval))
				{
					int ageSec = Math.Max(1, value.AgeSeconds(now));
					string cachedState = $"En caché ({ageSec}s)";
					if (!value.IsStaleValue || value.State != cachedState)
					{
						values[text] = value with
						{
							IsStaleValue = true,
							State = cachedState
						};
						Interlocked.Increment(ref revision);
					}
				}
			}
		}
	}

	private bool SystemRead()
	{
		bool changed = false;
		long now = Environment.TickCount64;
		Mem s = new Mem
		{
			Length = (uint)Marshal.SizeOf<Mem>()
		};
		if (GlobalMemoryStatusEx(ref s))
		{
			double ramGb = Math.Round((double)(s.Total - s.Available) / 1073741824.0, 2);
			double ramLoad = s.Load;
			if (!values.TryGetValue("system.ram.used", out Reading? prevRam) || prevRam.Value != ramGb || prevRam.IsStaleValue)
			{
				values["system.ram.used"] = new Reading("system.ram.used", "RAM física usada", "Windows", "Data", "GB", ramGb) { SampledTick = now, LastValidTick = now, IsStaleValue = false, State = "Disponible" };
				changed = true;
			}
			else
			{
				values["system.ram.used"] = prevRam with { SampledTick = now, LastValidTick = now, IsStaleValue = false, State = "Disponible" };
			}
			if (!values.TryGetValue("system.ram.load", out Reading? prevLoad) || prevLoad.Value != ramLoad || prevLoad.IsStaleValue)
			{
				values["system.ram.load"] = new Reading("system.ram.load", "RAM física usada", "Windows", "Load", "%", ramLoad) { SampledTick = now, LastValidTick = now, IsStaleValue = false, State = "Disponible" };
				changed = true;
			}
			else
			{
				values["system.ram.load"] = prevLoad with { SampledTick = now, LastValidTick = now, IsStaleValue = false, State = "Disponible" };
			}
		}
		double uptimeH = Math.Round((double)now / 3600000.0, 2);
		if (!values.TryGetValue("system.uptime", out Reading? prevUp) || prevUp.Value != uptimeH || prevUp.IsStaleValue)
		{
			values["system.uptime"] = new Reading("system.uptime", "Tiempo de actividad", "Windows", "TimeSpan", "h", uptimeH) { SampledTick = now, LastValidTick = now, IsStaleValue = false, State = "Disponible" };
			changed = true;
		}
		else
		{
			values["system.uptime"] = prevUp with { SampledTick = now, LastValidTick = now, IsStaleValue = false, State = "Disponible" };
		}
		return changed;
	}

	private void ScheduleDiskReadAsync()
	{
		if (stop.IsCancellationRequested || Interlocked.CompareExchange(ref diskReadInFlight, 1, 0) != 0)
		{
			return;
		}
		Thread diskThread = new(() =>
		{
			try
			{
				if (!stop.IsCancellationRequested)
				{
					DiskRead();
				}
			}
			finally
			{
				Volatile.Write(ref diskReadInFlight, 0);
			}
		})
		{
			Name = "NOVA-DiskRead",
			IsBackground = true,
			Priority = ThreadPriority.BelowNormal
		};
		diskThread.Start();
	}

	private void DiskRead()
	{
		DriveInfo[] drives = DriveInfo.GetDrives();
		long now = Environment.TickCount64;
		foreach (DriveInfo driveInfo in drives)
		{
			string text = "disk." + driveInfo.Name;
			try
			{
				if (driveInfo.DriveType == DriveType.Fixed)
				{
					double? value = ((driveInfo.IsReady && driveInfo.TotalSize > 0) ? new double?(100.0 * (double)(driveInfo.TotalSize - driveInfo.AvailableFreeSpace) / (double)driveInfo.TotalSize) : ((double?)null));
					lock (sync)
					{
						values[text] = new Reading(text, "Espacio utilizado " + driveInfo.Name, "Windows", "Load", "%", value)
						{
							SampledTick = now,
							LastValidTick = value.HasValue ? now : 0L,
							IsStaleValue = false,
							State = (value.HasValue ? "Disponible" : "N/D")
						};
					}
				}
			}
			catch (Exception ex) when ((ex is IOException || ex is UnauthorizedAccessException) ? true : false)
			{
				Store.Log(ex);
				lock (sync)
				{
					if (values.TryGetValue(text, out Reading? value2) && value2 != null)
					{
						if (value2.Value.HasValue && value2.LastValidTick > 0 && (now - value2.LastValidTick) <= HoldLimitMs(60000))
						{
							values[text] = value2 with { IsStaleValue = true, State = $"En caché ({Math.Max(1, value2.AgeSeconds(now))}s)" };
						}
						else
						{
							values[text] = value2 with { Value = null, IsStaleValue = false, State = "N/D" };
						}
					}
				}
			}
		}
	}

	public void ApplySimulatedReadings(IEnumerable<Reading> readings)
	{
		long now = Environment.TickCount64;
		lock (sync)
		{
			foreach (Reading r in readings)
			{
				long validTick = r.Value.HasValue ? (r.LastValidTick > 0 ? r.LastValidTick : now) : r.LastValidTick;
				long sampledTick = r.SampledTick > 0 ? r.SampledTick : now;
				Reading stamped = r with { SampledTick = sampledTick, LastValidTick = validTick };
				values[r.Id] = stamped;
				if (stamped.Value.HasValue && chartDemand.Contains(r.Id))
				{
					if (!history.TryGetValue(r.Id, out Queue<double>? q))
					{
						q = (history[r.Id] = new Queue<double>(64));
					}
					q.Enqueue(stamped.Value.Value);
					while (q.Count > 60)
					{
						q.Dequeue();
					}
				}
			}
			Status = "Simulación de sensores activa";
		}
		Interlocked.Increment(ref revision);
	}

	public void Dispose()
	{
		if (Interlocked.Exchange(ref disposed, 1) != 0)
		{
			return;
		}
		stop.Cancel();
		stopEvent.Set();
		Signal();
		if (workerThread != null && !workerThread.Join(8000))
		{
			Store.Log(new TimeoutException("El proveedor de sensores no terminó en 8 segundos."));
			return;
		}
		if (workerThread == null)
		{
			presents.Dispose();
		}
		wakeEvent.Dispose();
		stopEvent.Dispose();
		stop.Dispose();
	}

	[DllImport("kernel32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GlobalMemoryStatusEx(ref Mem s);
}
