using System;
using System.IO;

namespace Nova;

public static class Deployment
{
	public static int Configure(string[] args)
	{
		Preferences preferences = Configuration.Preferences();
		PerformanceOptions performanceOptions = Configuration.Performance();
		if (Enabled("--migrate"))
		{
			int num = Array.IndexOf(args, "--migrate");
			string text = (num >= 0 && num + 1 < args.Length) ? Path.Combine(args[num + 1], "data") : "";
			if (!string.IsNullOrEmpty(text) && Directory.Exists(text))
			{
				string? backupRoot = null;
				foreach (string item in Directory.EnumerateFiles(text, "*", new EnumerationOptions
				{
					RecurseSubdirectories = true,
					AttributesToSkip = FileAttributes.ReparsePoint
				}))
				{
					string value = Path.GetExtension(item).ToLowerInvariant();
					if (!new ReadOnlySpan<string>(new string[6] { ".json", ".png", ".jpg", ".jpeg", ".gif", ".bmp" }).Contains(value) || (File.GetAttributes(item) & FileAttributes.ReparsePoint) != 0)
					{
						continue;
					}
					string relativePath = Path.GetRelativePath(text, item);
					string text2 = Path.Combine(Store.Root, relativePath);
					if (File.Exists(text2))
					{
						continue;
					}
					backupRoot ??= Path.Combine(Store.Root, "migration-backup-" + DateTime.Now.ToString("yyyyMMddHHmmss"));
					string backupFile = Path.Combine(backupRoot, relativePath);
					Directory.CreateDirectory(Path.GetDirectoryName(backupFile)!);
					File.Copy(item, backupFile, overwrite: true);
					Directory.CreateDirectory(Path.GetDirectoryName(text2)!);
					string text3 = text2 + "." + Guid.NewGuid().ToString("N") + ".tmp";
					try
					{
						File.Copy(item, text3);
						File.Move(text3, text2);
					}
					finally
					{
						if (File.Exists(text3))
						{
							File.Delete(text3);
						}
					}
				}
				preferences = Configuration.Preferences();
				performanceOptions = Configuration.Performance();
			}
		}
		performanceOptions.StartHidden = Enabled("--hidden");
		performanceOptions.RestoreDesign = Enabled("--restore");
		performanceOptions.ElevatedStartup = true;
		if (!File.Exists(Path.Combine(Store.Root, "installed.json")))
		{
			performanceOptions.StartupDelay = 15;
		}
		if (!File.Exists(Path.Combine(Store.Root, "installed.json")))
		{
			preferences.Motherboard = true;
		}
		preferences.AutoStart = Enabled("--auto");
		preferences.Simulation = false;
		preferences.Reconnect = true;
		Store.Atomic(Path.Combine(Store.Root, "settings.json"), Store.Serialize(preferences));
		Store.Atomic(Path.Combine(Store.Root, "performance.json"), Store.Serialize(performanceOptions));
		Store.Atomic(Path.Combine(Store.Root, "installed.json"), Store.Serialize(new
		{
			Version = typeof(Deployment).Assembly.GetName().Version.ToString(),
			Time = DateTimeOffset.Now
		}));
		return Startup.Scheduled(preferences.AutoStart);
		bool Enabled(string key)
		{
			return args.Contains(key);
		}
	}
}
