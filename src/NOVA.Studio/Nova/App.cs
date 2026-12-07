#define TRACE
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Nova;

public static class App
{
	[STAThread]
	public static int Main(string[] args)
	{
		Stopwatch startupSw = Stopwatch.StartNew();
		try
		{
			NativeLoader.Secure();
			System.Windows.Forms.Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);

			string? screenshotDir = ReadArgValue(args, "--audit-screenshots");
			string? probeOutPath = ReadArgValue(args, "--profile-probe");
			string? probeProjectPath = ReadArgValue(args, "--probe-project");
			string? verifyHiddenPath = ReadArgValue(args, "--verify-hidden-startup");
			string? isolatedInstance = ReadArgValue(args, "--isolated-instance");
			string? profileOverride = ReadArgValue(args, "--profile-override");
			bool forceSim = args.Contains("--force-simulation");

			bool isDiagnosticMode = !string.IsNullOrEmpty(screenshotDir)
				|| !string.IsNullOrEmpty(probeOutPath)
				|| !string.IsNullOrEmpty(verifyHiddenPath);

			string instanceSuffix = "";
			if (!string.IsNullOrEmpty(isolatedInstance))
			{
				string safeId = string.Concat(isolatedInstance.Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_'));
				if (string.IsNullOrEmpty(safeId)) safeId = Guid.NewGuid().ToString("N")[..8];
				instanceSuffix = "-iso-" + safeId;
				Store.Root = Path.Combine(Path.GetTempPath(), "nova_iso_" + safeId);
				RuntimeState.Testing = true;
			}
			else if (isDiagnosticMode)
			{
				string token = Guid.NewGuid().ToString("N")[..8];
				instanceSuffix = "-probe-" + token;
				Store.Root = Path.Combine(Path.GetTempPath(), "nova_probe_" + token);
				RuntimeState.Testing = true;
			}

			Directory.SetCurrentDirectory(AppContext.BaseDirectory);
			Store.Init();
			if (args.Contains("--install-config"))
			{
				return Deployment.Configure(args);
			}

			RuntimeState.Options = Configuration.Performance();
			if (!string.IsNullOrEmpty(verifyHiddenPath))
			{
				RuntimeState.Options.StartHidden = true;
				RuntimeState.Options.SoftwareRender = true;
			}
			if (!string.IsNullOrEmpty(profileOverride))
			{
				if (string.Equals(profileOverride, "Gaming", StringComparison.OrdinalIgnoreCase))
				{
					RuntimeState.Options.ApplyPreset("Equilibrado");
					RuntimeState.Options.ManualGaming = true;
					RuntimeState.Gaming = true;
				}
				else
				{
					RuntimeState.Options.ApplyPreset(profileOverride);
				}
			}
			RuntimeState.PublishOptions();

			if (args.Contains("--register-task"))
			{
				return Startup.Scheduled(enable: true);
			}
			if (args.Contains("--unregister-task"))
			{
				return Startup.Scheduled(enable: false);
			}

			RuntimeState.InstanceSuffix = instanceSuffix;
			bool createdNew;
			using Mutex mutex = new Mutex(initiallyOwned: true, "Local\\NOVA-Studio-Desktop" + instanceSuffix, out createdNew);
			if (!createdNew)
			{
				if (!args.Contains("--elevated-restart"))
				{
					if (LaunchPolicy.RevealExisting(args))
					{
						try
						{
							using EventWaitHandle existingSignal = EventWaitHandle.OpenExisting("Local\\NOVA-Studio-Open" + instanceSuffix);
							existingSignal.Set();
						}
						catch (WaitHandleCannotBeOpenedException e)
						{
							Store.Log(e);
							InstanceSignal.Reveal();
						}
						catch (UnauthorizedAccessException e2)
						{
							Store.Log(e2);
							InstanceSignal.Reveal();
						}
					}
					return 0;
				}
				try
				{
					if (!mutex.WaitOne(15000))
					{
						return 1;
					}
				}
				catch (AbandonedMutexException e3)
				{
					Store.Log(e3);
				}
			}

			using EventWaitHandle openEvent = CreateOpenSignalEvent("Local\\NOVA-Studio-Open" + instanceSuffix);
			if (LaunchPolicy.IsStartup(args) && string.IsNullOrEmpty(verifyHiddenPath))
			{
				RuntimeState.ShowAtLaunch = openEvent.WaitOne(RuntimeState.Options.StartupDelay * 1000);
			}

			System.Windows.Application application = new System.Windows.Application
			{
				ShutdownMode = ShutdownMode.OnMainWindowClose
			};
			ThemeManager.Initialize(application, Configuration.Preferences().Light);
			application.DispatcherUnhandledException += (object s, DispatcherUnhandledExceptionEventArgs e4) =>
			{
				Store.Log(e4.Exception);
				if (RuntimeState.Visible && !RuntimeState.Gaming)
				{
					System.Windows.MessageBox.Show(e4.Exception.Message, "NOVA Studio");
				}
				e4.Handled = true;
			};

			if (args.Contains("--default-renderer"))
			{
				RuntimeState.Options.SoftwareRender = false;
			}
			RenderOptions.ProcessRenderMode = (RuntimeState.Options.SoftwareRender ? RenderMode.SoftwareOnly : RenderMode.Default);

			bool startHidden = string.IsNullOrEmpty(screenshotDir)
				&& string.IsNullOrEmpty(probeOutPath)
				&& ((!RuntimeState.ShowAtLaunch && LaunchPolicy.Hidden(args, RuntimeState.Options.StartHidden))
					|| !string.IsNullOrEmpty(verifyHiddenPath));

			MainWindow window = new MainWindow(startHidden);
			if (forceSim)
			{
				window.Runtime.Preferences.Simulation = true;
				window.Simulation.UseSimulatedSensors = true;
			}

			if (!string.IsNullOrEmpty(screenshotDir))
			{
				window.Loaded += async (_, _) => await window.RunVisualAuditAsync(screenshotDir);
			}
			else if (!string.IsNullOrEmpty(probeOutPath))
			{
				window.Loaded += async (_, _) =>
				{
					double startupMs = startupSw.Elapsed.TotalMilliseconds;
					await window.RunProfileProbeAsync(probeOutPath, startupMs, probeProjectPath);
				};
			}

			try
			{
				if (startHidden)
				{
					// Structural fix (P0-08): NEVER call window.Show() or set Opacity = 0.0 on a non-layered WPF window.
					// Creating the Win32 HWND via EnsureHandle() registers InstanceSignal + WM_DEVICECHANGE while keeping IsWindowVisible == false.
					application.ShutdownMode = ShutdownMode.OnExplicitShutdown;
					application.MainWindow = window;
					window.PrepareHiddenStartup();

					if (!string.IsNullOrEmpty(verifyHiddenPath))
					{
						double hiddenStartupMs = startupSw.Elapsed.TotalMilliseconds;
						window.Dispatcher.BeginInvoke(
							DispatcherPriority.Background,
							new Action(async () => await window.RunHiddenStartupVerificationAsync(verifyHiddenPath, hiddenStartupMs)));
					}

					return application.Run();
				}

				return application.Run(window);
			}
			finally
			{
				mutex.ReleaseMutex();
			}
		}
		catch (Exception ex)
		{
			Store.Log(ex);
			try
			{
				File.WriteAllText(Path.Combine(Store.Root, "startup-error.txt"), ex.ToString());
			}
			catch (Exception ex2)
			{
				Trace.TraceError(ex2.ToString());
			}
			return 1;
		}
	}

	private static string? ReadArgValue(string[] args, string flag)
	{
		int idx = Array.IndexOf(args, flag);
		return (idx >= 0 && idx + 1 < args.Length) ? args[idx + 1] : null;
	}

	internal static EventWaitHandle CreateOpenSignalEvent(string name)
	{
		try
		{
			if (Startup.Elevated)
			{
				using WindowsIdentity identity = WindowsIdentity.GetCurrent();
				if (identity.User != null)
				{
					EventWaitHandleSecurity sec = new();
					sec.AddAccessRule(new EventWaitHandleAccessRule(
						identity.User,
						EventWaitHandleRights.Modify | EventWaitHandleRights.Synchronize,
						AccessControlType.Allow));
					return EventWaitHandleAcl.Create(
						initialState: false,
						mode: EventResetMode.AutoReset,
						name: name,
						createdNew: out _,
						eventSecurity: sec);
				}
			}
		}
		catch (Exception ex)
		{
			Store.Log(ex);
		}
		return new EventWaitHandle(initialState: false, EventResetMode.AutoReset, name);
	}
}
