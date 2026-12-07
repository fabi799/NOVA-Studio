using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Nova;

public static class Configuration
{
	public static PerformanceOptions Performance()
	{
		return SafeFiles.Read<PerformanceOptions>(Path.Combine(Store.Root, "performance.json"), Normalize);
	}

	public static Preferences Preferences()
	{
		return SafeFiles.Read<Preferences>(Path.Combine(Store.Root, "settings.json"), Normalize);
	}

	public static void Normalize(Preferences p)
	{
		p.Port = p.Port?.Trim().ToUpperInvariant() ?? "AUTO";
		if (p.Port != "AUTO" && !Regex.IsMatch(p.Port, "^COM[1-9][0-9]{0,3}$"))
		{
			p.Port = "AUTO";
		}
		p.Brightness = Math.Clamp(p.Brightness, 0, 100);
		p.Orientation = Math.Clamp(p.Orientation, 0, 3);
		p.SensorMs = Math.Clamp(p.SensorMs, 250, 300000);
		p.FrameMs = Math.Clamp(p.FrameMs, 100, 10000);
	}

	public static void Normalize(PerformanceOptions o)
	{
		if (File.Exists(Path.Combine(AppContext.BaseDirectory, "installed.marker")))
		{
			o.ElevatedStartup = true;
		}
		PerformanceOptions performanceOptions = o;
		if (performanceOptions.Intervals == null)
		{
			Dictionary<string, int> dictionary = (performanceOptions.Intervals = new Dictionary<string, int>());
		}
		performanceOptions = o;
		if (performanceOptions.Individual == null)
		{
			Dictionary<string, int> dictionary = (performanceOptions.Individual = new Dictionary<string, int>());
		}
		foreach (KeyValuePair<string, int> interval in new PerformanceOptions().Intervals)
		{
			o.Intervals.TryAdd(interval.Key, interval.Value);
		}
		string[] array = o.Intervals.Keys.ToArray();
		foreach (string key in array)
		{
			o.Intervals[key] = Math.Clamp(o.Intervals[key], 250, 300000);
		}
		array = o.Individual.Keys.ToArray();
		foreach (string key2 in array)
		{
			o.Individual[key2] = Math.Clamp(o.Individual[key2], 250, 300000);
		}
		if (!new ReadOnlySpan<string>(new string[8] { "Ultraeficiente", "Equilibrado", "Rendimiento visual", "Personalizado", "Eficiencia", "Fluidez", "Ahorro de recursos", "Máxima fluidez" }).Contains(o.Profile))
		{
			o.Profile = "Equilibrado";
		}
		o.AnimationFps = Math.Clamp(o.AnimationFps, PerformanceOptions.MinAnimationFps, PerformanceOptions.MaxAnimationFps);
		o.RenderHz = Math.Clamp(o.RenderHz, PerformanceOptions.MinRenderHz, PerformanceOptions.MaxRenderHz);
		o.SendHz = Math.Clamp(o.SendHz, PerformanceOptions.MinSendHz, PerformanceOptions.MaxSendHz);
		o.SmoothMs = Math.Clamp(o.SmoothMs, PerformanceOptions.MinSmoothMs, PerformanceOptions.MaxSmoothMs);
		o.GamingFps = Math.Clamp(o.GamingFps, PerformanceOptions.MinGamingFps, PerformanceOptions.MaxGamingFps);
		o.IdleSeconds = Math.Clamp(o.IdleSeconds, 30, 36000);
		o.StartupDelay = Math.Clamp(o.StartupDelay, PerformanceOptions.MinStartupDelay, PerformanceOptions.MaxStartupDelay);
		o.Priority = LaunchPolicy.ResolvePriority(o.Priority ?? "BelowNormal", gaming: false, o.Profile).ToString();
		performanceOptions = o;
		if (performanceOptions.Exclusions == null)
		{
			string text = (performanceOptions.Exclusions = "explorer,NOVA.Studio");
		}
		performanceOptions = o;
		if (performanceOptions.GamingApps == null)
		{
			string text = (performanceOptions.GamingApps = "");
		}
		performanceOptions = o;
		if (performanceOptions.AlternateProject == null)
		{
			string text = (performanceOptions.AlternateProject = "");
		}
		if (!new ReadOnlySpan<string>(new string[3] { "Continuar", "Apagar", "Diseño alternativo" }).Contains(o.LockAction))
		{
			o.LockAction = "Continuar";
		}
		if (!new ReadOnlySpan<string>(new string[3] { "Continuar", "Apagar", "Diseño alternativo" }).Contains(o.IdleAction))
		{
			o.IdleAction = "Continuar";
		}
		performanceOptions = o;
		if (performanceOptions.Shortcuts == null)
		{
			Dictionary<string, string> dictionary4 = (performanceOptions.Shortcuts = new Dictionary<string, string>());
		}
		foreach (KeyValuePair<string, string> @default in KeyboardCommands.Defaults)
		{
			o.Shortcuts.TryAdd(@default.Key, @default.Value);
		}
		KeyboardCommands.Validate(o.Shortcuts);
	}
}
