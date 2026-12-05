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

	public static void Update()
	{
		nint foregroundWindow = GetForegroundWindow();
		GetWindowThreadProcessId(foregroundWindow, out var id);
		RuntimeState.ForegroundPid = (int)id;
		string text = "";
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
		RuntimeState.ForegroundName = text;
		PerformanceOptions options = RuntimeState.Options;
		bool flag = options.Exclusions.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Contains(text, StringComparer.OrdinalIgnoreCase);
		bool flag2 = false;
		if (foregroundWindow != IntPtr.Zero && GetWindowRect(foregroundWindow, out var r))
		{
			Rectangle bounds = Screen.FromHandle(foregroundWindow).Bounds;
			flag2 = r.Left <= bounds.Left && r.Top <= bounds.Top && r.Right >= bounds.Right && r.Bottom >= bounds.Bottom;
		}
		bool flag3 = options.GamingApps.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Contains(text, StringComparer.OrdinalIgnoreCase);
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
