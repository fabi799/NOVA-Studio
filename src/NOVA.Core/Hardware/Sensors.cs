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

	private readonly SemaphoreSlim wake = new SemaphoreSlim(0, 1);

	private readonly object sync = new object();

	private readonly PresentCapture presents = new PresentCapture();

	private readonly Dictionary<string, Reading> values = new Dictionary<string, Reading>();

	private readonly Dictionary<string, (IHardware hardware, ISensor sensor)> bindings = new Dictionary<string, (IHardware, ISensor)>();

	private readonly Dictionary<string, Queue<double>> history = new Dictionary<string, Queue<double>>();

	private readonly Dictionary<string, long> due = new Dictionary<string, long>();

	private readonly Dictionary<string, int> failures = new Dictionary<string, int>();

	private readonly Dictionary<string, (double value, long time)> smooth = new Dictionary<string, (double, long)>();

	private readonly HashSet<string> dueReset = new HashSet<string>();

	private HashSet<string> chartDemand = new HashSet<string>();

	private HashSet<string> demand = new HashSet<string>();

	private bool all;

	private bool fpsRunning;

	private volatile bool reschedule;

	private Task? worker;

	private long revision;

	private long nextExpiry;

	private int disposed;

	public int Interval = 1000;

	public string Status = "Inicializando sensores";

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
		if (!r.Value.HasValue || !IsStale(r, Environment.TickCount64, RuntimeState.SensorInterval(r.Id, RuntimeState.Category(r))))
		{
			return r;
		}
		return r with
		{
			Value = null,
			State = "Obsoleto"
		};
	}

	public double[] Trail(string id)
	{
		lock (sync)
		{
			Queue<double> value;
			return history.TryGetValue(id, out value) ? value.ToArray() : Array.Empty<double>();
		}
	}

	public double? Visual(string id)
	{
		Expire();
		lock (sync)
		{
			double? result = (values.TryGetValue(id, out Reading value) ? Fresh(value).Value : ((double?)null));
			if (!result.HasValue || RuntimeState.Options.SmoothMs == 0)
			{
				return result;
			}
			long tickCount = Environment.TickCount64;
			if (!smooth.TryGetValue(id, out (double, long) value2))
			{
				smooth[id] = (result.Value, tickCount);
				return result;
			}
			if (tickCount - value2.Item2 < 16)
			{
				return value2.Item1;
			}
			double num = 1.0 - Math.Exp((double)(-(tickCount - value2.Item2)) / (double)Math.Max(1, RuntimeState.Options.SmoothMs));
			double num2 = value2.Item1 + (result.Value - value2.Item1) * num;
			smooth[id] = (num2, tickCount);
			return num2;
		}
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

	public void Start(bool board)
	{
		if (worker != null)
		{
			return;
		}
		worker = Task.Run(async () =>
		{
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
				DiskRead();
				lock (sync)
				{
					SystemRead();
					Aliases();
					values["present.fps"] = new Reading("present.fps", "Presentaciones de la aplicación (ETW)", "Ventana en primer plano", "FPS", "FPS", null);
					values["present.ms"] = new Reading("present.ms", "Intervalo entre presentaciones (ETW)", "Ventana en primer plano", "FPS", "ms", null);
				}
				Interlocked.Increment(ref revision);
				Sensors sensors = this;
				Reading? valueOrDefault = values.GetValueOrDefault("cpu.temp");
				sensors.Status = ((((object)valueOrDefault == null || !valueOrDefault.Value.HasValue) && !Startup.Elevated) ? "CPU sin acceso: reinicia NOVA elevada (Rendimiento)" : "Sensores listos · actualización por demanda");
				while (!stop.IsCancellationRequested)
				{
					int value;
					try
					{
						value = Poll();
					}
					catch (Exception ex)
					{
						Store.Log(ex);
						Status = "Error temporal de sensores: " + ex.Message;
						lock (sync)
						{
							string[] array = values.Keys.ToArray();
							foreach (string key in array)
							{
								values[key] = values[key] with
								{
									Value = null,
									State = "Error de proveedor"
								};
							}
							Interlocked.Increment(ref revision);
						}
						value = 30000;
					}
					await wake.WaitAsync(Math.Clamp(value, 100, 60000), stop.Token);
				}
			}
			catch (OperationCanceledException)
			{
			}
			catch (Exception ex3)
			{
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
		});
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
		HashSet<string> hashSet;
		lock (sync)
		{
			foreach (string item in dueReset)
			{
				due.Remove(item);
			}
			dueReset.Clear();
			hashSet = (all ? values.Keys.ToHashSet() : new HashSet<string>(demand));
		}
		if (RuntimeState.Suspended)
		{
			hashSet.Clear();
		}
		string[] array = hashSet.Where((string id) => !due.TryGetValue(id, out var value8) || value8 <= now).ToArray();
		RuntimeState.Metrics.ActiveSensors = hashSet.Count;
		Stopwatch stopwatch = Stopwatch.StartNew();
		HashSet<IHardware> hashSet2 = new HashSet<IHardware>();
		HashSet<IHardware> hashSet3 = new HashSet<IHardware>();
		string[] array2 = array;
		foreach (string key in array2)
		{
			if (bindings.TryGetValue(key, out (IHardware, ISensor) value))
			{
				hashSet3.Add(value.Item1);
			}
		}
		foreach (IHardware item2 in hashSet3)
		{
			try
			{
				item2.Update();
				RuntimeState.Metrics.SensorBatches++;
			}
			catch (Exception e)
			{
				hashSet2.Add(item2);
				Store.Log(e);
			}
		}
		lock (sync)
		{
			if (array.Any((string id) => id.StartsWith("system.")))
			{
				SystemRead();
			}
		}
		if (array.Any((string id) => id.StartsWith("disk.")))
		{
			DiskRead();
		}
		bool flag = RuntimeState.Options.CaptureFps && hashSet.Any((string i) => i.StartsWith("present."));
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
		lock (sync)
		{
			array2 = array;
			foreach (string text in array2)
			{
				if (!values.TryGetValue(text, out Reading value2))
				{
					continue;
				}
				double? num2;
				if (bindings.TryGetValue(text, out (IHardware, ISensor) value3))
				{
					if (!hashSet2.Contains(value3.Item1))
					{
						float? value4 = value3.Item2.Value;
						if (value4.HasValue)
						{
							float valueOrDefault = value4.GetValueOrDefault();
							if (float.IsFinite(valueOrDefault))
							{
								num2 = valueOrDefault;
								goto IL_0348;
							}
						}
					}
					num2 = null;
					goto IL_0348;
				}
				if (text.StartsWith("present."))
				{
					(double?, double?) tuple = presents.Read();
					double? value5 = (text == "present.fps") ? tuple.Item1 : tuple.Item2;
					value2 = value2 with
					{
						Value = value5
					};
				}
				goto IL_042c;
				IL_0348:
				double? num3 = num2;
				bool flag2 = !elevated && value3.Item1.HardwareType == HardwareType.Cpu;
				if (flag2)
				{
					bool flag3;
					switch (value3.Item2.SensorType)
					{
					case SensorType.Voltage:
					case SensorType.Power:
					case SensorType.Temperature:
						flag3 = true;
						break;
					default:
						flag3 = false;
						break;
					}
					flag2 = flag3;
				}
				if (flag2 && num3 == 0.0)
				{
					num3 = null;
				}
				value2 = value2 with
				{
					Value = num3
				};
				goto IL_042c;
				IL_042c:
				value2 = value2 with
				{
					SampledTick = now,
					State = (value2.Value.HasValue ? "Disponible" : "N/D")
				};
				bool num4 = values[text].Value != value2.Value || values[text].State != value2.State;
				values[text] = value2;
				RuntimeState.Metrics.SensorPublications++;
				if (num4 || chartDemand.Contains(text) || text.StartsWith("system."))
				{
					Interlocked.Increment(ref revision);
				}
				if (value2.Value.HasValue)
				{
					failures[text] = 0;
					if (!history.TryGetValue(text, out Queue<double> value6))
					{
						value6 = (history[text] = new Queue<double>());
					}
					value6.Enqueue(value2.Value.Value);
					while (value6.Count > 120)
					{
						value6.Dequeue();
					}
				}
				else
				{
					smooth.Remove(text);
					if (history.TryGetValue(text, out Queue<double> value7))
					{
						value7.Clear();
					}
					failures[text] = failures.GetValueOrDefault(text) + 1;
				}
				int num5 = RuntimeState.SensorInterval(text, RuntimeState.Category(value2));
				if (!text.StartsWith("present.") && failures.GetValueOrDefault(text) > 4)
				{
					num5 = Math.Max(num5, 30000);
				}
				due[text] = now + num5;
			}
			RuntimeState.Metrics.ActiveHardware = hashSet3.Count;
			if (hashSet.Contains("cpu.temp"))
			{
				Reading? valueOrDefault2 = values.GetValueOrDefault("cpu.temp");
				ref string status = ref Status;
				string text2;
				if ((object)valueOrDefault2 != null && valueOrDefault2.Value.HasValue)
				{
					text2 = "Sensores listos · actualización por demanda";
				}
				else
				{
					text2 = (elevated ? "Temperatura CPU sin lectura en el proveedor" : "CPU sin lectura: abre NOVA con acceso elevado");
				}
				status = text2;
			}
			RuntimeState.Metrics.SensorMs = stopwatch.Elapsed.TotalMilliseconds;
			RuntimeState.Metrics.SensorState = Status;
			return (int)Math.Clamp((from id in hashSet.Where(values.ContainsKey)
				select due.GetValueOrDefault(id, now + 1000)).DefaultIfEmpty(now + 60000).Min() - now, 100L, 60000L);
		}
	}

	internal static bool IsStale(Reading r, long now, int interval)
	{
		if (r.SampledTick > 0)
		{
			return now - r.SampledTick > Math.Max(5000L, (long)interval * 2L);
		}
		return false;
	}

	private void Expire()
	{
		lock (sync)
		{
			if (Environment.TickCount64 < nextExpiry)
			{
				return;
			}
			nextExpiry = Environment.TickCount64 + 1000;
			string[] array = (all ? values.Keys.ToArray() : demand.ToArray());
			foreach (string text in array)
			{
				if (values.TryGetValue(text, out Reading value) && value.Value.HasValue && IsStale(value, Environment.TickCount64, RuntimeState.SensorInterval(text, RuntimeState.Category(value))))
				{
					values[text] = value with
					{
						Value = null,
						State = "Obsoleto"
					};
					smooth.Remove(text);
					Interlocked.Increment(ref revision);
				}
			}
		}
	}

	private void SystemRead()
	{
		Mem s = new Mem
		{
			Length = (uint)Marshal.SizeOf<Mem>()
		};
		if (GlobalMemoryStatusEx(ref s))
		{
			values["system.ram.used"] = new Reading("system.ram.used", "RAM física usada", "Windows", "Data", "GB", (double)(s.Total - s.Available) / 1073741824.0);
			values["system.ram.load"] = new Reading("system.ram.load", "RAM física usada", "Windows", "Load", "%", s.Load);
		}
		values["system.uptime"] = new Reading("system.uptime", "Tiempo de actividad", "Windows", "TimeSpan", "h", (double)Environment.TickCount64 / 3600000.0);
	}

	private void DiskRead()
	{
		DriveInfo[] drives = DriveInfo.GetDrives();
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
							SampledTick = Environment.TickCount64,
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
					if (values.TryGetValue(text, out Reading value2))
					{
						values[text] = value2 with
						{
							Value = null,
							State = "N/D"
						};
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
				Reading stamped = r with { SampledTick = now };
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
		Signal();
		if (worker != null && !worker.Wait(8000))
		{
			Store.Log(new TimeoutException("El proveedor de sensores no terminó en 8 segundos."));
			return;
		}
		if (worker == null)
		{
			presents.Dispose();
		}
		wake.Dispose();
		stop.Dispose();
	}

	[DllImport("kernel32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GlobalMemoryStatusEx(ref Mem s);
}
