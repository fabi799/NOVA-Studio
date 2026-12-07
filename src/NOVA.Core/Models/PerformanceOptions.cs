using System;
using System.Collections.Generic;

namespace Nova;

public sealed class PerformanceOptions
{
	public const int MinRenderHz = 1;
	public const int MaxRenderHz = 60;
	public const int MinSendHz = 1;
	public const int MaxSendHz = 30;
	public const int MinAnimationFps = 1;
	public const int MaxAnimationFps = 60;
	public const int MinGamingFps = 1;
	public const int MaxGamingFps = 30;
	public const int MinSmoothMs = 0;
	public const int MaxSmoothMs = 5000;
	public const int MinStartupDelay = 0;
	public const int MaxStartupDelay = 300;

	public Dictionary<string, string> Shortcuts { get; set; } = new Dictionary<string, string>();

	public string Profile { get; set; } = "Equilibrado";

	public Dictionary<string, int> Intervals { get; set; } = new Dictionary<string, int>
	{
		{ "Temperature", 1000 },
		{ "Load", 1000 },
		{ "Clock", 1000 },
		{ "Power", 1000 },
		{ "Voltage", 2000 },
		{ "Fan", 2000 },
		{ "Memory", 2000 },
		{ "MemoryTemperature", 2000 },
		{ "Network", 1000 },
		{ "StorageTemperature", 15000 },
		{ "Disk", 60000 },
		{ "FPS", 750 }
	};

	public Dictionary<string, int> Individual { get; set; } = new Dictionary<string, int>();

	public int AnimationFps { get; set; } = 30;

	public int RenderHz { get; set; } = 30;

	public int SendHz { get; set; } = 5;

	public int SmoothMs { get; set; }

	public bool ElevatedStartup { get; set; }

	public bool AutoGaming { get; set; } = true;

	public bool ManualGaming { get; set; }

	public int GamingFps { get; set; } = 10;

	public string Exclusions { get; set; } = "explorer,NOVA.Studio";

	public string GamingApps { get; set; } = "";

	public string Priority { get; set; } = "BelowNormal";

	public bool Eco { get; set; }

	public bool SoftwareRender { get; set; } = true;

	public bool Paused { get; set; }

	public bool ScreenOff { get; set; }

	public bool StartHidden { get; set; }

	public bool RestoreDesign { get; set; } = true;

	public bool AutoConnect { get; set; } = true;

	public int StartupDelay { get; set; }

	public string LockAction { get; set; } = "Continuar";

	public string AlternateProject { get; set; } = "";

	public int IdleSeconds { get; set; } = 300;

	public string IdleAction { get; set; } = "Continuar";

	public bool CaptureFps { get; set; } = true;

	public bool BandDiff { get; set; } = true;

	public static readonly string[] OfficialProfiles = new[]
	{
		"Ultraeficiente",
		"Equilibrado",
		"Rendimiento visual",
		"Personalizado"
	};

	public static bool IsEfficiencyProfile(string profile)
		=> profile == "Ultraeficiente" || profile == "Eficiencia" || profile == "Ahorro de recursos";

	public static bool IsFluidityProfile(string profile)
		=> profile == "Rendimiento visual" || profile == "Fluidez" || profile == "Máxima fluidez";

	public static string CanonicalProfile(string? profile)
	{
		if (string.IsNullOrWhiteSpace(profile)) return "Equilibrado";
		if (IsEfficiencyProfile(profile)) return "Ultraeficiente";
		if (IsFluidityProfile(profile)) return "Rendimiento visual";
		return profile == "Personalizado" ? "Personalizado" : "Equilibrado";
	}

	public void ApplyPreset(string profile)
	{
		string canonical = CanonicalProfile(profile);
		Profile = canonical;
		switch (canonical)
		{
			case "Ultraeficiente":
				RenderHz = 10;
				SendHz = 2;
				AnimationFps = 10;
				GamingFps = 5;
				Priority = "BelowNormal";
				Eco = true;
				break;
			case "Equilibrado":
				RenderHz = 30;
				SendHz = 5;
				AnimationFps = 30;
				GamingFps = 10;
				Priority = "BelowNormal";
				Eco = false;
				break;
			case "Rendimiento visual":
				RenderHz = 60;
				SendHz = 15;
				AnimationFps = 60;
				GamingFps = 20;
				Priority = "Normal";
				Eco = false;
				break;
		}
	}

	public int Interval(string id, string category, bool gaming)
	{
		int valueOrDefault = Individual.GetValueOrDefault(id, Intervals.GetValueOrDefault(category, 1000));
		double num;
		bool flag;
		if (IsEfficiencyProfile(Profile))
		{
			switch (category)
			{
			case "Voltage":
			case "Fan":
			case "StorageTemperature":
				flag = true;
				break;
			default:
				flag = false;
				break;
			}
			num = (flag ? 3.0 : 2.5);
		}
		else
		{
			flag = IsFluidityProfile(Profile);
			if (flag)
			{
				bool flag2;
				switch (category)
				{
				case "Temperature":
				case "Load":
				case "Clock":
				case "Power":
					flag2 = true;
					break;
				default:
					flag2 = false;
					break;
				}
				flag = flag2;
			}
			num = (flag ? 0.5 : 1.0);
		}
		double num2 = num;
		if (Profile == "Personalizado")
		{
			num2 = 1.0;
		}
		flag = gaming;
		if (flag)
		{
			bool flag2;
			switch (category)
			{
			case "Voltage":
			case "Fan":
			case "StorageTemperature":
			case "Disk":
				flag2 = true;
				break;
			default:
				flag2 = false;
				break;
			}
			flag = flag2;
		}
		if (flag)
		{
			num2 *= 3.0;
		}
		return Math.Clamp((int)((double)valueOrDefault * num2), 250, 300000);
	}

	public int Fps(bool gaming)
	{
		int num = (IsEfficiencyProfile(Profile) ? 10 : AnimationFps);
		return Math.Clamp(gaming ? Math.Min(num, GamingFps) : num, 1, 60);
	}
}
