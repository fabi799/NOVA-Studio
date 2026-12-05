using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Forms;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Nova;

public sealed class MainWindow : Window
{
	private sealed record SensorOption(string Id, string Name);

	private EventWaitHandle? openSignal;

	private RegisteredWaitHandle? openRegistration;

	private readonly HashSet<string> used = new HashSet<string>();

	private string demandKey = "";

	private long animationStamp = long.MinValue;

	private long renderedRevision = -1L;

	private long deviceGeneration = -1L;

	private bool invalidateFrame = true;

	private RenderTargetBitmap? lastBitmap;

	private DateTime lastPolicy;

	private DateTime lastDiagnostic;

	private DateTime lastAnimationProbe;

	private readonly Stopwatch uptime = Stopwatch.StartNew();

	private Project? lockedProject;

	private ProcessMeter? diagnosticMeter;

	private TextBlock? diagnosticText;

	private ContextMenuStrip? trayMenu;

	private double cpuTotal;

	private double cpuPeak;

	private int diagSamples;

	private long prevQueries;

	private long prevRendered;

	private long prevSent;

	private DateTime diagTime = DateTime.UtcNow;

	private Project project = Templates.Hardware("Mi pantalla");

	private Preferences prefs = new Preferences();

	private readonly Sensors sensors = new Sensors();

	private readonly Renderer renderer = new Renderer();

	private readonly History history = new History();

	private Device device;

	private readonly Grid shell = new Grid();

	private readonly ContentControl body = new ContentControl();

	private readonly TextBlock status = new TextBlock();

	private readonly TextBlock title = new TextBlock();

	private readonly EditorSurface canvas = new EditorSurface();

	private readonly StackPanel inspector = new StackPanel();

	private readonly System.Windows.Controls.ListBox layers = new System.Windows.Controls.ListBox
	{
		SelectionMode = System.Windows.Controls.SelectionMode.Extended
	};

	private readonly System.Windows.Controls.Image homePreview = new System.Windows.Controls.Image();

	private readonly TextBlock homeStats = new TextBlock();

	private readonly DispatcherTimer timer = new DispatcherTimer();

	private readonly NotifyIcon tray = new NotifyIcon();

	private readonly HashSet<string> selection = new HashSet<string>();

	private List<Layer> clipboard = new List<Layer>();

	private string page = "Editor";

	private string current = "";

	private bool dirty;

	private bool loading;

	private bool closing;

	private bool resourcesReleased;

	private DateTime lastSave;

	private DateTime lastFrame;

	private DateTime lastSensor;

	private double zoom = 1.0;

	private System.Windows.Media.Brush bg = System.Windows.Media.Brushes.Black;

	private System.Windows.Media.Brush panel = System.Windows.Media.Brushes.Black;

	private System.Windows.Media.Brush ink = System.Windows.Media.Brushes.White;

	private System.Windows.Media.Brush muted = System.Windows.Media.Brushes.Gray;

	private System.Windows.Controls.DataGrid? sensorGrid;

	private System.Windows.Controls.TextBox? sensorSearch;

	private readonly Dictionary<string, SensorRow> sensorRows = new Dictionary<string, SensorRow>();

	private readonly ObservableCollection<SensorRow> visibleSensorRows = new ObservableCollection<SensorRow>();

	private void InitPerformance()
	{
		openSignal = new EventWaitHandle(initialState: false, EventResetMode.AutoReset, "Local\\NOVA-Studio-Open" + RuntimeState.InstanceSuffix);
		openRegistration = ThreadPool.RegisterWaitForSingleObject(openSignal, (object? s, bool t) =>
		{
			Dispatcher.BeginInvoke(new Action(Restore));
		}, null, -1, executeOnlyOnce: false);
		if (Environment.GetCommandLineArgs().Contains("--default-renderer"))
		{
			RuntimeState.Options.SoftwareRender = false;
		}
		RenderOptions.ProcessRenderMode = (RuntimeState.Options.SoftwareRender ? RenderMode.SoftwareOnly : RenderMode.Default);
		EnvironmentPolicy.Priority();
		SystemEvents.SessionSwitch += SessionSwitch;
		SourceInitialized += (object? s, EventArgs e) =>
		{
			HwndSource hwndSource = (HwndSource)PresentationSource.FromVisual(this);
			InstanceSignal.Allow(hwndSource.Handle);
			hwndSource.AddHook(delegate(nint h, int message, nint w, nint l, ref bool handled)
			{
				if (message == (int)InstanceSignal.Message)
				{
					Restore();
					handled = true;
				}
				if (message == 537)
				{
					device.Reconnect();
					invalidateFrame = true;
				}
				return IntPtr.Zero;
			});
		};
		Loaded += (object s, RoutedEventArgs e) =>
		{
			if (!RuntimeState.ShowAtLaunch && Environment.GetCommandLineArgs().Contains("--startup") && RuntimeState.Options.StartHidden)
			{
				Hide();
			}
		};
		ConfigureTray();
	}

	private void SavePerformance()
	{
		Configuration.Normalize(RuntimeState.Options);
		RuntimeState.PublishOptions();
		sensors.RefreshIntervals();
		Store.Atomic(Path.Combine(Store.Root, "performance.json"), Store.Serialize(RuntimeState.Options));
		EnvironmentPolicy.Priority();
		device.Notify();
		invalidateFrame = true;
	}

	private void ConfigureDemand()
	{
		bool num = (RuntimeState.Visible = IsVisible && WindowState != WindowState.Minimized && !RuntimeState.Locked && !RuntimeState.Suspended);
		bool includeAll = num && page == "Sensores";
		bool flag = num || (!prefs.Simulation && device.Connected && !RuntimeState.Options.Paused && !RuntimeState.Options.ScreenOff && !RuntimeState.OutputOff);
		string text = string.Join("|", (from l in project.Layers
			where l.Visible && !string.IsNullOrEmpty(l.Sensor)
			select l.Sensor).Distinct().Order()) + "/charts:" + string.Join(",", (from l in project.Layers
			where l.Visible && l.Kind == "Chart"
			select l.Sensor).Distinct().Order()) + "/" + includeAll + "/" + flag;
		if (!(text != demandKey))
		{
			return;
		}
		used.Clear();
		if (flag)
		{
			used.UnionWith(from l in project.Layers
				where l.Visible
				select l.Sensor into i
				where !string.IsNullOrEmpty(i)
				select i);
		}
		sensors.SetCharts(from l in project.Layers
			where l.Visible && l.Kind == "Chart"
			select l.Sensor);
		sensors.SetDemand(used, includeAll);
		demandKey = text;
		invalidateFrame = true;
	}

	private void OptimizedTick(object? sender, EventArgs args)
	{
		try
		{
			DateTime utcNow = DateTime.UtcNow;
			bool flag = IsVisible && WindowState != WindowState.Minimized && !RuntimeState.Locked && !RuntimeState.Suspended;
			ConfigureDemand();
			if ((utcNow - lastPolicy).TotalSeconds >= 2.0)
			{
				bool gaming = RuntimeState.Gaming;
				if (!RuntimeState.Testing)
				{
					EnvironmentPolicy.Update();
				}
				if (gaming != RuntimeState.Gaming)
				{
					EnvironmentPolicy.Priority();
					sensors.RefreshIntervals();
				}
				ApplyLockIdle();
				lastPolicy = utcNow;
			}
			bool flag2 = renderer.Animated(project);
			bool flag3 = RuntimeState.Options.SmoothMs > 0 && used.Count > 0;
			int num = Math.Max(renderer.VisualInterval(project), Math.Max(1000 / RuntimeState.Options.Fps(RuntimeState.Gaming), 1000 / Math.Clamp(RuntimeState.Options.RenderHz, 1, 60)));
			bool flag4 = flag2 && (utcNow - lastAnimationProbe).TotalMilliseconds >= (double)num;
			if (flag4)
			{
				lastAnimationProbe = utcNow;
			}
			int num2;
			if (flag3)
			{
				num2 = Math.Max(1000 / RuntimeState.Options.Fps(RuntimeState.Gaming), 1000 / Math.Clamp(RuntimeState.Options.RenderHz, 1, 60));
			}
			else
			{
				num2 = (flag4 ? Math.Min(num, 1000) : Math.Clamp(prefs.FrameMs, 100, 10000));
			}
			timer.Interval = TimeSpan.FromMilliseconds(flag3 ? num2 : (flag2 ? Math.Min(1000, num) : (flag ? 250 : 1000)));
			bool flag5 = renderedRevision != sensors.Revision || deviceGeneration != device.Generation;
			bool flag6 = flag4 && animationStamp != renderer.AnimationStamp(project);
			if ((invalidateFrame | flag5 | flag6 | flag3) && (utcNow - lastFrame).TotalMilliseconds >= (double)num2)
			{
				RenderFrame(invalidateFrame);
				lastFrame = utcNow;
			}
			else
			{
				RuntimeState.Metrics.RenderSkipped++;
			}
			if (dirty && !RuntimeState.Gaming && (utcNow - lastSave).TotalSeconds >= 3.0)
			{
				SaveRecovery();
				dirty = false;
				lastSave = utcNow;
			}
			if (flag)
			{
				if (page == "Inicio")
				{
					homeStats.Text = "Conexión: " + device.Status + "\nFotogramas enviados: " + device.FramesSent + "\nBytes enviados: " + device.BytesSent;
				}
				if (page == "Sensores" && (utcNow - lastSensor).TotalSeconds >= 1.0)
				{
					UpdateSensors();
					lastSensor = utcNow;
				}
				if (page == "Diagnóstico" && (utcNow - lastDiagnostic).TotalSeconds >= 1.0)
				{
					UpdateDiagnostics();
					lastDiagnostic = utcNow;
				}
				status.Text = (SafeFiles.ActiveNotice(out string result) ? (result + " · ") : "") + device.Status + " · " + RuntimeState.Options.Profile + (RuntimeState.Gaming ? " · Gaming" : "") + " · " + project.Width + " × " + project.Height;
			}
			else
			{
				body.BeginAnimation(UIElement.OpacityProperty, null);
			}
		}
		catch (Exception e)
		{
			Store.Log(e);
		}
	}

	private void RenderFrame(bool force)
	{
		ConfigureDemand();
		long revision = sensors.Revision;
		bool flag = IsVisible && WindowState != WindowState.Minimized && !RuntimeState.Locked && !RuntimeState.Suspended;
		if (force)
		{
			renderer.Invalidate();
		}
		if (!force && !invalidateFrame && !renderer.Animated(project) && RuntimeState.Options.SmoothMs == 0 && revision == renderedRevision && deviceGeneration == device.Generation)
		{
			RuntimeState.Metrics.RenderSkipped++;
		}
		else if (flag || (!prefs.Simulation && !RuntimeState.Options.Paused && !RuntimeState.Options.ScreenOff && !RuntimeState.OutputOff && (device.Connected || lastBitmap == null)))
		{
			Stopwatch stopwatch = Stopwatch.StartNew();
			lastBitmap = renderer.Render(project, sensors, reuse: true);
			RuntimeState.Metrics.RenderMs = stopwatch.Elapsed.TotalMilliseconds;
			RuntimeState.Metrics.Rendered++;
			device.Submit(Renderer.RentPixels(lastBitmap), project.Width, project.Height, pooled: true);
			renderedRevision = revision;
			animationStamp = renderer.AnimationStamp(project);
			deviceGeneration = device.Generation;
			invalidateFrame = false;
			if (flag)
			{
				canvas.Project = project;
				canvas.Width = project.Width;
				canvas.Height = project.Height;
				canvas.Frame = lastBitmap;
				canvas.InvalidateVisual();
				homePreview.Source = lastBitmap;
			}
		}
	}

	private void ApplyLockIdle()
	{
		string text;
		if (RuntimeState.Locked)
		{
			text = RuntimeState.Options.LockAction;
		}
		else
		{
			text = (EnvironmentPolicy.Idle() ? RuntimeState.Options.IdleAction : "Continuar");
		}
		RuntimeState.OutputOff = text == "Apagar";
		if (text == "Diseño alternativo" && lockedProject == null && File.Exists(RuntimeState.Options.AlternateProject))
		{
			lockedProject = project;
			project = Store.Load(RuntimeState.Options.AlternateProject);
			invalidateFrame = true;
		}
		else if (text != "Diseño alternativo" && lockedProject != null)
		{
			project = lockedProject;
			lockedProject = null;
			invalidateFrame = true;
		}
		device.Notify();
	}

	private void SessionSwitch(object sender, SessionSwitchEventArgs e)
	{
		Dispatcher.BeginInvoke((Action)(() =>
		{
			if (e.Reason == SessionSwitchReason.SessionLock)
			{
				RuntimeState.Locked = true;
			}
			if (e.Reason == SessionSwitchReason.SessionUnlock)
			{
				RuntimeState.Locked = false;
			}
			ApplyLockIdle();
		}));
	}

	private FrameworkElement AdvancedSettings()
	{
		StackPanel stackPanel = new StackPanel
		{
			Margin = new Thickness(24.0),
			MaxWidth = 720.0,
			HorizontalAlignment = System.Windows.HorizontalAlignment.Left
		};
		PerformanceOptions o = RuntimeState.Options;
		stackPanel.Children.Add(Label("Rendimiento y autonomía", 23.0));
		stackPanel.Children.Add(Label("Las lecturas se comparten. LHM actualiza por dispositivo: se agrupan las peticiones y se publica cada sensor con su intervalo. Los FPS ETW miden presentaciones de la aplicación, no fotogramas generados ni necesariamente mostrados.", 12.0, muted));
		Choice(stackPanel, "Perfil", new string[4] { "Ahorro de recursos", "Equilibrado", "Máxima fluidez", "Personalizado" }, o.Profile, (string v) =>
		{
			o.Profile = v;
		});
		string[] array = o.Intervals.Keys.ToArray();
		foreach (string text in array)
		{
			string category = text;
			StackPanel p = stackPanel;
			SettingNumber(p, "Intervalo " + text switch
			{
				"Temperature" => "temperatura", 
				"Load" => "carga", 
				"Clock" => "frecuencia", 
				"Power" => "consumo", 
				"Voltage" => "voltaje", 
				"Fan" => "ventiladores", 
				"Memory" => "RAM / VRAM", 
				"MemoryTemperature" => "temperatura VRAM", 
				"Network" => "red", 
				"StorageTemperature" => "temperatura SSD", 
				"Disk" => "espacio de disco", 
				_ => text, 
			} + " (ms)", o.Intervals[text], 250, 300000, (int v) =>
			{
				o.Intervals[category] = v;
			});
		}
		stackPanel.Children.Add(Label("Intervalo individual: identificador=milisegundos, uno por línea", 11.0, muted));
		Field(stackPanel, "Excepciones por sensor", string.Join(";", o.Individual.Select((KeyValuePair<string, int> x) => x.Key + "=" + x.Value)), (string text3) =>
		{
			Dictionary<string, int> dictionary = new Dictionary<string, int>();
			string[] array2 = text3.Split(';', StringSplitOptions.RemoveEmptyEntries);
			foreach (string text4 in array2)
			{
				int num2 = text4.LastIndexOf('=');
				if (num2 < 1 || !int.TryParse(text4.Substring(num2 + 1), out var result) || result < 250 || result > 300000)
				{
					throw new ArgumentException("Usa identificador=intervalo, entre 250 y 300000 ms.");
				}
				dictionary[text4.Substring(0, num2)] = result;
			}
			o.Individual = dictionary;
			SavePerformance();
		});
		SettingNumber(stackPanel, "Máximo FPS de animación (más FPS aumenta CPU)", o.AnimationFps, 1, 60, (int v) =>
		{
			o.AnimationFps = v;
		});
		SettingNumber(stackPanel, "Máximo de renderizados por segundo", o.RenderHz, 1, 60, (int v) =>
		{
			o.RenderHz = v;
		});
		SettingNumber(stackPanel, "Máximo de envíos USB por segundo (no garantiza esa velocidad)", o.SendHz, 1, 30, (int v) =>
		{
			o.SendHz = v;
		});
		SettingNumber(stackPanel, "Suavizado visual en ms (0 = desactivado; lecturas originales intactas)", o.SmoothMs, 0, 5000, (int v) =>
		{
			o.SmoothMs = v;
		});
		Choice(stackPanel, "Prioridad del proceso (High = alta)", new string[5] { "Idle", "BelowNormal", "Normal", "AboveNormal", "High" }, o.Priority, (string v) =>
		{
			o.Priority = v;
		});
		Option(stackPanel, "EcoQoS (opcional; no fuerza afinidades)", o.Eco, (bool v) =>
		{
			o.Eco = v;
		});
		Option(stackPanel, "Renderizado por software (requiere reiniciar)", o.SoftwareRender, (bool v) =>
		{
			o.SoftwareRender = v;
		});
		stackPanel.Children.Add(Label("Atajos del editor", 18.0));
		foreach (string key2 in KeyboardCommands.Defaults.Keys)
		{
			string name = key2;
			Field(stackPanel, name, o.Shortcuts.GetValueOrDefault(name, KeyboardCommands.Defaults[name]), (string value) =>
			{
				Dictionary<string, string> shortcuts = new Dictionary<string, string>(o.Shortcuts) { [name] = value };
				KeyboardCommands.Validate(shortcuts);
				o.Shortcuts = shortcuts;
				SavePerformance();
			});
		}
		stackPanel.Children.Add(Label("Gaming", 18.0));
		Option(stackPanel, "Detectar pantalla completa", o.AutoGaming, (bool v) =>
		{
			o.AutoGaming = v;
		});
		Option(stackPanel, "Gaming manual", o.ManualGaming, (bool v) =>
		{
			o.ManualGaming = v;
		});
		SettingNumber(stackPanel, "FPS máximos en gaming", o.GamingFps, 1, 30, (int v) =>
		{
			o.GamingFps = v;
		});
		Field(stackPanel, "Procesos excluidos, separados por comas", o.Exclusions, (string v) =>
		{
			o.Exclusions = v;
			SavePerformance();
		});
		Field(stackPanel, "Procesos que activan gaming, separados por comas", o.GamingApps, (string v) =>
		{
			o.GamingApps = v;
			SavePerformance();
		});
		Option(stackPanel, "Permitir captura ETW solo cuando un diseño utilice FPS/frametime", o.CaptureFps, (bool v) =>
		{
			o.CaptureFps = v;
		});
		stackPanel.Children.Add(Label("Inicio de Windows", 18.0));
		stackPanel.Children.Add(Label(Startup.State(), 11.0, muted));
		stackPanel.Children.Add(Button("Reparar configuración de inicio", () =>
		{
			Startup.RegisterElevated(prefs.AutoStart);
			ShowPage("Rendimiento");
		}));
		Option(stackPanel, "Iniciar con Windows", prefs.AutoStart, (bool v) =>
		{
			if (o.ElevatedStartup)
			{
				Startup.RegisterElevated(v);
			}
			else
			{
				Startup.Register(v);
			}
			prefs.AutoStart = v;
			SavePreferences();
		});
		Option(stackPanel, "Inicio elevado para CPU/ETW (tarea oficial; UAC solo al configurarla)", o.ElevatedStartup, (bool v) =>
		{
			if (prefs.AutoStart)
			{
				if (v)
				{
					Startup.RegisterElevated(enable: true);
				}
				else
				{
					Startup.RegisterElevated(enable: false);
					Startup.Register(enabled: true);
				}
			}
			o.ElevatedStartup = v;
		});
		Option(stackPanel, "Iniciar oculto en la bandeja", o.StartHidden, (bool v) =>
		{
			o.StartHidden = v;
		});
		Option(stackPanel, "Aplicar último diseño al iniciar", o.RestoreDesign, (bool v) =>
		{
			o.RestoreDesign = v;
		});
		Option(stackPanel, "Conectar automáticamente", o.AutoConnect, (bool v) =>
		{
			o.AutoConnect = v;
		});
		SettingNumber(stackPanel, "Retraso de inicio (segundos)", o.StartupDelay, 0, 300, (int v) =>
		{
			o.StartupDelay = v;
		});
		stackPanel.Children.Add(Label("Bloqueo e inactividad", 18.0));
		Choice(stackPanel, "Al bloquear Windows", new string[3] { "Continuar", "Apagar", "Diseño alternativo" }, o.LockAction, (string v) =>
		{
			o.LockAction = v;
		});
		Choice(stackPanel, "En reposo", new string[3] { "Continuar", "Apagar", "Diseño alternativo" }, o.IdleAction, (string v) =>
		{
			o.IdleAction = v;
		});
		SettingNumber(stackPanel, "Inactividad (segundos)", o.IdleSeconds, 30, 36000, (int v) =>
		{
			o.IdleSeconds = v;
		});
		stackPanel.Children.Add(Button("Elegir diseño alternativo…", () =>
		{
			Microsoft.Win32.OpenFileDialog openFileDialog = new Microsoft.Win32.OpenFileDialog
			{
				InitialDirectory = Store.Projects,
				Filter = "Diseño JSON|*.json"
			};
			if (openFileDialog.ShowDialog() == true)
			{
				o.AlternateProject = openFileDialog.FileName;
				SavePerformance();
			}
		}));
		stackPanel.Children.Add(Label(Startup.Elevated ? "Acceso elevado a sensores CPU y ETW activo" : "La CPU y ETW pueden necesitar elevación. No se relajan los permisos del controlador.", 12.0, muted));
		stackPanel.Children.Add(Button("Reiniciar NOVA con acceso elevado", () =>
		{
			SaveRecovery();
			Startup.Elevate();
			closing = true;
			Close();
		}));
		stackPanel.Children.Add(Button("Instalar / actualizar controlador CPU firmado…", Startup.InstallCpu));
		return new ScrollViewer
		{
			Content = stackPanel,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto
		};
	}

	private void SettingNumber(StackPanel p, string text, int value, int min, int max, Action<int> set)
	{
		Field(p, text, value.ToString(), (string s) =>
		{
			if (!int.TryParse(s, out var result) || result < min || result > max)
			{
				throw new ArgumentException($"Intervalo permitido: {min}–{max}.");
			}
			set(result);
			SavePerformance();
		});
	}

	private void Option(StackPanel p, string text, bool value, Action<bool> set)
	{
		System.Windows.Controls.CheckBox c = new System.Windows.Controls.CheckBox
		{
			Content = text,
			IsChecked = value
		};
		c.Click += (object s, RoutedEventArgs e) =>
		{
			Safe(() =>
			{
				set(c.IsChecked == true);
				SavePerformance();
			});
		};
		p.Children.Add(c);
	}

	private void Choice(StackPanel p, string text, string[] options, string value, Action<string> set)
	{
		p.Children.Add(Label(text, 11.0, muted));
		System.Windows.Controls.ComboBox combo = new System.Windows.Controls.ComboBox
		{
			ItemsSource = options,
			SelectedItem = value
		};
		combo.SelectionChanged += (object s, SelectionChangedEventArgs e) =>
		{
			set((string)combo.SelectedItem);
			SavePerformance();
		};
		p.Children.Add(combo);
	}

	private FrameworkElement Diagnostics()
	{
		diagnosticMeter?.Dispose();
		diagnosticMeter = new ProcessMeter(gpu: true);
		diagnosticText = new TextBlock
		{
			FontFamily = new System.Windows.Media.FontFamily("Consolas"),
			Foreground = ink,
			TextWrapping = TextWrapping.Wrap,
			Margin = new Thickness(24.0)
		};
		UpdateDiagnostics();
		return new ScrollViewer
		{
			Content = diagnosticText
		};
	}

	private void UpdateDiagnostics()
	{
		if (diagnosticMeter != null && diagnosticText != null)
		{
			Sample sample = diagnosticMeter.Read();
			cpuTotal += sample.Cpu;
			cpuPeak = Math.Max(cpuPeak, sample.Cpu);
			diagSamples++;
			Metrics metrics = RuntimeState.Metrics;
			double num = Math.Max(0.001, (DateTime.UtcNow - diagTime).TotalSeconds);
			double value = (double)(metrics.SensorBatches - prevQueries) / num;
			double value2 = (double)(metrics.Rendered - prevRendered) / num;
			double value3 = (double)(metrics.Sent - prevSent) / num;
			prevQueries = metrics.SensorBatches;
			prevRendered = metrics.Rendered;
			prevSent = metrics.Sent;
			diagTime = DateTime.UtcNow;
			TimeSpan up = uptime.Elapsed;
			string upText = up.TotalDays >= 1.0 ? $"{(int)up.TotalDays}d {up:hh\\:mm\\:ss}" : $"{up:hh\\:mm\\:ss}";
			diagnosticText.Text = $"DIAGNÓSTICO · {upText}\n\nCPU actual {sample.Cpu:F3}% · media {cpuTotal / (double)diagSamples:F3}% · pico {cpuPeak:F3}%\nRAM {sample.RamMiB:F1} MiB · privada {sample.PrivateMiB:F1} MiB\nGPU máximo motor: {sample.GpuMaxEnginePercent?.ToString("F2") ?? "N/D"}% · VRAM proceso: {sample.VramMiB?.ToString("F2") ?? "N/D"} MiB\nHilos: {sample.Threads} · GC: {sample.GC0}/{sample.GC1}/{sample.GC2}\n\nSensores activos {metrics.ActiveSensors} · dispositivos consultados {metrics.ActiveHardware}\nConsultas {metrics.SensorBatches}, publicaciones {metrics.SensorPublications}\nRitmo {value:F2} consultas/s · {value2:F2} renders/s · {value3:F2} envíos/s\nÚltima consulta {metrics.SensorMs:F2} ms · render {metrics.RenderMs:F2} ms\nCodificación {metrics.EncodeMs:F2} ms · envío {metrics.SendMs:F2} ms\nGenerados {metrics.Rendered} · enviados {metrics.Sent}\nOmitidos sin necesidad {metrics.RenderSkipped} · idénticos {metrics.SameFrames}\nObsoletos descartados {metrics.Dropped} · errores USB {metrics.UsbErrors}\nUSB {metrics.UsbBytes:N0} bytes\n\n{metrics.SensorState}\n{metrics.DeviceState}\n{metrics.FpsState}\n\nGaming: {RuntimeState.Gaming} · primer plano: {RuntimeState.ForegroundName}\nLas métricas GPU usan contadores Windows; N/D indica ausencia de un contador válido.";
		}
	}

	private void ConfigureTray()
	{
		trayMenu?.Dispose();
		if (tray.ContextMenuStrip != null)
		{
			tray.ContextMenuStrip.Dispose();
		}
		trayMenu = new ContextMenuStrip();
		Item("Abrir NOVA", Restore);
		ToolStripMenuItem designs = new ToolStripMenuItem("Diseño");
		designs.DropDownOpening += (object? s, EventArgs e) =>
		{
			designs.DropDownItems.Clear();
			string[] files = Directory.GetFiles(Store.Projects, "*.json");
			foreach (string text2 in files)
			{
				try
				{
					string file = text2;
					string name = Store.Load(file).Name;
					designs.DropDownItems.Add(name, null, (object? obj, EventArgs e3) =>
					{
						Dispatcher.Invoke(() =>
						{
							Safe(() =>
							{
								SaveRecovery();
								project = Store.Load(file);
								current = file;
								history.Clear();
								selection.Clear();
								dirty = true;
								if (IsVisible)
								{
									ShowPage(page);
								}
								else
								{
									Render();
								}
							});
						});
					});
				}
				catch (Exception e2)
				{
					Store.Log(e2);
				}
			}
		};
		trayMenu.Items.Add(designs);
		ToolStripMenuItem toolStripMenuItem = new ToolStripMenuItem("Perfil");
		string[] array = new string[4] { "Ahorro de recursos", "Equilibrado", "Máxima fluidez", "Personalizado" };
		foreach (string text in array)
		{
			string n = text;
			toolStripMenuItem.DropDownItems.Add(n, null, (object? s, EventArgs e) =>
			{
				Dispatcher.Invoke(() =>
				{
					RuntimeState.Options.Profile = n;
					SavePerformance();
				});
			});
		}
		trayMenu.Items.Add(toolStripMenuItem);
		Item("Activar / desactivar gaming", () =>
		{
			RuntimeState.Options.ManualGaming = !RuntimeState.Options.ManualGaming;
			SavePerformance();
		});
		Item("Pausar / continuar pantalla", () =>
		{
			RuntimeState.Options.Paused = !RuntimeState.Options.Paused;
			SavePerformance();
		});
		Item("Apagar / encender pantalla", () =>
		{
			RuntimeState.Options.ScreenOff = !RuntimeState.Options.ScreenOff;
			SavePerformance();
		});
		Item("Reconectar", device.Reconnect);
		Item("Configuración", () =>
		{
			Restore();
			ShowPage("Configuración");
		});
		Item("Salir", () =>
		{
			closing = true;
			Close();
		});
		tray.ContextMenuStrip = trayMenu;
		void Item(string label, Action action)
		{
			trayMenu.Items.Add(label, null, (object? s, EventArgs e) =>
			{
				Dispatcher.Invoke(() =>
				{
					Safe(action);
				});
			});
		}
	}

	public MainWindow()
	{
		Title = "NOVA Studio";
		Icon = BitmapFrame.Create(new Uri(Path.Combine(AppContext.BaseDirectory, "nova.ico")));
		Width = Math.Min(1360.0, SystemParameters.WorkArea.Width - 24.0);
		Height = Math.Min(900.0, SystemParameters.WorkArea.Height - 24.0);
		MinWidth = 760.0;
		MinHeight = 420.0;
		WindowStartupLocation = WindowStartupLocation.CenterScreen;
		FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
		FontSize = 12.0;
		prefs = Configuration.Preferences();
		if (RuntimeState.Testing)
		{
			prefs.Simulation = !RuntimeState.PhysicalTest;
		}
		if (LaunchPolicy.IsStartup(Environment.GetCommandLineArgs()) && !RuntimeState.Options.AutoConnect)
		{
			prefs.Simulation = true;
		}
		try
		{
			string text = Path.Combine(Store.Root, "autosave.json");
			if (File.Exists(text) && RuntimeState.Options.RestoreDesign)
			{
				try
				{
					project = Store.Load(text);
				}
				catch
				{
					if (!File.Exists(text + ".bak"))
					{
						throw;
					}
					project = Store.Load(text + ".bak");
				}
			}
		}
		catch (Exception e)
		{
			Store.Log(e);
		}
		device = new Device(prefs);
		SystemEvents.PowerModeChanged += PowerChanged;
		sensors.Interval = prefs.SensorMs;
		sensors.Start(prefs.Motherboard);
		CreateTemplates();
		SetPalette();
		BuildShell();
		ShowPage("Editor");
		canvas.AllowDrop = true;
		canvas.Drop += (object s, System.Windows.DragEventArgs e2) =>
		{
			Safe(() =>
			{
				if (e2.Data.GetData("NOVA-kind") is string kind)
				{
					System.Windows.Point position = e2.GetPosition(canvas);
					Add(kind);
					foreach (Layer item in Selected())
					{
						item.X = Math.Round(position.X);
						item.Y = Math.Round(position.Y);
					}
					Render();
					Properties();
				}
			});
		};
		canvas.BeginEdit = () =>
		{
			history.Push(project);
		};
		canvas.Changed = () =>
		{
			dirty = true;
			Render();
		};
		canvas.SelectionChanged = () =>
		{
			UpdateLayers();
			Properties();
		};
		PreviewKeyDown += Keys;
		Closing += OnClosing;
		System.Windows.Application.Current.SessionEnding += (object s, SessionEndingCancelEventArgs e3) =>
		{
			closing = true;
			try
			{
				SaveRecovery();
				SavePreferences();
			}
			catch (Exception e2)
			{
				Store.Log(e2);
			}
		};
		StateChanged += (object? s, EventArgs e2) =>
		{
			if (WindowState == WindowState.Minimized && prefs.ToTray)
			{
				Hide();
				tray.Visible = true;
			}
		};
		tray.Icon = new Icon(Path.Combine(AppContext.BaseDirectory, "nova.ico"));
		tray.Text = "NOVA Studio";
		tray.DoubleClick += (object? s, EventArgs e2) =>
		{
			Dispatcher.Invoke(Restore);
		};
		tray.Visible = true;
		timer.Interval = TimeSpan.FromMilliseconds(100L);
		InitPerformance();
		timer.Tick += OptimizedTick;
		timer.Start();
		Render();
	}

	private void SetPalette()
	{
		bg = Renderer.Brush(prefs.Light ? "#eef0f2" : "#111418");
		panel = Renderer.Brush(prefs.Light ? "#ffffff" : "#1a1e24");
		ink = Renderer.Brush(prefs.Light ? "#202830" : "#e0e5eb");
		muted = Renderer.Brush(prefs.Light ? "#637181" : "#8e9aa8");
		Background = bg;
		Foreground = ink;
		Resources[typeof(System.Windows.Controls.Button)] = ButtonStyle();
		Resources[typeof(System.Windows.Controls.TextBox)] = BoxStyle();
		Resources[typeof(System.Windows.Controls.ComboBox)] = ComboStyle();
		Resources[typeof(System.Windows.Controls.CheckBox)] = new Style(typeof(System.Windows.Controls.CheckBox))
		{
			Setters = 
			{
				(SetterBase)new Setter(System.Windows.Controls.Control.ForegroundProperty, ink),
				(SetterBase)new Setter(FrameworkElement.MarginProperty, new Thickness(0.0, 5.0, 0.0, 5.0))
			}
		};
	}

	private Style ButtonStyle()
	{
		return new Style(typeof(System.Windows.Controls.Button))
		{
			Setters = 
			{
				(SetterBase)new Setter(System.Windows.Controls.Control.BackgroundProperty, panel),
				(SetterBase)new Setter(System.Windows.Controls.Control.ForegroundProperty, ink),
				(SetterBase)new Setter(System.Windows.Controls.Control.BorderBrushProperty, Renderer.Brush(prefs.Light ? "#d9dfe4" : "#333b46")),
				(SetterBase)new Setter(System.Windows.Controls.Control.BorderThicknessProperty, new Thickness(1.0)),
				(SetterBase)new Setter(System.Windows.Controls.Control.PaddingProperty, new Thickness(10.0, 6.0, 10.0, 6.0)),
				(SetterBase)new Setter(FrameworkElement.MarginProperty, new Thickness(3.0)),
				(SetterBase)new Setter(FrameworkElement.CursorProperty, System.Windows.Input.Cursors.Hand)
			}
		};
	}

	private Style BoxStyle()
	{
		return new Style(typeof(System.Windows.Controls.TextBox))
		{
			Setters = 
			{
				(SetterBase)new Setter(System.Windows.Controls.Control.BackgroundProperty, bg),
				(SetterBase)new Setter(System.Windows.Controls.Control.ForegroundProperty, ink),
				(SetterBase)new Setter(System.Windows.Controls.Control.BorderBrushProperty, Renderer.Brush("#4b5663")),
				(SetterBase)new Setter(System.Windows.Controls.Control.PaddingProperty, new Thickness(5.0)),
				(SetterBase)new Setter(FrameworkElement.MarginProperty, new Thickness(0.0, 3.0, 0.0, 6.0))
			}
		};
	}

	private Style ComboStyle()
	{
		return new Style(typeof(System.Windows.Controls.ComboBox))
		{
			Setters = 
			{
				(SetterBase)new Setter(System.Windows.Controls.Control.PaddingProperty, new Thickness(5.0)),
				(SetterBase)new Setter(FrameworkElement.MarginProperty, new Thickness(0.0, 3.0, 0.0, 6.0))
			}
		};
	}

	private System.Windows.Controls.Button Button(string text, Action action)
	{
		System.Windows.Controls.Button button = new System.Windows.Controls.Button();
		button.Content = text;
		System.Windows.Controls.Button button2 = button;
		button2.ToolTip = text switch
		{
			"↑" => (object)"Subir la selección una capa", 
			"↓" => "Bajar la selección una capa", 
			"Cortar" => "Cortar las capas desbloqueadas (Ctrl+X por defecto)", 
			"Duplicar" => "Crear una copia conservando los grupos (Ctrl+D por defecto)", 
			"Guardar" => "Guardar el proyecto editable en JSON (Ctrl+S por defecto)", 
			_ => text, 
		};
		button.Click += (object s, RoutedEventArgs e) =>
		{
			Safe(action);
		};
		return button;
	}

	private void Safe(Action a)
	{
		try
		{
			a();
		}
		catch (Exception ex)
		{
			Store.Log(ex);
			System.Windows.MessageBox.Show(this, ex.Message, "NOVA Studio", MessageBoxButton.OK, MessageBoxImage.Asterisk);
		}
	}

	private TextBlock Label(string text, double size = 12.0, System.Windows.Media.Brush? color = null)
	{
		return new TextBlock
		{
			Text = text,
			FontSize = size,
			Foreground = (color ?? ink),
			Margin = new Thickness(3.0, 5.0, 3.0, 5.0),
			TextWrapping = TextWrapping.Wrap
		};
	}

	private Border Box(UIElement content, Thickness? padding = null)
	{
		return new Border
		{
			Background = panel,
			Padding = (padding ?? new Thickness(12.0)),
			Child = content
		};
	}

	private static void Detach(FrameworkElement item)
	{
		if (item.Parent is System.Windows.Controls.Panel panel)
		{
			panel.Children.Remove(item);
		}
		else if (item.Parent is Decorator decorator)
		{
			decorator.Child = null;
		}
		else if (item.Parent is ContentControl contentControl)
		{
			contentControl.Content = null;
		}
	}

	private void BuildShell()
	{
		Detach(title);
		Detach(body);
		Detach(status);
		shell.Children.Clear();
		shell.ColumnDefinitions.Clear();
		shell.RowDefinitions.Clear();
		shell.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(164.0)
		});
		shell.ColumnDefinitions.Add(new ColumnDefinition());
		shell.RowDefinitions.Add(new RowDefinition
		{
			Height = new GridLength(64.0)
		});
		shell.RowDefinitions.Add(new RowDefinition());
		shell.RowDefinitions.Add(new RowDefinition
		{
			Height = new GridLength(28.0)
		});
		StackPanel stackPanel = new StackPanel
		{
			Margin = new Thickness(12.0, 15.0, 10.0, 0.0)
		};
		stackPanel.Children.Add(Label("NOVA", 23.0));
		stackPanel.Children.Add(Label("STUDIO", 9.0, muted));
		string[] array = new string[7] { "Inicio", "Editor", "Biblioteca", "Sensores", "Rendimiento", "Diagnóstico", "Configuración" };
		foreach (string text in array)
		{
			string name = text;
			System.Windows.Controls.Button button = Button(text, () =>
			{
				ShowPage(name);
			});
			button.HorizontalContentAlignment = System.Windows.HorizontalAlignment.Left;
			button.Margin = new Thickness(0.0, 8.0, 0.0, 0.0);
			stackPanel.Children.Add(button);
		}
		stackPanel.Children.Add(Label("320 × 480\nTURZX / USB", 11.0, muted));
		Border element = Box(stackPanel, new Thickness(0.0));
		Grid.SetRowSpan(element, 3);
		shell.Children.Add(element);
		DockPanel dockPanel = new DockPanel
		{
			Margin = new Thickness(20.0, 8.0, 14.0, 8.0)
		};
		StackPanel stackPanel2 = new StackPanel
		{
			Orientation = System.Windows.Controls.Orientation.Horizontal
		};
		stackPanel2.Children.Add(Button("Guardar", Save));
		stackPanel2.Children.Add(Button(prefs.Simulation ? "Conectar pantalla" : "Modo simulación", () =>
		{
			prefs.Simulation = !prefs.Simulation;
			SavePreferences();
			BuildShell();
		}));
		DockPanel.SetDock(stackPanel2, Dock.Right);
		dockPanel.Children.Add(stackPanel2);
		title.Text = project.Name;
		title.FontSize = 19.0;
		title.VerticalAlignment = VerticalAlignment.Center;
		dockPanel.Children.Add(title);
		Grid.SetColumn(dockPanel, 1);
		shell.Children.Add(dockPanel);
		Grid.SetColumn(body, 1);
		Grid.SetRow(body, 1);
		shell.Children.Add(body);
		status.Foreground = muted;
		status.FontSize = 11.0;
		status.Margin = new Thickness(15.0, 5.0, 5.0, 0.0);
		Grid.SetColumn(status, 1);
		Grid.SetRow(status, 2);
		shell.Children.Add(status);
		Content = shell;
	}

	private void ShowPage(string name)
	{
		if (page == "Diagnóstico" && name != "Diagnóstico")
		{
			diagnosticMeter?.Dispose();
			diagnosticMeter = null;
		}
		page = name;
		invalidateFrame = true;
		title.Text = project.Name + "  /  " + name;
		ContentControl contentControl = body;
		contentControl.Content = name switch
		{
			"Editor" => (object)Editor(), 
			"Inicio" => Home(), 
			"Biblioteca" => Library(), 
			"Sensores" => SensorPage(), 
			"Rendimiento" => AdvancedSettings(), 
			"Diagnóstico" => Diagnostics(), 
			_ => Settings(), 
		};
		body.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.88, 1.0, TimeSpan.FromMilliseconds(100L)));
		Render();
	}

	private FrameworkElement Editor()
	{
		Detach(layers);
		Detach(inspector);
		DockPanel dockPanel = new DockPanel();
		WrapPanel wrapPanel = new WrapPanel
		{
			Margin = new Thickness(10.0, 0.0, 10.0, 8.0)
		};
		wrapPanel.Children.Add(Button("Nuevo", () =>
		{
			history.Push(project);
			project = new Project();
			current = "";
			selection.Clear();
			dirty = true;
			ShowPage("Editor");
		}));
		wrapPanel.Children.Add(Button("Deshacer", Undo));
		wrapPanel.Children.Add(Button("Rehacer", Redo));
		wrapPanel.Children.Add(Button("Duplicar", Duplicate));
		wrapPanel.Children.Add(Button("Copiar", () =>
		{
			clipboard = Selected().Select(Store.Clone).ToList();
		}));
		wrapPanel.Children.Add(Button("Cortar", Cut));
		wrapPanel.Children.Add(Button("Pegar", Paste));
		wrapPanel.Children.Add(Button("Agrupar", Group));
		wrapPanel.Children.Add(Button("Desagrupar", Ungroup));
		System.Windows.Controls.ComboBox alignment = new System.Windows.Controls.ComboBox
		{
			ItemsSource = new string[7] { "Alinear…", "Izquierda", "Centro horizontal", "Derecha", "Arriba", "Centro vertical", "Abajo" },
			SelectedIndex = 0,
			Width = 130.0
		};
		alignment.SelectionChanged += (object s, SelectionChangedEventArgs e) =>
		{
			if (alignment.SelectedIndex > 0)
			{
				Safe(() =>
				{
					AlignTo((string)alignment.SelectedItem);
				});
				alignment.SelectedIndex = 0;
			}
		};
		wrapPanel.Children.Add(alignment);
		wrapPanel.Children.Add(Button("Fondo…", BackgroundImage));
		System.Windows.Controls.CheckBox grid = new System.Windows.Controls.CheckBox
		{
			Content = "Cuadrícula",
			IsChecked = canvas.Grid,
			Margin = new Thickness(10.0, 6.0, 5.0, 0.0)
		};
		grid.Click += (object s, RoutedEventArgs e) =>
		{
			canvas.Grid = grid.IsChecked == true;
			canvas.InvalidateVisual();
		};
		wrapPanel.Children.Add(grid);
		System.Windows.Controls.CheckBox snap = new System.Windows.Controls.CheckBox
		{
			Content = "Ajustar",
			IsChecked = canvas.Snap,
			Margin = new Thickness(5.0, 6.0, 5.0, 0.0)
		};
		snap.Click += (object s, RoutedEventArgs e) =>
		{
			canvas.Snap = snap.IsChecked == true;
		};
		wrapPanel.Children.Add(snap);
		System.Windows.Controls.ComboBox z = new System.Windows.Controls.ComboBox
		{
			ItemsSource = new string[6] { "50%", "75%", "100%", "125%", "150%", "200%" },
			SelectedItem = (zoom * 100.0).ToString("0", CultureInfo.InvariantCulture) + "%",
			Width = 76.0
		};
		z.SelectionChanged += (object s, SelectionChangedEventArgs e) =>
		{
			zoom = double.Parse(((string)z.SelectedItem).TrimEnd('%')) / 100.0;
			canvas.LayoutTransform = new ScaleTransform(zoom, zoom);
		};
		wrapPanel.Children.Add(z);
		DockPanel.SetDock(wrapPanel, Dock.Top);
		dockPanel.Children.Add(wrapPanel);
		Grid grid2 = new Grid();
		grid2.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(192.0)
		});
		grid2.ColumnDefinitions.Add(new ColumnDefinition());
		grid2.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(254.0)
		});
		DockPanel dockPanel2 = new DockPanel();
		WrapPanel wrapPanel2 = new WrapPanel();
		(string, string)[] array = new (string, string)[12]
		{
			("Texto", "Text"),
			("Sensor", "Sensor"),
			("Imagen / GIF", "Image"),
			("Rectángulo", "Rectangle"),
			("Elipse", "Ellipse"),
			("Línea", "Line"),
			("Icono", "Icon"),
			("Reloj", "Clock"),
			("Analógico", "Analog"),
			("Barra", "Bar"),
			("Circular", "Gauge"),
			("Histórico", "Chart")
		};
		for (int num = 0; num < array.Length; num++)
		{
			(string, string) tuple = array[num];
			string kind = tuple.Item2;
			System.Windows.Controls.Button tool = Button(tuple.Item1, () =>
			{
				Add(kind);
			});
			System.Windows.Point dragStart = default;
			tool.PreviewMouseLeftButtonDown += (object s, MouseButtonEventArgs e) =>
			{
				dragStart = e.GetPosition(tool);
			};
			tool.PreviewMouseMove += (object s, System.Windows.Input.MouseEventArgs e) =>
			{
				Vector vector = e.GetPosition(tool) - dragStart;
				if (e.LeftButton == MouseButtonState.Pressed && (Math.Abs(vector.X) >= SystemParameters.MinimumHorizontalDragDistance || Math.Abs(vector.Y) >= SystemParameters.MinimumVerticalDragDistance))
				{
					DragDrop.DoDragDrop(tool, new System.Windows.DataObject("NOVA-kind", kind), System.Windows.DragDropEffects.Copy);
					e.Handled = true;
				}
			};
			wrapPanel2.Children.Add(tool);
		}
		StackPanel stackPanel = new StackPanel();
		stackPanel.Children.Add(Label("ELEMENTOS", 10.0, muted));
		stackPanel.Children.Add(wrapPanel2);
		stackPanel.Children.Add(Label("CAPAS · arriba = frente", 10.0, muted));
		DockPanel.SetDock(stackPanel, Dock.Top);
		dockPanel2.Children.Add(stackPanel);
		WrapPanel wrapPanel3 = new WrapPanel();
		wrapPanel3.Children.Add(Button("↑", () =>
		{
			Reorder(1);
		}));
		wrapPanel3.Children.Add(Button("↓", () =>
		{
			Reorder(-1);
		}));
		wrapPanel3.Children.Add(Button("Ocultar", () =>
		{
			Edit(() =>
			{
				foreach (Layer item in Selected())
				{
					item.Visible = !item.Visible;
				}
			});
		}));
		wrapPanel3.Children.Add(Button("Bloquear", () =>
		{
			Edit(() =>
			{
				foreach (Layer item2 in Selected())
				{
					item2.Locked = !item2.Locked;
				}
			});
		}));
		wrapPanel3.Children.Add(Button("Eliminar", Delete));
		DockPanel.SetDock(wrapPanel3, Dock.Bottom);
		dockPanel2.Children.Add(wrapPanel3);
		layers.Background = this.panel;
		layers.Foreground = ink;
		layers.BorderThickness = new Thickness(0.0);
		layers.SelectionChanged -= LayerSelection;
		layers.SelectionChanged += LayerSelection;
		dockPanel2.Children.Add(layers);
		grid2.Children.Add(Box(dockPanel2, new Thickness(8.0)));
		canvas.Project = project;
		canvas.Selected = selection;
		canvas.Width = project.Width;
		canvas.Height = project.Height;
		canvas.LayoutTransform = new ScaleTransform(zoom, zoom);
		canvas.Margin = new Thickness(42.0);
		canvas.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
		canvas.VerticalAlignment = VerticalAlignment.Center;
		if (canvas.Parent is System.Windows.Controls.Panel panel)
		{
			panel.Children.Remove(canvas);
		}
		else if (canvas.Parent is Decorator decorator)
		{
			decorator.Child = null;
		}
		else if (canvas.Parent is ContentControl contentControl)
		{
			contentControl.Content = null;
		}
		ScrollViewer element = new ScrollViewer
		{
			Content = canvas,
			HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
			Background = bg
		};
		Grid.SetColumn(element, 1);
		grid2.Children.Add(element);
		ScrollViewer content = new ScrollViewer
		{
			Content = inspector,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto
		};
		Border element2 = Box(content, new Thickness(12.0));
		Grid.SetColumn(element2, 2);
		grid2.Children.Add(element2);
		dockPanel.Children.Add(grid2);
		UpdateLayers();
		Properties();
		return dockPanel;
	}

	private IEnumerable<Layer> Selected()
	{
		return project.Layers.Where((Layer l) => selection.Contains(l.Id));
	}

	private void LayerSelection(object s, SelectionChangedEventArgs e)
	{
		if (loading)
		{
			return;
		}
		selection.Clear();
		foreach (ListBoxItem selectedItem in layers.SelectedItems)
		{
			selection.Add((string)selectedItem.Tag);
		}
		canvas.Selected = selection;
		canvas.InvalidateVisual();
		Properties();
	}

	private void UpdateLayers()
	{
		loading = true;
		layers.Items.Clear();
		foreach (Layer item in project.Layers.AsEnumerable().Reverse())
		{
			ListBoxItem listBoxItem = new ListBoxItem
			{
				Content = (item.Locked ? "[B] " : "") + (item.Visible ? "" : "[O] ") + item.Name,
				Tag = item.Id,
				Padding = new Thickness(5.0, 6.0, 2.0, 6.0)
			};
			layers.Items.Add(listBoxItem);
			listBoxItem.IsSelected = selection.Contains(item.Id);
		}
		loading = false;
	}

	private void Edit(Action a)
	{
		Project p = Store.Clone(project);
		try
		{
			a();
			Store.Validate(project);
		}
		catch
		{
			project = p;
			Render();
			UpdateLayers();
			Properties();
			throw;
		}
		history.Push(p);
		dirty = true;
		Render();
		UpdateLayers();
		Properties();
	}

	private void Add(string kind)
	{
		string asset = "";
		if (kind == "Image")
		{
			Microsoft.Win32.OpenFileDialog openFileDialog = new Microsoft.Win32.OpenFileDialog
			{
				Filter = "Imágenes|*.png;*.jpg;*.jpeg;*.gif;*.bmp"
			};
			if (openFileDialog.ShowDialog() != true)
			{
				return;
			}
			asset = Store.AddAsset(openFileDialog.FileName);
		}
		if (project.Layers.Count >= 400)
		{
			throw new InvalidDataException("Máximo 400 capas.");
		}
		Edit(() =>
		{
			Layer layer = new Layer
			{
				Kind = kind,
				Name = kind,
				Asset = asset,
				X = 32.0,
				Y = 64.0,
				Width = ((kind == "Image") ? 220 : 160)
			};
			Layer layer2 = layer;
			bool flag;
			switch (kind)
			{
			case "Gauge":
			case "Analog":
			case "Chart":
			case "Image":
				flag = true;
				break;
			default:
				flag = false;
				break;
			}
			layer2.Height = (flag ? 120 : ((kind == "Bar") ? 12 : 40));
			Layer layer3 = layer;
			bool flag2;
			switch (kind)
			{
			case "Sensor":
			case "Gauge":
			case "Chart":
			case "Bar":
				flag2 = true;
				break;
			default:
				flag2 = false;
				break;
			}
			layer3.Sensor = (flag2 ? "cpu.load" : "");
			Layer layer4 = layer;
			string text = ((kind == "Clock") ? "HH:mm:ss" : ((kind == "Icon") ? "\ue950" : "Texto"));
			layer4.Text = text;
			layer.FontSize = ((kind == "Gauge") ? 22 : 24);
			layer.Stroke = ((!(kind == "Gauge")) ? 1 : 6);
			Layer layer5 = layer;
			project.Layers.Add(layer5);
			selection.Clear();
			selection.Add(layer5.Id);
		});
	}

	private void Delete()
	{
		Edit(() =>
		{
			project.Layers.RemoveAll((Layer l) => selection.Contains(l.Id) && !l.Locked);
			selection.Clear();
		});
	}

	private void Duplicate()
	{
		clipboard = Selected().Select(Store.Clone).ToList();
		Paste();
	}

	private void Cut()
	{
		clipboard = (from l in Selected()
			where !l.Locked
			select l).Select(Store.Clone).ToList();
		if (clipboard.Count > 0)
		{
			Delete();
		}
	}

	private void Paste()
	{
		if (clipboard.Count == 0)
		{
			return;
		}
		if (project.Layers.Count + clipboard.Count > 400)
		{
			throw new InvalidDataException("Máximo 400 capas.");
		}
		Edit(() =>
		{
			selection.Clear();
			foreach (Layer item in LayerCommands.Copies(clipboard, 8.0))
			{
				project.Layers.Add(item);
				selection.Add(item.Id);
			}
		});
	}

	private void Group()
	{
		Edit(() =>
		{
			string text = Guid.NewGuid().ToString("N");
			foreach (Layer item in from l in Selected()
				where !l.Locked
				select l)
			{
				item.Group = text;
			}
		});
	}

	private void Ungroup()
	{
		Edit(() =>
		{
			foreach (Layer item in from l in Selected()
				where !l.Locked
				select l)
			{
				item.Group = "";
			}
		});
	}

	private void Align()
	{
		AlignTo("Centro horizontal");
	}

	private void AlignTo(string mode)
	{
		Edit(() =>
		{
			foreach (Layer item in from l in Selected()
				where !l.Locked
				select l)
			{
				switch (mode)
				{
				case "Izquierda":
					item.X = 0.0;
					break;
				case "Centro horizontal":
					item.X = Math.Round(((double)project.Width - item.Width) / 2.0);
					break;
				case "Derecha":
					item.X = (double)project.Width - item.Width;
					break;
				case "Arriba":
					item.Y = 0.0;
					break;
				case "Centro vertical":
					item.Y = Math.Round(((double)project.Height - item.Height) / 2.0);
					break;
				case "Abajo":
					item.Y = (double)project.Height - item.Height;
					break;
				}
			}
		});
	}

	private void Reorder(int direction)
	{
		Edit(() =>
		{
			LayerCommands.Reorder(project, selection, direction);
		});
	}

	private void Undo()
	{
		project = history.Undo(project);
		selection.Clear();
		dirty = true;
		ShowPage("Editor");
	}

	private void Redo()
	{
		project = history.Redo(project);
		selection.Clear();
		dirty = true;
		ShowPage("Editor");
	}

	private void BackgroundImage()
	{
		Microsoft.Win32.OpenFileDialog f = new Microsoft.Win32.OpenFileDialog
		{
			Filter = "Fondos|*.png;*.jpg;*.jpeg;*.gif;*.bmp"
		};
		if (f.ShowDialog() == true)
		{
			Edit(() =>
			{
				project.BackgroundAsset = Store.AddAsset(f.FileName);
			});
		}
	}

	private void Properties()
	{
		inspector.Children.Clear();
		Layer[] array = Selected().ToArray();
		inspector.Children.Add(Label((array.Length == 1) ? "PROPIEDADES" : (array.Length + " ELEMENTOS"), 10.0, muted));
		if (array.Length != 1)
		{
			Field(inspector, "Nombre del proyecto", project.Name, (string v) =>
			{
				Edit(() =>
				{
					project.Name = v;
				});
			});
			Field(inspector, "Color de fondo", project.Background, (string v) =>
			{
				Edit(() =>
				{
					project.Background = v;
				});
			});
			inspector.Children.Add(Button("Quitar imagen de fondo", () =>
			{
				Edit(() =>
				{
					project.BackgroundAsset = "";
				});
			}));
			inspector.Children.Add(Label("Selecciona una capa para editarla. Mayús permite seleccionar varias. Arrastra el tirador inferior para cambiar el tamaño y el superior para girar.", 11.0, muted));
			return;
		}
		Layer l = array[0];
		if (l.Locked)
		{
			inspector.Children.Add(Label("Capa bloqueada", 13.0, muted));
			inspector.Children.Add(Button("Desbloquear", () =>
			{
				Edit(() =>
				{
					l.Locked = false;
				});
			}));
			return;
		}
		Field(inspector, "Nombre", l.Name, (string v) =>
		{
			Edit(() =>
			{
				l.Name = v;
			});
		});
		Num(inspector, "X", l.X, (double v) =>
		{
			l.X = v;
		});
		Num(inspector, "Y", l.Y, (double v) =>
		{
			l.Y = v;
		});
		Num(inspector, "Anchura", l.Width, (double v) =>
		{
			l.Width = Math.Clamp(v, 1.0, 4096.0);
		});
		Num(inspector, "Altura", l.Height, (double v) =>
		{
			l.Height = Math.Clamp(v, 1.0, 4096.0);
		});
		Num(inspector, "Rotación (°)", l.Rotation, (double v) =>
		{
			l.Rotation = v;
		});
		Num(inspector, "Opacidad (0–1)", l.Opacity, (double v) =>
		{
			l.Opacity = Math.Clamp(v, 0.0, 1.0);
		});
		bool flag;
		switch (l.Kind)
		{
		case "Text":
		case "Clock":
		case "Icon":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		if (flag)
		{
			Field(inspector, (l.Kind == "Clock") ? "Formato de fecha/hora" : "Contenido", l.Text, (string v) =>
			{
				Edit(() =>
				{
					l.Text = v;
				});
			});
		}
		switch (l.Kind)
		{
		case "Sensor":
		case "Bar":
		case "Gauge":
		case "Chart":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		if (flag)
		{
			inspector.Children.Add(Label("SENSOR", 10.0, muted));
			List<SensorOption> list = sensors.Snapshot.Select((Reading reading) => new SensorOption(reading.Id, reading.Device + " / " + reading.Name + " · " + reading.Unit)).ToList();
			if (list.All((SensorOption sensorOption) => sensorOption.Id != l.Sensor))
			{
				list.Insert(0, new SensorOption(l.Sensor, l.Sensor + " · no disponible"));
			}
			System.Windows.Controls.ComboBox cb = new System.Windows.Controls.ComboBox
			{
				ItemsSource = list,
				DisplayMemberPath = "Name",
				SelectedValuePath = "Id",
				SelectedValue = l.Sensor,
				MaxDropDownHeight = 320.0
			};
			cb.SelectionChanged += (object s, SelectionChangedEventArgs e) =>
			{
				object selectedValue = cb.SelectedValue;
				string id = selectedValue as string;
				if (id != null)
				{
					Edit(() =>
					{
						l.Sensor = id;
						Reading reading = sensors.Get(id);
						l.Unit = reading?.Unit ?? "";
					});
				}
			};
			inspector.Children.Add(cb);
			Field(inspector, "Identificador", l.Sensor, (string v) =>
			{
				Edit(() =>
				{
					l.Sensor = v;
				});
			});
			Field(inspector, "Formato numérico", l.Format, (string v) =>
			{
				Edit(() =>
				{
					l.Format = v;
				});
			});
			Field(inspector, "Unidad", l.Unit, (string v) =>
			{
				Edit(() =>
				{
					l.Unit = v;
				});
			});
			Num(inspector, "Máximo del indicador", l.Maximum, (double v) =>
			{
				l.Maximum = Math.Max(0.001, v);
			});
			inspector.Children.Add(Label("COLORES POR VALOR", 10.0, muted));
			Rule[] array2 = l.Rules.ToArray();
			foreach (Rule rule in array2)
			{
				Rule r = rule;
				Num(inspector, "A partir de", r.Above, (double v) =>
				{
					r.Above = v;
				});
				ColorField(inspector, "Color del límite", r.Color, (string v) =>
				{
					r.Color = v;
				});
				inspector.Children.Add(Button("Quitar regla", () =>
				{
					Edit(() =>
					{
						l.Rules.Remove(r);
					});
				}));
			}
			inspector.Children.Add(Button("Añadir límite", () =>
			{
				Edit(() =>
				{
					l.Rules.Add(new Rule
					{
						Above = 75.0
					});
				});
			}));
		}
		ColorField(inspector, "Color / borde", l.Color, (string v) =>
		{
			l.Color = v;
		});
		switch (l.Kind)
		{
		case "Rectangle":
		case "Ellipse":
		case "Bar":
		case "Gauge":
		case "Chart":
		case "Analog":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		if (flag)
		{
			ColorField(inspector, "Relleno", l.Fill, (string v) =>
			{
				l.Fill = v;
			});
		}
		switch (l.Kind)
		{
		case "Text":
		case "Clock":
		case "Icon":
		case "Sensor":
		case "Gauge":
			flag = true;
			break;
		default:
			flag = false;
			break;
		}
		if (flag)
		{
			Field(inspector, "Tipografía", l.Font, (string v) =>
			{
				Edit(() =>
				{
					l.Font = v;
				});
			});
			Num(inspector, "Tamaño de texto", l.FontSize, (double v) =>
			{
				l.FontSize = Math.Clamp(v, 1.0, 512.0);
			});
			System.Windows.Controls.ComboBox align = new System.Windows.Controls.ComboBox
			{
				ItemsSource = new string[3] { "Left", "Center", "Right" },
				SelectedItem = l.Align
			};
			align.SelectionChanged += (object s, SelectionChangedEventArgs e) =>
			{
				Edit(() =>
				{
					l.Align = (string)align.SelectedItem;
				});
			};
			inspector.Children.Add(Label("Alineación"));
			inspector.Children.Add(align);
		}
		Num(inspector, "Grosor del borde", l.Stroke, (double v) =>
		{
			l.Stroke = Math.Clamp(v, 0.0, 100.0);
		});
		Num(inspector, "Radio de esquina", l.Radius, (double v) =>
		{
			l.Radius = Math.Clamp(v, 0.0, 4096.0);
		});
		Num(inspector, "Desplazamiento de sombra", l.Shadow, (double v) =>
		{
			l.Shadow = Math.Clamp(v, 0.0, 40.0);
		});
		if (!(l.Kind == "Image"))
		{
			return;
		}
		inspector.Children.Add(Button("Sustituir imagen…", () =>
		{
			Microsoft.Win32.OpenFileDialog f = new Microsoft.Win32.OpenFileDialog
			{
				Filter = "Imágenes|*.png;*.jpg;*.jpeg;*.gif;*.bmp"
			};
			if (f.ShowDialog() == true)
			{
				Edit(() =>
				{
					l.Asset = Store.AddAsset(f.FileName);
				});
			}
		}));
	}

	private void ColorField(StackPanel p, string text, string value, Action<string> set)
	{
		Field(p, text, value, (string v) =>
		{
			Edit(() =>
			{
				set(v);
			});
		});
		p.Children.Add(Button("Elegir color…", () =>
		{
			ColorDialog dialog = new ColorDialog
			{
				FullOpen = true
			};
			try
			{
				try
				{
					dialog.Color = ColorTranslator.FromHtml(value);
				}
				catch (Exception e)
				{
					Store.Log(e);
				}
				if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
				{
					Edit(() =>
					{
						set("#" + dialog.Color.R.ToString("X2") + dialog.Color.G.ToString("X2") + dialog.Color.B.ToString("X2"));
					});
				}
			}
			finally
			{
				if (dialog != null)
				{
					((IDisposable)dialog).Dispose();
				}
			}
		}));
	}

	private void Field(StackPanel p, string label, string value, Action<string> apply)
	{
		p.Children.Add(Label(label, 11.0, muted));
		System.Windows.Controls.TextBox t = new System.Windows.Controls.TextBox
		{
			Text = value
		};
		string old = value;
		t.LostKeyboardFocus += (object s, KeyboardFocusChangedEventArgs e) =>
		{
			if (t.Text != old)
			{
				string edited = t.Text;
				old = edited;
				Safe(() =>
				{
					apply(edited);
				});
			}
		};
		t.KeyDown += (object s, System.Windows.Input.KeyEventArgs e) =>
		{
			if (e.Key == Key.Return)
			{
				e.Handled = true;
				Keyboard.ClearFocus();
			}
		};
		p.Children.Add(t);
	}

	private void Num(StackPanel p, string label, double value, Action<double> apply)
	{
		Field(p, label, value.ToString("0.###", CultureInfo.InvariantCulture), (string s) =>
		{
			if (!double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || !double.IsFinite(v))
			{
				throw new FormatException("Introduce un número válido.");
			}
			Edit(() =>
			{
				apply(v);
			});
		});
	}

	private FrameworkElement Home()
	{
		Detach(homePreview);
		Detach(homeStats);
		Grid grid = new Grid
		{
			Margin = new Thickness(22.0),
			ColumnDefinitions = 
			{
				new ColumnDefinition
				{
					Width = new GridLength(380.0)
				},
				new ColumnDefinition()
			}
		};
		homePreview.Width = 320.0;
		homePreview.Height = 480.0;
		homePreview.Stretch = Stretch.Uniform;
		homePreview.VerticalAlignment = VerticalAlignment.Center;
		grid.Children.Add(homePreview);
		StackPanel stackPanel = new StackPanel
		{
			Margin = new Thickness(25.0, 35.0, 10.0, 10.0)
		};
		stackPanel.Children.Add(Label(project.Name, 25.0));
		stackPanel.Children.Add(Label("Pantalla vertical · 320 × 480 píxeles", 13.0, muted));
		stackPanel.Children.Add(Label("La vista previa utiliza exactamente el mismo fotograma que se envía por USB. Los sensores sin lectura aparecen como N/D.", 13.0, muted));
		stackPanel.Children.Add(Button("Abrir editor", () =>
		{
			ShowPage("Editor");
		}));
		stackPanel.Children.Add(Button("Biblioteca de diseños", () =>
		{
			ShowPage("Biblioteca");
		}));
		stackPanel.Children.Add(Button("Ver sensores disponibles", () =>
		{
			ShowPage("Sensores");
		}));
		homeStats.Foreground = muted;
		homeStats.Margin = new Thickness(3.0, 12.0, 3.0, 8.0);
		stackPanel.Children.Add(homeStats);
		Grid.SetColumn(stackPanel, 1);
		grid.Children.Add(stackPanel);
		return grid;
	}

	private FrameworkElement Library()
	{
		DockPanel dockPanel = new DockPanel
		{
			Margin = new Thickness(18.0)
		};
		WrapPanel wrapPanel = new WrapPanel();
		wrapPanel.Children.Add(Button("Guardar diseño actual", Save));
		wrapPanel.Children.Add(Button("Importar proyecto…", Import));
		wrapPanel.Children.Add(Button("Exportar proyecto…", Export));
		wrapPanel.Children.Add(Button("Importar fondo…", BackgroundImage));
		DockPanel.SetDock(wrapPanel, Dock.Top);
		dockPanel.Children.Add(wrapPanel);
		WrapPanel wrapPanel2 = new WrapPanel();
		string[] files = Directory.GetFiles(Store.Projects, "*.json");
		foreach (string file in files)
		{
			try
			{
				Project p = Store.Load(file);
				StackPanel stackPanel = new StackPanel
				{
					Width = 180.0,
					Margin = new Thickness(8.0)
				};
				System.Windows.Controls.Image element = new System.Windows.Controls.Image
				{
					Source = renderer.Render(p, sensors),
					Width = 107.0,
					Height = 160.0,
					Stretch = Stretch.Uniform,
					Margin = new Thickness(0.0, 8.0, 0.0, 8.0)
				};
				stackPanel.Children.Add(element);
				stackPanel.Children.Add(Label(p.Name, 13.0));
				stackPanel.Children.Add(Button("Abrir", () =>
				{
					SaveRecovery();
					project = Store.Load(file);
					current = file;
					history.Clear();
					selection.Clear();
					dirty = true;
					ShowPage("Editor");
				}));
				stackPanel.Children.Add(Button("Duplicar", () =>
				{
					Project project = Store.Clone(p);
					project.Name += " copia";
					Store.Save(project, Path.Combine(Store.Projects, Guid.NewGuid().ToString() + ".json"));
					ShowPage("Biblioteca");
				}));
				stackPanel.Children.Add(Button("Eliminar", () =>
				{
					if (System.Windows.MessageBox.Show(this, "¿Eliminar «" + p.Name + "» de la biblioteca?", "Eliminar diseño", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
					{
						File.Delete(file);
						ShowPage("Biblioteca");
					}
				}));
				wrapPanel2.Children.Add(Box(stackPanel, new Thickness(4.0)));
			}
			catch (Exception e)
			{
				Store.Log(e);
			}
		}
		StackPanel stackPanel2 = new StackPanel();
		stackPanel2.Children.Add(Label("DISEÑOS", 10.0, muted));
		stackPanel2.Children.Add(wrapPanel2);
		stackPanel2.Children.Add(Label("FONDOS PERSONALES", 10.0, muted));
		WrapPanel wrapPanel3 = new WrapPanel();
		files = Directory.GetFiles(Store.Assets);
		foreach (string path in files)
		{
			string asset = Path.GetFileName(path);
			try
			{
				Project p2 = new Project
				{
					BackgroundAsset = asset
				};
				StackPanel stackPanel3 = new StackPanel
				{
					Width = 130.0,
					Margin = new Thickness(6.0)
				};
				stackPanel3.Children.Add(new System.Windows.Controls.Image
				{
					Source = renderer.Render(p2, sensors),
					Width = 80.0,
					Height = 120.0,
					Stretch = Stretch.Uniform
				});
				stackPanel3.Children.Add(Button("Usar fondo", () =>
				{
					Edit(() =>
					{
						project.BackgroundAsset = asset;
					});
					ShowPage("Editor");
				}));
				wrapPanel3.Children.Add(Box(stackPanel3, new Thickness(4.0)));
			}
			catch (Exception e2)
			{
				Store.Log(e2);
			}
		}
		stackPanel2.Children.Add(wrapPanel3);
		dockPanel.Children.Add(new ScrollViewer
		{
			Content = stackPanel2,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto
		});
		return dockPanel;
	}

	private FrameworkElement SensorPage()
	{
		DockPanel dockPanel = new DockPanel
		{
			Margin = new Thickness(20.0)
		};
		StackPanel stackPanel = new StackPanel
		{
			Children = 
			{
				(UIElement)Label("Sensores del equipo", 23.0),
				(UIElement)Label("Lecturas reales de LibreHardwareMonitor y Windows. N/D significa que no hay lectura disponible. El identificador permite vincular el sensor exacto en el editor.", 12.0, muted)
			}
		};
		sensorSearch = new System.Windows.Controls.TextBox
		{
			Text = ""
		};
		sensorSearch.TextChanged += (object s, TextChangedEventArgs e) =>
		{
			UpdateSensors();
		};
		stackPanel.Children.Add(sensorSearch);
		stackPanel.Children.Add(Button("Exportar listado JSON…", () =>
		{
			Microsoft.Win32.SaveFileDialog saveFileDialog = new Microsoft.Win32.SaveFileDialog
			{
				Filter = "JSON|*.json",
				FileName = "sensores.json"
			};
			if (saveFileDialog.ShowDialog() == true)
			{
				File.WriteAllText(saveFileDialog.FileName, Store.Serialize(sensors.Snapshot));
			}
		}));
		DockPanel.SetDock(stackPanel, Dock.Top);
		dockPanel.Children.Add(stackPanel);
		sensorGrid = new System.Windows.Controls.DataGrid
		{
			IsReadOnly = true,
			AutoGenerateColumns = true,
			Background = panel,
			Foreground = ink,
			RowBackground = panel,
			AlternatingRowBackground = bg,
			CanUserAddRows = false
		};
		ConfigureSensorGrid();
		dockPanel.Children.Add(sensorGrid);
		UpdateSensors();
		return dockPanel;
	}

	private FrameworkElement Settings()
	{
		StackPanel stackPanel = new StackPanel
		{
			MaxWidth = 660.0,
			HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
			Margin = new Thickness(24.0)
		};
		stackPanel.Children.Add(Label("Configuración", 23.0));
		Toggle(stackPanel, "Modo simulación (no envía datos al USB)", prefs.Simulation, (bool v) =>
		{
			prefs.Simulation = v;
		});
		Field(stackPanel, "Puerto serie: AUTO o COM3", prefs.Port, (string v) =>
		{
			prefs.Port = v.Trim().ToUpperInvariant();
			SavePreferences();
		});
		NumSetting(stackPanel, "Brillo (%)", prefs.Brightness, 0, 100, (int v) =>
		{
			prefs.Brightness = v;
		});
		NumSetting(stackPanel, "Lectura de sensores (ms)", prefs.SensorMs, 250, 10000, (int v) =>
		{
			prefs.SensorMs = v;
			sensors.Interval = v;
			string[] array = new string[5] { "Temperature", "Load", "Clock", "Power", "Network" };
			foreach (string key in array)
			{
				RuntimeState.Options.Intervals[key] = v;
			}
			SavePerformance();
		});
		NumSetting(stackPanel, "Renderizado y envío (ms)", prefs.FrameMs, 100, 10000, (int v) =>
		{
			prefs.FrameMs = v;
		});
		stackPanel.Children.Add(Label("Orientación"));
		System.Windows.Controls.ComboBox orient = new System.Windows.Controls.ComboBox
		{
			ItemsSource = new string[4] { "Vertical", "Vertical invertida", "Horizontal", "Horizontal invertida" },
			SelectedIndex = prefs.Orientation
		};
		orient.SelectionChanged += (object s, SelectionChangedEventArgs e) =>
		{
			prefs.Orientation = orient.SelectedIndex;
			Edit(() =>
			{
				bool flag = prefs.Orientation >= 2;
				project.Width = (flag ? 480 : 320);
				project.Height = (flag ? 320 : 480);
			});
			SavePreferences();
		};
		stackPanel.Children.Add(orient);
		Toggle(stackPanel, "Reconectar automáticamente", prefs.Reconnect, (bool v) =>
		{
			prefs.Reconnect = v;
		});
		Toggle(stackPanel, "Minimizar a la bandeja", prefs.ToTray, (bool v) =>
		{
			prefs.ToTray = v;
		});
		Toggle(stackPanel, "Sensores de placa y controladores (requiere reiniciar NOVA)", prefs.Motherboard, (bool v) =>
		{
			prefs.Motherboard = v;
		});
		Toggle(stackPanel, "Iniciar con Windows (usuario actual)", prefs.AutoStart, (bool v) =>
		{
			if (RuntimeState.Options.ElevatedStartup)
			{
				Startup.RegisterElevated(v);
			}
			else
			{
				Startup.Register(v);
			}
			prefs.AutoStart = v;
		});
		Toggle(stackPanel, "Interfaz clara", prefs.Light, (bool v) =>
		{
			prefs.Light = v;
			SavePreferences();
			SetPalette();
			BuildShell();
			ShowPage("Configuración");
		});
		stackPanel.Children.Add(Button("Limpiar avisos de la barra de estado", () =>
		{
			string result;
			while (SafeFiles.Notices.TryDequeue(out result))
			{
			}
		}));
		stackPanel.Children.Add(Button("Abrir registro de errores", () =>
		{
			Process.Start(new ProcessStartInfo(Path.Combine(Store.Root, "logs"))
			{
				UseShellExecute = true
			});
		}));
		stackPanel.Children.Add(Label("FPS y frametime usan ETW integrado cuando el diseño los solicita y Windows permite la captura. Miden presentaciones de la aplicación, no fotogramas mostrados ni generados. Los sensores sin lectura aparecen como N/D.", 12.0, muted));
		return new ScrollViewer
		{
			Content = stackPanel,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto
		};
	}

	private void Toggle(StackPanel p, string text, bool value, Action<bool> set)
	{
		System.Windows.Controls.CheckBox c = new System.Windows.Controls.CheckBox
		{
			Content = text,
			IsChecked = value
		};
		c.Click += (object s, RoutedEventArgs e) =>
		{
			Safe(() =>
			{
				set(c.IsChecked == true);
				SavePreferences();
			});
		};
		p.Children.Add(c);
	}

	private void NumSetting(StackPanel p, string text, int value, int min, int max, Action<int> set)
	{
		Field(p, text, value.ToString(), (string s) =>
		{
			if (!int.TryParse(s, out var result) || result < min || result > max)
			{
				throw new ArgumentException($"El valor debe estar entre {min} y {max}.");
			}
			set(result);
			SavePreferences();
		});
	}

	private void SavePreferences()
	{
		Configuration.Normalize(prefs);
		device.Notify();
		Store.Atomic(Path.Combine(Store.Root, "settings.json"), Store.Serialize(prefs));
	}

	private void Save()
	{
		Microsoft.Win32.SaveFileDialog saveFileDialog = new Microsoft.Win32.SaveFileDialog
		{
			InitialDirectory = Store.Projects,
			Filter = "Diseño NOVA|*.json",
			FileName = (string.IsNullOrEmpty(current) ? (project.Name + ".json") : Path.GetFileName(current))
		};
		if (saveFileDialog.ShowDialog() == true)
		{
			Store.Save(project, saveFileDialog.FileName);
			current = saveFileDialog.FileName;
			SaveRecovery();
			dirty = false;
		}
	}

	private void Import()
	{
		Microsoft.Win32.OpenFileDialog openFileDialog = new Microsoft.Win32.OpenFileDialog
		{
			Filter = "Proyecto portable NOVA|*.nova;*.zip|Diseño JSON|*.json"
		};
		if (openFileDialog.ShowDialog() == true)
		{
			SaveRecovery();
			project = (openFileDialog.FileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? Store.Load(openFileDialog.FileName) : Store.Import(openFileDialog.FileName));
			current = "";
			selection.Clear();
			history.Clear();
			dirty = true;
			ShowPage("Editor");
		}
	}

	private void Export()
	{
		Microsoft.Win32.SaveFileDialog saveFileDialog = new Microsoft.Win32.SaveFileDialog
		{
			Filter = "Proyecto NOVA|*.nova",
			FileName = project.Name + ".nova"
		};
		if (saveFileDialog.ShowDialog() == true)
		{
			Store.Export(project, saveFileDialog.FileName);
		}
	}

	private void CreateTemplates()
	{
		int num = 0;
		foreach (Project item in Templates.All())
		{
			string path = Path.Combine(Store.Projects, "plantilla-" + num++ + ".json");
			if (!File.Exists(path))
			{
				Store.Save(item, path);
			}
		}
	}

	private void SaveRecovery()
	{
		Store.Save(lockedProject ?? project, Path.Combine(Store.Root, "autosave.json"));
	}

	private void Render()
	{
		invalidateFrame = true;
		RenderFrame(force: true);
	}

	private void Keys(object s, System.Windows.Input.KeyEventArgs e)
	{
		object originalSource = e.OriginalSource;
		bool flag = ((originalSource is System.Windows.Controls.TextBox || originalSource is System.Windows.Controls.ComboBox) ? true : false);
		if (flag || Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase)
		{
			return;
		}
		foreach (KeyValuePair<string, string> entry in RuntimeState.Options.Shortcuts)
		{
			if (!KeyboardCommands.Parse(entry.Value).Matches(this, e))
			{
				continue;
			}
			if (page != "Editor" && entry.Key != "Guardar")
			{
				return;
			}
			Safe(() =>
			{
				string key2 = entry.Key;
				if (key2 != null)
				{
					switch (key2.Length)
					{
					case 7:
						switch (key2[0])
						{
						case 'G':
							if (key2 == "Guardar")
							{
								Save();
							}
							break;
						case 'R':
							if (key2 == "Rehacer")
							{
								Redo();
							}
							break;
						case 'A':
							if (key2 == "Agrupar")
							{
								Group();
							}
							break;
						}
						break;
					case 8:
						switch (key2[1])
						{
						case 'e':
							if (key2 == "Deshacer")
							{
								Undo();
							}
							break;
						case 'u':
							if (key2 == "Duplicar")
							{
								Duplicate();
							}
							break;
						case 'l':
							if (key2 == "Eliminar")
							{
								Delete();
							}
							break;
						}
						break;
					case 6:
						switch (key2[2])
						{
						case 'p':
							if (key2 == "Copiar")
							{
								clipboard = Selected().Select(Store.Clone).ToList();
							}
							break;
						case 'r':
							if (key2 == "Cortar")
							{
								Cut();
							}
							break;
						}
						break;
					case 5:
						if (key2 == "Pegar")
						{
							Paste();
						}
						break;
					case 10:
						if (key2 == "Desagrupar")
						{
							Ungroup();
						}
						break;
					case 16:
						if (key2 == "Seleccionar todo")
						{
							selection.UnionWith(from l in project.Layers
								where l.Visible && !l.Locked
								select l.Id);
							UpdateLayers();
							Properties();
							canvas.InvalidateVisual();
						}
						break;
					}
				}
			});
			e.Handled = true;
			return;
		}
		flag = page == "Editor";
		if (flag)
		{
			Key key = e.Key;
			bool flag2 = (uint)(key - 23) <= 3u;
			flag = flag2;
		}
		if (!flag)
		{
			return;
		}
		double d = ((!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) ? 1 : 10);
		Safe(() =>
		{
			Edit(() =>
			{
				foreach (Layer item in from l in Selected()
					where !l.Locked
					select l)
				{
					item.X += ((e.Key == Key.Left) ? (0.0 - d) : ((e.Key == Key.Right) ? d : 0.0));
					item.Y += ((e.Key == Key.Up) ? (0.0 - d) : ((e.Key == Key.Down) ? d : 0.0));
				}
			});
		});
		e.Handled = true;
	}

	private void PowerChanged(object sender, PowerModeChangedEventArgs e)
	{
		if (e.Mode == PowerModes.Suspend)
		{
			RuntimeState.Suspended = true;
		}
		if (e.Mode == PowerModes.Resume)
		{
			RuntimeState.Suspended = false;
		}
		device.Notify();
		Dispatcher.BeginInvoke((Action)(() =>
		{
			if (e.Mode == PowerModes.Resume)
			{
				invalidateFrame = true;
				sensors.RefreshIntervals();
				device.Reconnect();
			}
		}));
	}

	private void Restore()
	{
		if (!closing && !resourcesReleased)
		{
			Opacity = 1.0;
			ShowInTaskbar = true;
			Show();
			WindowState = WindowState.Normal;
			Activate();
		}
	}

	private async void OnClosing(object? s, CancelEventArgs e)
	{
		if (resourcesReleased)
		{
			return;
		}
		e.Cancel = true;
		if (!closing && prefs.ToTray)
		{
			Hide();
		}
		else
		{
			if (!timer.IsEnabled)
			{
				return;
			}
			timer.Stop();
			IsEnabled = false;
			tray.Text = "NOVA Studio · cerrando";
			try
			{
				SaveRecovery();
				SavePreferences();
				SavePerformance();
			}
			catch (Exception ex)
			{
				Store.Log(ex);
				SafeFiles.Notice("No se pudieron guardar los últimos cambios: " + ex.Message);
				if (System.Windows.MessageBox.Show(this, "No se pudieron guardar todos los cambios: " + ex.Message + "\n¿Cerrar igualmente?", "Error al guardar", MessageBoxButton.YesNo, MessageBoxImage.Exclamation) != MessageBoxResult.Yes)
				{
					closing = false;
					IsEnabled = true;
					tray.Text = "NOVA Studio";
					timer.Start();
					return;
				}
			}
			openRegistration?.Unregister(null);
			openSignal?.Dispose();
			SystemEvents.SessionSwitch -= SessionSwitch;
			SystemEvents.PowerModeChanged -= PowerChanged;
			diagnosticMeter?.Dispose();
			try
			{
				InlineArray2<Task> buffer = default;
				buffer[0] = Task.Run((Action)device.Dispose);
				buffer[1] = Task.Run((Action)sensors.Dispose);
				await Task.WhenAll(buffer);
			}
			catch (Exception e2)
			{
				Store.Log(e2);
			}
			finally
			{
				tray.Visible = false;
				tray.Dispose();
				trayMenu?.Dispose();
				resourcesReleased = true;
				Close();
			}
		}
	}

	private void ConfigureSensorGrid()
	{
		sensorGrid.AutoGenerateColumns = false;
		sensorGrid.EnableRowVirtualization = true;
		sensorGrid.EnableColumnVirtualization = true;
		VirtualizingPanel.SetVirtualizationMode(sensorGrid, VirtualizationMode.Recycling);
		string[] array = new string[8] { "Dispositivo", "Sensor", "Tipo", "Valor", "Unidad", "Estado", "Antiguedad", "Identificador" };
		foreach (string text in array)
		{
			sensorGrid.Columns.Add(new DataGridTextColumn
			{
				Header = ((text == "Antiguedad") ? "Antigüedad" : text),
				Binding = new System.Windows.Data.Binding(text),
				SortMemberPath = ((text == "Valor") ? "ValorNumerico" : text)
			});
		}
		sensorGrid.ColumnHeaderStyle = new Style(typeof(DataGridColumnHeader))
		{
			Setters = 
			{
				(SetterBase)new Setter(System.Windows.Controls.Control.BackgroundProperty, panel),
				(SetterBase)new Setter(System.Windows.Controls.Control.ForegroundProperty, ink)
			}
		};
		sensorGrid.ItemsSource = visibleSensorRows;
	}

	private void UpdateSensors()
	{
		if (sensorGrid == null)
		{
			return;
		}
		string value = sensorSearch?.Text ?? "";
		List<SensorRow> list = new List<SensorRow>();
		foreach (Reading item2 in sensors.Snapshot)
		{
			if (!sensorRows.TryGetValue(item2.Id, out SensorRow value2))
			{
				value2 = (sensorRows[item2.Id] = new SensorRow(item2));
			}
			value2.Update(item2);
			if (value2.SearchKey.Contains(value, StringComparison.OrdinalIgnoreCase))
			{
				list.Add(value2);
			}
		}
		if (list.Select((SensorRow r) => r.Identificador).SequenceEqual(visibleSensorRows.Select((SensorRow r) => r.Identificador)))
		{
			return;
		}
		visibleSensorRows.Clear();
		foreach (SensorRow item3 in list)
		{
			visibleSensorRows.Add(item3);
		}
	}

}
