using System;
using System.Threading;

namespace Nova;

public static class RuntimeState
{
	public static bool Testing;

	public static bool ShowAtLaunch;

	public static bool PhysicalTest;

	public static string InstanceSuffix = "";

	public static PerformanceOptions Options = new PerformanceOptions();

	private static PerformanceOptions sensorOptions = new PerformanceOptions();

	public static readonly Metrics Metrics = new Metrics();

	public static volatile bool Gaming;

	public static volatile bool Locked;

	public static volatile bool Suspended;

	public static volatile bool OutputOff;

	public static volatile bool Visible = true;

	public static int ForegroundPid;

	public static string ForegroundName = "";

	public static void PublishOptions()
	{
		Volatile.Write(ref sensorOptions, Store.Clone(Options));
	}

	public static int SensorInterval(string id, string category)
	{
		return Volatile.Read(in sensorOptions).Interval(id, category, Gaming);
	}

	public static string Category(Reading r)
	{
		bool flag = r.Id.Contains("hdd") || r.Id.Contains("nvme") || r.Id.Contains("ssd");
		if (r.Id.StartsWith("disk.") || (flag && r.Type == "Load"))
		{
			return "Disk";
		}
		if (r.Id.StartsWith("/nic"))
		{
			return "Network";
		}
		if (flag && r.Type == "Temperature")
		{
			return "StorageTemperature";
		}
		if (r.Type == "Temperature" && (r.Name.Contains("Memory", StringComparison.OrdinalIgnoreCase) || r.Name.Contains("VRAM", StringComparison.OrdinalIgnoreCase)))
		{
			return "MemoryTemperature";
		}
		if (r.Id.StartsWith("present."))
		{
			return "FPS";
		}
		bool flag2 = r.Device == "Windows";
		if (!flag2)
		{
			string type = r.Type;
			bool flag3 = ((type == "Data" || type == "SmallData") ? true : false);
			flag2 = flag3;
		}
		if (flag2)
		{
			return "Memory";
		}
		return r.Type;
	}
}
