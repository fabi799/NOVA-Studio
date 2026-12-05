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
		try
		{
			NativeLoader.Secure();
			System.Windows.Forms.Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
			Directory.SetCurrentDirectory(AppContext.BaseDirectory);
			int num = Array.IndexOf(args, "--qa-root");
			if (num < 0 && args.Any((string a) => new ReadOnlySpan<string>(new string[9] { "--audit", "--ui-test", "--stability", "--usb-cycle", "--background-benchmark", "--qa-ui", "--qa-performance", "--endurance", "--qa-physical" }).Contains(a)))
			{
				throw new ArgumentException("Las pruebas que cambian diseños requieren --qa-root con una carpeta independiente. Tus proyectos no se han modificado.");
			}
			if (num >= 0)
			{
				if (num + 1 >= args.Length)
				{
					throw new ArgumentException("Falta la carpeta de pruebas.");
				}
				Store.Root = Path.GetFullPath(args[num + 1]);
				RuntimeState.Testing = true;
				RuntimeState.PhysicalTest = args.Contains("--qa-physical");
			}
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
			if (args.Contains("--v3-checks"))
			{
				return QaChecks.Run();
			}
			if (args.Contains("--v2-checks"))
			{
				return V2Checks.Run();
			}
			if (args.Contains("--selftest"))
			{
				return Checks.Run();
			}
			if (args.Contains("--device-test"))
			{
				return Checks.DeviceTest();
			}
			if (args.Contains("--probe"))
			{
				return Checks.Probe();
			}
			if (args.Contains("--benchmark"))
			{
				return Checks.Benchmark(args);
			}
			string text = (RuntimeState.InstanceSuffix = (RuntimeState.Testing ? ("-QA-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Store.Root))).Substring(0, 16)) : ""));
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
			if (!RuntimeState.ShowAtLaunch && LaunchPolicy.Hidden(args, RuntimeState.Options.StartHidden))
			{
				window.ShowInTaskbar = false;
				window.Opacity = 0.0;
			}
			if (args.Contains("--background-benchmark"))
			{
				window.Loaded += async (object s, RoutedEventArgs e4) =>
				{
					await window.TestBackground();
				};
			}
			if (args.Contains("--audit"))
			{
				window.Loaded += async (object s, RoutedEventArgs e4) =>
				{
					await window.AuditSuite();
				};
			}
			if (args.Contains("--stability"))
			{
				window.Loaded += async (object s, RoutedEventArgs e4) =>
				{
					await window.StabilityRun();
				};
			}
			if (args.Contains("--usb-cycle"))
			{
				window.Loaded += async (object s, RoutedEventArgs e4) =>
				{
					await window.UsbCycleTest();
				};
			}
			if (args.Contains("--startup-check"))
			{
				window.Loaded += async (object s, RoutedEventArgs e4) =>
				{
					await window.VerifyStartup();
				};
			}
			if (args.Contains("--ui-test"))
			{
				window.Loaded += async (object s, RoutedEventArgs e4) =>
				{
					await window.TestUi();
				};
			}
			if (args.Contains("--qa-ui"))
			{
				window.Loaded += async (object s, RoutedEventArgs e4) =>
				{
					await window.QaUi();
				};
			}
			if (args.Contains("--qa-performance"))
			{
				window.Loaded += async (object s, RoutedEventArgs e4) =>
				{
					await window.QaPerformance();
				};
			}
			if (args.Contains("--endurance"))
			{
				window.Loaded += async (object s, RoutedEventArgs e4) =>
				{
					await window.Endurance(args);
				};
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
