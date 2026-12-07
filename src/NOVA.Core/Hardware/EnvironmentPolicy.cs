using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Nova;

public static class EnvironmentPolicy
{
	private struct Rect
	{
		public int Left;

		public int Top;

		public int Right;

		public int Bottom;
	}

	private struct LastInput
	{
		public uint Size;

		public uint Tick;
	}

	private struct Throttle
	{
		public uint Version;

		public uint Control;

		public uint State;
	}

	private static string cachedExclusionsRaw = "";
	private static string[] cachedExclusions = Array.Empty<string>();
	private static string cachedGamingAppsRaw = "";
	private static string[] cachedGamingApps = Array.Empty<string>();

	private static string[] GetCachedList(string raw, ref string cachedRaw, ref string[] cachedList)
	{
		if (string.Equals(raw, cachedRaw, StringComparison.Ordinal))
		{
			return cachedList;
		}
		cachedRaw = raw ?? "";
		cachedList = string.IsNullOrWhiteSpace(cachedRaw)
			? Array.Empty<string>()
			: cachedRaw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		return cachedList;
	}

	public static void Update()
	{
		nint foregroundWindow = GetForegroundWindow();
		uint id = 0;
		if (foregroundWindow != IntPtr.Zero)
		{
			GetWindowThreadProcessId(foregroundWindow, out id);
		}
		RuntimeState.ForegroundPid = (int)id;
		string text = "";
		if (id != 0)
		{
			try
			{
				using Process process = Process.GetProcessById((int)id);
				text = process.ProcessName;
			}
			catch (ArgumentException)
			{
				text = "";
			}
			catch (InvalidOperationException)
			{
				text = "";
			}
		}
		RuntimeState.ForegroundName = text;
		PerformanceOptions options = RuntimeState.Options;
		string[] exclusions = GetCachedList(options.Exclusions, ref cachedExclusionsRaw, ref cachedExclusions);
		bool flag = text.Length > 0 && exclusions.Contains(text, StringComparer.OrdinalIgnoreCase);
		bool flag2 = false;
		if (foregroundWindow != IntPtr.Zero && GetWindowRect(foregroundWindow, out var r))
		{
			Rectangle bounds = Screen.FromHandle(foregroundWindow).Bounds;
			flag2 = r.Left <= bounds.Left && r.Top <= bounds.Top && r.Right >= bounds.Right && r.Bottom >= bounds.Bottom;
		}
		string[] gamingApps = GetCachedList(options.GamingApps, ref cachedGamingAppsRaw, ref cachedGamingApps);
		bool flag3 = text.Length > 0 && gamingApps.Contains(text, StringComparer.OrdinalIgnoreCase);
		RuntimeState.Gaming = options.ManualGaming || (options.AutoGaming && !flag && id != Environment.ProcessId && (flag2 | flag3));
	}

	public static bool Idle()
	{
		LastInput i = new LastInput
		{
			Size = (uint)Marshal.SizeOf<LastInput>()
		};
		if (GetLastInputInfo(ref i))
		{
			return (uint)(Environment.TickCount - (int)i.Tick) / 1000u >= RuntimeState.Options.IdleSeconds;
		}
		return false;
	}

	public static void Priority()
	{
		try
		{
			using Process process = Process.GetCurrentProcess();
			process.PriorityClass = LaunchPolicy.ResolvePriority(RuntimeState.Options.Priority, RuntimeState.Gaming, RuntimeState.Options.Profile);
			Throttle info = new Throttle
			{
				Version = 1u,
				Control = 1u,
				State = (RuntimeState.Options.Eco ? 1u : 0u)
			};
			SetProcessInformation(process.Handle, 4, ref info, Marshal.SizeOf<Throttle>());
		}
		catch (Exception e)
		{
			Store.Log(e);
		}
	}

	[DllImport("user32.dll")]
	private static extern nint GetForegroundWindow();

	[DllImport("user32.dll")]
	private static extern uint GetWindowThreadProcessId(nint h, out uint id);

	[DllImport("user32.dll")]
	private static extern bool GetWindowRect(nint h, out Rect r);

	[DllImport("user32.dll")]
	private static extern bool GetLastInputInfo(ref LastInput i);

	[DllImport("kernel32.dll")]
	private static extern bool SetProcessInformation(nint h, int type, ref Throttle info, int size);
}
