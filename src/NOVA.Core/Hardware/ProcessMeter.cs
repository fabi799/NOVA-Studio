using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

namespace Nova;

public sealed class ProcessMeter : IDisposable
{
	[StructLayout(LayoutKind.Explicit, Size = 24)]
	private struct Item
	{
		[FieldOffset(0)]
		public nint Name;

		[FieldOffset(8)]
		public uint Status;

		[FieldOffset(16)]
		public double Value;
	}

	private struct Io
	{
		public ulong ReadOperationCount;

		public ulong WriteOperationCount;

		public ulong OtherOperationCount;

		public ulong ReadTransferCount;

		public ulong WriteTransferCount;

		public ulong OtherTransferCount;
	}

	private readonly Process p = Process.GetCurrentProcess();

	private readonly string pidFilter = "pid_" + Environment.ProcessId + "_";

	private TimeSpan previous;

	private long tick;

	private nint query;

	private nint engine;

	private nint memory;

	public ProcessMeter(bool gpu)
	{
		previous = p.TotalProcessorTime;
		tick = Stopwatch.GetTimestamp();
		if (gpu && PdhOpenQuery(null, IntPtr.Zero, out query) == 0)
		{
			PdhAddEnglishCounter(query, "\\GPU Engine(*)\\Utilization Percentage", IntPtr.Zero, out engine);
			PdhAddEnglishCounter(query, "\\GPU Process Memory(*)\\Dedicated Usage", IntPtr.Zero, out memory);
			PdhCollectQueryData(query);
		}
	}

	public Sample Read()
	{
		p.Refresh();
		long timestamp = Stopwatch.GetTimestamp();
		double val = (double)(timestamp - tick) / (double)Stopwatch.Frequency;
		TimeSpan totalProcessorTime = p.TotalProcessorTime;
		double cpu = 100.0 * (totalProcessorTime - previous).TotalSeconds / Math.Max(0.0001, val) / (double)Environment.ProcessorCount;
		previous = totalProcessorTime;
		tick = timestamp;
		GetProcessIoCounters(p.Handle, out var io);
		double? gpuMaxEnginePercent = null;
		double? vramMiB = null;
		if (query != IntPtr.Zero)
		{
			PdhCollectQueryData(query);
			gpuMaxEnginePercent = Counter(engine, peak: true);
			vramMiB = Counter(memory, peak: false) / 1048576.0;
		}
		return new Sample(DateTime.UtcNow, cpu, (double)p.WorkingSet64 / 1048576.0, (double)p.PrivateMemorySize64 / 1048576.0, p.Threads.Count, gpuMaxEnginePercent, vramMiB, GC.GetTotalAllocatedBytes(), GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2), io.ReadOperationCount, io.WriteOperationCount, io.ReadTransferCount, io.WriteTransferCount);
	}

	private double? Counter(nint handle, bool peak)
	{
		uint size = 0u;
		uint count = 0u;
		if (handle == IntPtr.Zero)
		{
			return null;
		}
		PdhGetFormattedCounterArray(handle, 512u, ref size, out count, IntPtr.Zero);
		if (size == 0)
		{
			return null;
		}
		nint num = Marshal.AllocHGlobal((int)size);
		try
		{
			if (PdhGetFormattedCounterArray(handle, 512u, ref size, out count, num) != 0)
			{
				return null;
			}
			List<double> list = new List<double>();
			int num2 = Marshal.SizeOf<Item>();
			for (int i = 0; i < count; i++)
			{
				Item item = Marshal.PtrToStructure<Item>(num + i * num2);
				if ((Marshal.PtrToStringUni(item.Name) ?? "").Contains(pidFilter, StringComparison.OrdinalIgnoreCase) && item.Status <= 1 && double.IsFinite(item.Value))
				{
					list.Add(item.Value);
				}
			}
			return (list.Count == 0) ? ((double?)null) : new double?(peak ? list.Max() : list.Sum());
		}
		finally
		{
			Marshal.FreeHGlobal(num);
		}
	}

	public void Dispose()
	{
		if (query != IntPtr.Zero)
		{
			PdhCloseQuery(query);
		}
		p.Dispose();
	}

	[DllImport("kernel32.dll")]
	private static extern bool GetProcessIoCounters(nint h, out Io io);

	[DllImport("pdh.dll", CharSet = CharSet.Unicode)]
	private static extern uint PdhOpenQuery(string? s, nint data, out nint q);

	[DllImport("pdh.dll", CharSet = CharSet.Unicode)]
	private static extern uint PdhAddEnglishCounter(nint q, string path, nint data, out nint c);

	[DllImport("pdh.dll")]
	private static extern uint PdhCollectQueryData(nint q);

	[DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhGetFormattedCounterArrayW")]
	private static extern uint PdhGetFormattedCounterArray(nint c, uint format, ref uint size, out uint count, nint data);

	[DllImport("pdh.dll")]
	private static extern uint PdhCloseQuery(nint q);
}
