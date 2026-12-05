#define TRACE
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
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
			int shotIdx = Array.IndexOf(args, "--audit-screenshots");
			string? screenshotDir = (shotIdx >= 0 && shotIdx + 1 < args.Length) ? args[shotIdx + 1] : null;
			int probeIdx = Array.IndexOf(args, "--profile-probe");
			string? probeOutPath = (probeIdx >= 0 && probeIdx + 1 < args.Length) ? args[probeIdx + 1] : null;
			int projIdx = Array.IndexOf(args, "--probe-project");
			string? probeProjectPath = (projIdx >= 0 && projIdx + 1 < args.Length) ? args[projIdx + 1] : null;
			if (!string.IsNullOrEmpty(screenshotDir) || !string.IsNullOrEmpty(probeOutPath))
			{
				Store.Root = Path.Combine(Path.GetTempPath(), "nova_probe_" + Guid.NewGuid().ToString("N")[..8]);
				RuntimeState.Testing = true;
			}
			Directory.SetCurrentDirectory(AppContext.BaseDirectory);
			Store.Init();
			if (args.Contains("--install-config"))
			{
				return Deployment.Configure(args);
			}
			RuntimeState.Options = Configuration.Performance();
			RuntimeState.PublishOptions();
			if (args.Contains("--register-task"))
			{
				return Startup.Scheduled(enable: true);
			}
			if (args.Contains("--unregister-task"))
			{
				return Startup.Scheduled(enable: false);
			}
			string text = (RuntimeState.InstanceSuffix = "");
			bool createdNew;
			using Mutex mutex = new Mutex(initiallyOwned: true, "Local\\NOVA-Studio-Desktop" + text, out createdNew);
			if (!createdNew)
			{
				if (!args.Contains("--elevated-restart"))
				{
					if (LaunchPolicy.RevealExisting(args))
					{
						try
						{
							using EventWaitHandle eventWaitHandle = EventWaitHandle.OpenExisting("Local\\NOVA-Studio-Open" + text);
							eventWaitHandle.Set();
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
			RuntimeState.InstanceSuffix = text;
			using EventWaitHandle eventWaitHandle2 = new EventWaitHandle(initialState: false, EventResetMode.AutoReset, "Local\\NOVA-Studio-Open" + text);
			if (LaunchPolicy.IsStartup(args))
			{
				RuntimeState.ShowAtLaunch = eventWaitHandle2.WaitOne(RuntimeState.Options.StartupDelay * 1000);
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
			MainWindow window = new MainWindow();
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
			else if (!RuntimeState.ShowAtLaunch && LaunchPolicy.Hidden(args, RuntimeState.Options.StartHidden))
			{
				window.ShowInTaskbar = false;
				window.Opacity = 0.0;
			}
			try
			{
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
}
