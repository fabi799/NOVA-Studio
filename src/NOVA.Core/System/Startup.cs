#define TRACE
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Win32;

namespace Nova;

public static class Startup
{
	public static bool Elevated
	{
		get
		{
			using WindowsIdentity ntIdentity = WindowsIdentity.GetCurrent();
			return new WindowsPrincipal(ntIdentity).IsInRole(WindowsBuiltInRole.Administrator);
		}
	}

	internal static bool IsTaskMissingException(Exception ex)
	{
		return ex is FileNotFoundException || (ex is COMException com && com.HResult == -2147024894);
	}

	public static int Scheduled(bool enable)
	{
		try
		{
			dynamic val = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
			val.Connect();
			dynamic folder = val.GetFolder("\\");
			if (!enable)
			{
				try
				{
					folder.DeleteTask("NOVA Studio", 0);
				}
				catch (Exception ex) when (IsTaskMissingException(ex))
				{
					Trace.TraceInformation("NOVA: la tarea no existía.");
				}
				Register(enabled: false);
				return 0;
			}
			dynamic val2 = val.NewTask(0);
			val2.RegistrationInfo.Description = "NOVA Studio · monitorización de minipantalla del usuario";
			val2.Principal.UserId = WindowsIdentity.GetCurrent().Name;
			val2.Principal.LogonType = 3;
			val2.Principal.RunLevel = 1;
			dynamic val3 = val2.Triggers.Create(9);
			val3.UserId = WindowsIdentity.GetCurrent().Name;
			dynamic val4 = val2.Actions.Create(0);
			val4.Path = Environment.ProcessPath;
			val4.Arguments = "--startup";
			val4.WorkingDirectory = AppContext.BaseDirectory;
			val2.Settings.DisallowStartIfOnBatteries = false;
			val2.Settings.StopIfGoingOnBatteries = false;
			val2.Settings.ExecutionTimeLimit = "PT0S";
			PerformanceOptions performanceOptions = Configuration.Performance();
			val2.Settings.Priority = LaunchPolicy.TaskPriority(LaunchPolicy.ResolvePriority(performanceOptions.Priority, gaming: false, performanceOptions.Profile));
			val2.Settings.MultipleInstances = 2;
			val2.Settings.StartWhenAvailable = true;
			val2.Settings.RunOnlyIfIdle = false;
			val2.Settings.IdleSettings.StopOnIdleEnd = false;
			string value = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + Path.DirectorySeparatorChar;
			if (!Path.GetFullPath(Environment.ProcessPath).StartsWith(value, StringComparison.OrdinalIgnoreCase))
			{
				throw new InvalidOperationException("El inicio elevado requiere instalar NOVA en Program Files con Setup.exe.");
			}
			using WindowsIdentity windowsIdentity = WindowsIdentity.GetCurrent();
			string value2 = windowsIdentity.User.Value;
			folder.RegisterTaskDefinition("NOVA Studio", val2, 22, null, null, 3, "O:BAG:SYD:P(A;;GA;;;SY)(A;;GA;;;BA)(A;;GRGX;;;" + value2 + ")");
			Register(enabled: false);
			return 0;
		}
		catch (Exception e)
		{
			Store.Log(e);
			return 1;
		}
	}

	public static string State()
	{
		try
		{
			dynamic val = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
			val.Connect();
			dynamic task = val.GetFolder("\\").GetTask("NOVA Studio");
			return "Inicio registrado: " + task.Definition.Actions.Item(1).Path + " · nivel " + task.Definition.Principal.RunLevel;
		}
		catch (Exception ex)
		{
			return "Inicio no disponible o no registrado: " + ex.Message;
		}
	}

	public static void RegisterElevated(bool enable)
	{
		if (Elevated)
		{
			if (Scheduled(enable) != 0)
			{
				throw new InvalidOperationException("No se pudo configurar el inicio.");
			}
			return;
		}
		using Process process = Process.Start(new ProcessStartInfo(Environment.ProcessPath, enable ? "--register-task" : "--unregister-task")
		{
			UseShellExecute = true,
			Verb = "runas",
			WindowStyle = ProcessWindowStyle.Hidden
		});
		process.WaitForExit();
		if (process.ExitCode != 0)
		{
			throw new InvalidOperationException("Windows no ha podido modificar la tarea de inicio. Consulta el registro.");
		}
	}

	public static void Register(bool enabled)
	{
		if (enabled && File.Exists(Path.Combine(AppContext.BaseDirectory, "installed.marker")))
		{
			if (Scheduled(enable: true) != 0)
			{
				throw new InvalidOperationException("No se pudo reparar la tarea de inicio.");
			}
			return;
		}
		using RegistryKey registryKey = Registry.CurrentUser.CreateSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Run");
		if (enabled)
		{
			registryKey.SetValue("NOVA Studio", "\"" + Environment.ProcessPath + "\" --startup");
		}
		else
		{
			registryKey.DeleteValue("NOVA Studio", throwOnMissingValue: false);
		}
	}

	public static void Elevate()
	{
		Process.Start(new ProcessStartInfo(Environment.ProcessPath, "--elevated-restart")
		{
			UseShellExecute = true,
			Verb = "runas",
			WorkingDirectory = AppContext.BaseDirectory
		});
	}

	public static void InstallCpu()
	{
		string text = Path.Combine(AppContext.BaseDirectory, "prerequisites", "PawnIO_setup.exe");
		if (!File.Exists(text))
		{
			throw new FileNotFoundException("No se encuentra el instalador firmado.");
		}
		using FileStream fileStream = File.OpenRead(text);
		if (Convert.ToHexString(SHA256.HashData(fileStream)) != "1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032")
		{
			throw new InvalidDataException("El instalador de PawnIO no coincide con el original firmado. No se ejecutará.");
		}
		fileStream.Close();
		using (Process.Start(new ProcessStartInfo(text, "-install")
		{
			UseShellExecute = true,
			Verb = "runas"
		}))
		{
		}
	}
}
