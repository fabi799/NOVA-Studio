using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;

namespace Nova;

public sealed class PresentCapture : IDisposable
{
	private static readonly Guid Dxgi = new Guid("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");

	private static readonly Guid D3d9 = new Guid("783ACA0A-790E-4D7F-8451-AA850511C6B9");

	private readonly object gate = new object();

	private readonly object lifecycle = new object();

	private sealed class SwapChainRingBuffer
	{
		private const int Capacity = 4096;
		private readonly double[] ring = new double[Capacity];
		private int head;
		private int count;

		public int Count => count;
		public double First => ring[head];
		public double Last => ring[(head + count - 1) & (Capacity - 1)];

		public void Push(double value)
		{
			if (count == Capacity)
			{
				head = (head + 1) & (Capacity - 1);
				count--;
			}
			ring[(head + count) & (Capacity - 1)] = value;
			count++;
		}

		public void TrimOlderThan(double cutoff)
		{
			while (count > 2 && ring[head] < cutoff)
			{
				head = (head + 1) & (Capacity - 1);
				count--;
			}
		}

		public void Clear()
		{
			head = 0;
			count = 0;
		}
	}

	private readonly Dictionary<(int pid, ulong chain), SwapChainRingBuffer> timestamps = new();

	private readonly Dictionary<(int pid, ulong chain), long> arrivals = new Dictionary<(int, ulong), long>();

	private readonly Dictionary<int, (int pid, ulong chain, double time)> pending = new Dictionary<int, (int, ulong, double)>();

	private TraceEventSession? session;

	private Task? task;

	private CancellationTokenSource? runStop;

	private int pid;

	private int lastEventsLost;

	private long retryAfter;

	public string Status = "Inactivo";

	public void Target(int target)
	{
		lock (gate)
		{
			if (pid == target)
			{
				return;
			}
			pid = target;
			timestamps.Clear();
			arrivals.Clear();
			pending.Clear();
		}
		lock (lifecycle)
		{
			if (session != null)
			{
				try
				{
					Enable(session, target);
					return;
				}
				catch (Exception ex)
				{
					Status = ex.Message;
					Store.Log(ex);
					return;
				}
			}
		}
	}

	private static void Enable(TraceEventSession s, int target)
	{
		TraceEventProviderOptions traceEventProviderOptions = new TraceEventProviderOptions();
		traceEventProviderOptions.ProcessIDFilter = new int[1] { target };
		TraceEventProviderOptions options = traceEventProviderOptions;
		s.EnableProvider(Dxgi, TraceEventLevel.Informational, ulong.MaxValue, options);
		s.EnableProvider(D3d9, TraceEventLevel.Informational, ulong.MaxValue, options);
	}

	public void Start()
	{
		lock (lifecycle)
		{
			if ((task != null && !task.IsCompleted) || Environment.TickCount64 < retryAfter || pid <= 0 || pid == Environment.ProcessId)
			{
				return;
			}
			runStop?.Dispose();
			CancellationTokenSource cancellation = (runStop = new CancellationTokenSource());
			task = Task.Run(() =>
			{
				TraceEventSession traceEventSession = null;
				try
				{
					if (!cancellation.IsCancellationRequested)
					{
						traceEventSession = new TraceEventSession("NOVA-Presents-" + Environment.ProcessId)
						{
							StopOnDispose = true,
							BufferSizeMB = 4
						};
						traceEventSession.Source.Dynamic.All += OnEvent;
						lock (lifecycle)
						{
							if (cancellation.IsCancellationRequested)
							{
								return;
							}
							session = traceEventSession;
							Enable(traceEventSession, pid);
						}
						Status = "ETW activo · presentaciones DXGI/D3D9";
						traceEventSession.Source.Process();
					}
				}
				catch (Exception ex)
				{
					if (!cancellation.IsCancellationRequested)
					{
						Status = "ETW no disponible: " + ex.Message;
						retryAfter = Environment.TickCount64 + 30000;
						Store.Log(ex);
					}
				}
				finally
				{
					lock (lifecycle)
					{
						if (session == traceEventSession)
						{
							session = null;
						}
					}
					try
					{
						traceEventSession?.Dispose();
					}
					catch (Exception e)
					{
						Store.Log(e);
					}
				}
			});
		}
	}

	private static bool Field(TraceEvent e, string name, out ulong value)
	{
		value = 0uL;
		if (!e.PayloadNames.Contains(name))
		{
			return false;
		}
		try
		{
			value = Convert.ToUInt64(e.PayloadByName(name));
			return true;
		}
		catch (Exception ex) when ((ex is FormatException || ex is OverflowException || ex is InvalidCastException) ? true : false)
		{
			return false;
		}
	}

	private void OnEvent(TraceEvent e)
	{
		lock (gate)
		{
			if (e.ProcessID != pid || pid == Environment.ProcessId || (e.ProviderGuid != Dxgi && e.ProviderGuid != D3d9))
			{
				return;
			}
			bool flag = e.ProviderGuid == Dxgi;
			int iD = (int)e.ID;
			bool flag3;
			if (flag)
			{
				bool flag2 = ((iD == 42 || iD == 55) ? true : false);
				flag3 = flag2;
			}
			else
			{
				flag3 = iD == 1;
			}
			bool flag4 = flag3;
			if (flag)
			{
				bool flag2 = ((iD == 43 || iD == 56) ? true : false);
				flag3 = flag2;
			}
			else
			{
				flag3 = iD == 2;
			}
			bool flag5 = flag3;
			(int, ulong, double) value3;
			ulong value4;
			if (flag4)
			{
				pending.Remove(e.ThreadID);
				if ((!flag || (Field(e, "Flags", out var value) && (value & 1) == 0L)) && Field(e, flag ? "pIDXGISwapChain" : "pSwapchain", out var value2))
				{
					if (pending.Count >= 1024)
					{
						pending.Clear();
					}
					pending[e.ThreadID] = (pid, value2, e.TimeStampRelativeMSec);
				}
			}
			else if (flag5 && pending.Remove(e.ThreadID, out value3) && Field(e, "Result", out value4) && (value4 == 0L || value4 == 142213120))
			{
				Accept(value3.Item1, value3.Item2, value3.Item3);
			}
		}
	}

	public void Accept(int process, ulong chain, double time)
	{
		if (!double.IsFinite(time))
		{
			return;
		}
		lock (gate)
		{
			if (process != pid)
			{
				return;
			}
			(int, ulong) key = (process, chain);
			if (!timestamps.TryGetValue(key, out SwapChainRingBuffer? value))
			{
				if (timestamps.Count >= 128)
				{
					timestamps.Clear();
					arrivals.Clear();
				}
				value = (timestamps[key] = new SwapChainRingBuffer());
			}
			if (value.Count == 0 || time > value.Last)
			{
				arrivals[key] = Environment.TickCount64;
				value.Push(time);
				value.TrimOlderThan(time - 2000.0);
				if (Status.StartsWith("ETW: eventos perdidos", StringComparison.Ordinal))
				{
					Status = "ETW activo · presentaciones DXGI/D3D9";
				}
			}
		}
	}

	private void ResetBuffers()
	{
		lock (gate)
		{
			timestamps.Clear();
			arrivals.Clear();
			pending.Clear();
		}
	}

	internal bool HandleLostEventsIfAny(int currentLost)
	{
		if (currentLost > lastEventsLost)
		{
			lastEventsLost = currentLost;
			Status = "ETW: eventos perdidos; recuperando lectura";
			ResetBuffers();
			return true;
		}
		return false;
	}

	public (double? fps, double? ms) Read()
	{
		lock (lifecycle)
		{
			if (session != null && HandleLostEventsIfAny(session.EventsLost))
			{
				return (fps: null, ms: null);
			}
		}
		lock (gate)
		{
			SwapChainRingBuffer? best = null;
			long now = Environment.TickCount64;
			foreach (KeyValuePair<(int pid, ulong chain), SwapChainRingBuffer> kv in timestamps)
			{
				if (kv.Key.pid == pid && now - arrivals[kv.Key] <= 3000)
				{
					if (best == null || kv.Value.Count > best.Count)
					{
						best = kv.Value;
					}
				}
			}
			if (best == null || best.Count < 2)
			{
				return (fps: null, ms: null);
			}
			double span = best.Last - best.First;
			return (span > 0.0) ? (fps: (double)(1000 * (best.Count - 1)) / span, ms: span / (double)(best.Count - 1)) : (fps: (double?)null, ms: (double?)null);
		}
	}

	public void Dispose()
	{
		Task task;
		TraceEventSession traceEventSession;
		lock (lifecycle)
		{
			runStop?.Cancel();
			task = this.task;
			traceEventSession = session;
		}
		try
		{
			traceEventSession?.Dispose();
			if (task != null && !task.Wait(2000))
			{
				Store.Log(new TimeoutException("ETW tarda en detenerse; no se iniciará otra sesión hasta que termine."));
			}
		}
		catch (Exception e)
		{
			Store.Log(e);
		}
		lock (gate)
		{
			timestamps.Clear();
			arrivals.Clear();
			pending.Clear();
		}
		Status = "Inactivo";
	}
}
