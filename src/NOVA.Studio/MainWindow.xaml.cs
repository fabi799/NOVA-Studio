using System;
using System.Buffers;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Nova.Views;

namespace Nova;

public partial class MainWindow : Window
{
    public AppRuntime Runtime { get; }
    public SimulationController Simulation { get; } = new();
    public ShellViewModel Shell { get; } = new();

    private readonly DispatcherTimer tickTimer = new();
    private readonly Dictionary<NavSection, UIElement> views = new();
    private HomeView? homeView;
    private EditorView? editorView;
    private LibraryView? libraryView;
    private SensorsView? sensorsView;
    private DeviceView? deviceView;
    private SettingsView? settingsView;
    private DiagnosticsView? diagnosticsView;

    private TrayController? tray;
    private Device? virtualDevice;
    private EventWaitHandle? openSignal;
    private RegisteredWaitHandle? openRegistration;
    private bool closing;
    private bool resourcesReleased;
    private bool intensiveDiagnostics;
    private bool invalidateFrame = true;
    private long renderedRevision = -1;
    private long animationStamp = long.MinValue;
    private long deviceGeneration = -1;
    private string demandKey = "";
    private readonly HashSet<string> usedSensors = new();
    private DateTime lastPolicyUtc;
    private DateTime lastAutosaveUtc;
    private DateTime lastDiagUtc;
    private DateTime lastSensorUiUtc;
    private DateTime lastFrameUtc;
    private RenderTargetBitmap? lastRenderedFrame;

    public MainWindow()
    {
        Runtime = new AppRuntime();
        InitializeComponent();

        string iconPath = Path.Combine(AppContext.BaseDirectory, "nova.ico");
        if (File.Exists(iconPath))
        {
            Icon = BitmapFrame.Create(new Uri(iconPath));
        }

        DataContext = Shell;
        EnsureDefaultTemplatesSaved();
        InitializeViews();
        SyncShellFromRuntime();

        Shell.SectionChanged += OnSectionChanged;
        OnSectionChanged(Shell.ActiveSection);

        InitSystemIntegration();

        tickTimer.Interval = TimeSpan.FromMilliseconds(250);
        tickTimer.Tick += OnTick;
        tickTimer.Start();
        ForceRenderNow();
    }

    private static void EnsureDefaultTemplatesSaved()
    {
        try
        {
            if (Directory.Exists(Store.Projects) && Directory.GetFiles(Store.Projects, "*.json").Length == 0)
            {
                foreach (Project tpl in Templates.All())
                {
                    string safe = string.Concat(tpl.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
                    Store.Save(tpl, Path.Combine(Store.Projects, safe + ".json"));
                }
            }
        }
        catch (Exception ex)
        {
            Store.Log(ex);
        }
    }

    private void InitializeViews()
    {
        homeView = new HomeView(this);
        editorView = new EditorView(this);
        libraryView = new LibraryView(this);
        sensorsView = new SensorsView(this);
        deviceView = new DeviceView(this);
        settingsView = new SettingsView(this);
        diagnosticsView = new DiagnosticsView(this);

        views[NavSection.Home] = homeView;
        views[NavSection.Editor] = editorView;
        views[NavSection.Library] = libraryView;
        views[NavSection.Sensors] = sensorsView;
        views[NavSection.Device] = deviceView;
        views[NavSection.Settings] = settingsView;
        views[NavSection.Diagnostics] = diagnosticsView;
    }

    public void NotifyStateChanged()
    {
        SyncShellFromRuntime();
        homeView?.RefreshStats(null);
        deviceView?.LoadFromRuntime();
    }

    public void ForceRenderNow()
    {
        invalidateFrame = true;
        RenderFrame(force: true);
    }

    public void OpenProjectFile(string path)
    {
        SafeExecute(() =>
        {
            Project loaded = Store.Load(path);
            OpenProjectObject(loaded, path);
        });
    }

    public void OpenProjectObject(Project proj, string path)
    {
        Runtime.SaveRecovery();
        Runtime.Project = proj;
        Runtime.CurrentProjectPath = path;
        Runtime.History.Clear();
        Runtime.Dirty = false;
        demandKey = "";
        editorView?.BindProject();
        ForceRenderNow();
        homeView?.RefreshRecent();
        Shell.ActiveSection = NavSection.Editor;
        SyncShellFromRuntime();
    }

    public void AddSensorLayerToActiveProject(string sensorId, string name, string unit)
    {
        Runtime.History.Push(Runtime.Project);
        Runtime.Project.Layers.Add(new Layer
        {
            Name = name,
            Kind = "Sensor",
            Sensor = sensorId,
            Unit = unit,
            X = 24,
            Y = 24,
            Width = 180,
            Height = 36,
            FontSize = 22
        });
        Runtime.Dirty = true;
        demandKey = "";
        editorView?.BindProject();
        ForceRenderNow();
        SafeFiles.Notice($"Sensor '{name}' añadido al diseño.", TimeSpan.FromSeconds(4));
        SyncShellFromRuntime();
    }

    public void SetIntensiveDiagnostics(bool enable)
    {
        if (intensiveDiagnostics == enable)
        {
            return;
        }
        intensiveDiagnostics = enable;
        Runtime.ResetDiagnosticMeter();
    }

    public DiffComparisonResult RunVirtualFrameVerification()
    {
        virtualDevice ??= Simulation.CreateSimulatedDevice(Runtime.Preferences);
        RenderTargetBitmap bmp = lastRenderedFrame ?? Runtime.Renderer.Render(Runtime.Project, Runtime.Sensors, reuse: true);
        byte[] bgra = Renderer.Pixels(bmp);
        long before = virtualDevice.FramesSent;
        virtualDevice.Submit((byte[])bgra.Clone(), bmp.PixelWidth, bmp.PixelHeight);

        long deadline = Environment.TickCount64 + 1500;
        while (virtualDevice.FramesSent <= before && Environment.TickCount64 < deadline)
        {
            Thread.Sleep(15);
        }
        return Simulation.VerifyFrameParity(bgra, bmp.PixelWidth, bmp.PixelHeight);
    }

    private void SyncShellFromRuntime()
    {
        Shell.ProjectTitle = Runtime.Project.Name;
        Shell.IsDirty = Runtime.Dirty;
        Shell.ResolutionText = $"{Runtime.Project.Width} × {Runtime.Project.Height}";
        Shell.DeviceStatus = Runtime.Device.Status;
        Shell.ProfileText = Runtime.Options.Profile;
        Shell.IsGaming = RuntimeState.Gaming;
        Shell.IsPaused = Runtime.Options.Paused;
        Shell.IsSimulation = Runtime.Preferences.Simulation;
        Shell.IsLightTheme = Runtime.Preferences.Light;
        Shell.RefreshNotice();
    }

    private void InitSystemIntegration()
    {
        openSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\NOVA-Studio-Open" + RuntimeState.InstanceSuffix);
        openRegistration = ThreadPool.RegisterWaitForSingleObject(
            openSignal,
            (_, _) => Dispatcher.BeginInvoke(RestoreWindow),
            null,
            -1,
            executeOnlyOnce: false);

        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        SourceInitialized += (_, _) =>
        {
            if (PresentationSource.FromVisual(this) is HwndSource source)
            {
                InstanceSignal.Allow(source.Handle);
                source.AddHook((nint h, int msg, nint w, nint l, ref bool handled) =>
                {
                    if (msg == (int)InstanceSignal.Message)
                    {
                        RestoreWindow();
                        handled = true;
                    }
                    else if (msg == 537)
                    {
                        Runtime.Device.Reconnect();
                        invalidateFrame = true;
                    }
                    return IntPtr.Zero;
                });
            }
        };

        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized && Runtime.Preferences.ToTray)
            {
                Hide();
                tray?.SetVisible(true);
            }
        };

        Closing += OnWindowClosing;

        tray = new TrayController(
            Dispatcher,
            RestoreWindow,
            OpenProjectFile,
            profile =>
            {
                Runtime.Options.Profile = profile;
                Runtime.SavePerformance();
                NotifyStateChanged();
            },
            () =>
            {
                Runtime.Options.ManualGaming = !Runtime.Options.ManualGaming;
                Runtime.SavePerformance();
                NotifyStateChanged();
            },
            () =>
            {
                Runtime.Options.Paused = !Runtime.Options.Paused;
                Runtime.SavePerformance();
                NotifyStateChanged();
            },
            () =>
            {
                Runtime.Options.ScreenOff = !Runtime.Options.ScreenOff;
                Runtime.SavePerformance();
                NotifyStateChanged();
            },
            () => Runtime.Device.Reconnect(),
            () =>
            {
                RestoreWindow();
                Shell.ActiveSection = NavSection.Settings;
            },
            () =>
            {
                closing = true;
                Close();
            },
            SafeExecute);
    }

    private void OnSectionChanged(NavSection section)
    {
        if (views.TryGetValue(section, out UIElement? view))
        {
            ViewHost.Content = view;
        }
        demandKey = "";
        ConfigureDemand();

        if (section == NavSection.Home) homeView?.RefreshRecent();
        else if (section == NavSection.Library) libraryView?.RefreshLibrary();
        else if (section == NavSection.Sensors) sensorsView?.RefreshSensors();
        else if (section == NavSection.Device) deviceView?.LoadFromRuntime();
        else if (section == NavSection.Settings) settingsView?.LoadFromRuntime();
    }

    private void ConfigureDemand()
    {
        bool visible = IsVisible && WindowState != WindowState.Minimized && !RuntimeState.Locked && !RuntimeState.Suspended;
        RuntimeState.Visible = visible;
        bool includeAll = visible && Shell.ActiveSection == NavSection.Sensors;
        bool activeOutput = visible || (!Runtime.Preferences.Simulation && Runtime.Device.Connected && !Runtime.Options.Paused && !Runtime.Options.ScreenOff && !RuntimeState.OutputOff);

        string key = $"{Runtime.Project.Name}|{Runtime.Project.Layers.Count}|{includeAll}|{activeOutput}";
        if (key == demandKey)
        {
            return;
        }
        demandKey = key;

        usedSensors.Clear();
        if (activeOutput)
        {
            foreach (Layer l in Runtime.Project.Layers)
            {
                if (l.Visible && !string.IsNullOrEmpty(l.Sensor))
                {
                    usedSensors.Add(l.Sensor);
                }
            }
        }
        Runtime.Sensors.SetCharts(Runtime.Project.Layers.Where(l => l.Visible && l.Kind == "Chart").Select(l => l.Sensor));
        Runtime.Sensors.SetDemand(usedSensors, includeAll);
    }

    private void RenderFrame(bool force)
    {
        bool visible = IsVisible && WindowState != WindowState.Minimized && !RuntimeState.Locked && !RuntimeState.Suspended;
        bool usbActive = !Runtime.Preferences.Simulation && Runtime.Device.Connected && !Runtime.Options.Paused && !Runtime.Options.ScreenOff && !RuntimeState.OutputOff;
        if (!force && !visible && !usbActive)
        {
            RuntimeState.Metrics.RenderSkipped++;
            return;
        }

        Stopwatch sw = Stopwatch.StartNew();
        RenderTargetBitmap bmp = Runtime.Renderer.Render(Runtime.Project, Runtime.Sensors, reuse: true);
        sw.Stop();
        RuntimeState.Metrics.RenderMs = sw.Elapsed.TotalMilliseconds;
        RuntimeState.Metrics.Rendered++;
        lastRenderedFrame = bmp;
        renderedRevision = Runtime.Sensors.Revision;
        deviceGeneration = Runtime.Device.Generation;
        animationStamp = Runtime.Renderer.AnimationStamp(Runtime.Project);
        invalidateFrame = false;

        if (visible)
        {
            if (Shell.ActiveSection == NavSection.Home) homeView?.UpdatePreview(bmp);
            else if (Shell.ActiveSection == NavSection.Editor) editorView?.UpdateFrame(bmp);
        }

        if (usbActive)
        {
            byte[] rented = Renderer.RentPixels(bmp);
            Runtime.Device.Submit(rented, bmp.PixelWidth, bmp.PixelHeight, pooled: true);
        }
    }

    private void OnTick(object? sender, EventArgs e)
    {
        try
        {
            DateTime now = DateTime.UtcNow;
            ConfigureDemand();

            if ((now - lastPolicyUtc).TotalSeconds >= 2.0)
            {
                if (!RuntimeState.Testing)
                {
                    EnvironmentPolicy.Update();
                }
                lastPolicyUtc = now;
            }

            if (Simulation.UseSimulatedSensors)
            {
                Simulation.TickSensors(Runtime.Sensors, tickTimer.Interval.TotalSeconds);
            }

            bool animated = Runtime.Renderer.Animated(Runtime.Project);
            bool smoothing = Runtime.Sensors.HasPendingSmoothing(usedSensors);
            long stamp = animated ? Runtime.Renderer.AnimationStamp(Runtime.Project) : animationStamp;
            bool changed = invalidateFrame || smoothing || renderedRevision != Runtime.Sensors.Revision || deviceGeneration != Runtime.Device.Generation || (animated && stamp != animationStamp);
            int minFrameMs = Math.Max(1000 / Math.Clamp(Runtime.Options.RenderHz, 1, 60), Runtime.Preferences.FrameMs > 0 ? Math.Min(Runtime.Preferences.FrameMs, 250) : 100);

            if (changed && (now - lastFrameUtc).TotalMilliseconds >= minFrameMs)
            {
                RenderFrame(force: false);
                lastFrameUtc = now;
            }
            else if (!changed)
            {
                RuntimeState.Metrics.RenderSkipped++;
            }

            if (Runtime.Dirty && !RuntimeState.Gaming && (now - lastAutosaveUtc).TotalSeconds >= 3.0)
            {
                Runtime.SaveRecovery();
                Runtime.Dirty = false;
                lastAutosaveUtc = now;
            }

            if (RuntimeState.Visible)
            {
                if (Shell.ActiveSection == NavSection.Sensors && (now - lastSensorUiUtc).TotalSeconds >= 1.0)
                {
                    sensorsView?.RefreshSensors();
                    lastSensorUiUtc = now;
                }
                if ((Shell.ActiveSection == NavSection.Diagnostics || Shell.ActiveSection == NavSection.Home) && (now - lastDiagUtc).TotalSeconds >= 1.0)
                {
                    Sample sample = Runtime.AcquireDiagnosticMeter(intensiveDiagnostics).Read();
                    homeView?.RefreshStats(sample);
                    diagnosticsView?.Update(sample);
                    lastDiagUtc = now;
                }
                if (Shell.ActiveSection == NavSection.Device && (now - lastSensorUiUtc).TotalSeconds >= 1.0)
                {
                    deviceView?.RefreshSimulationTelemetry();
                    lastSensorUiUtc = now;
                }
                SyncShellFromRuntime();
            }
        }
        catch (Exception ex)
        {
            Store.Log(ex);
            SafeFiles.Notice("Error en bucle de actualización: " + ex.Message);
        }
    }

    private void OnTogglePauseClick(object sender, RoutedEventArgs e)
    {
        Runtime.Options.Paused = !Runtime.Options.Paused;
        Runtime.SavePerformance();
        NotifyStateChanged();
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        SafeExecute(() =>
        {
            Runtime.SaveRecovery();
            if (!string.IsNullOrEmpty(Runtime.CurrentProjectPath))
            {
                Store.Save(Runtime.Project, Runtime.CurrentProjectPath);
            }
            Runtime.Dirty = false;
            SafeFiles.Notice("Diseño guardado correctamente.", TimeSpan.FromSeconds(4));
            SyncShellFromRuntime();
        });
    }

    private void OnToggleThemeClick(object sender, RoutedEventArgs e)
    {
        Runtime.Preferences.Light = !Runtime.Preferences.Light;
        ThemeManager.ApplyTheme(Application.Current, Runtime.Preferences.Light);
        Runtime.SavePreferences();
        SyncShellFromRuntime();
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock) RuntimeState.Locked = true;
        else if (e.Reason == SessionSwitchReason.SessionUnlock) RuntimeState.Locked = false;
        Runtime.Device.Notify();
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) RuntimeState.Suspended = true;
        else if (e.Mode == PowerModes.Resume)
        {
            RuntimeState.Suspended = false;
            Dispatcher.BeginInvoke(() =>
            {
                Runtime.Sensors.RefreshIntervals();
                Runtime.Device.Reconnect();
                invalidateFrame = true;
            });
        }
        Runtime.Device.Notify();
    }

    private void RestoreWindow()
    {
        if (closing || resourcesReleased) return;
        Opacity = 1.0;
        ShowInTaskbar = true;
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private async void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (resourcesReleased) return;
        e.Cancel = true;
        if (!closing && Runtime.Preferences.ToTray)
        {
            Hide();
            return;
        }
        if (!tickTimer.IsEnabled) return;

        tickTimer.Stop();
        IsEnabled = false;
        tray?.SetStatusText("NOVA Studio · cerrando");

        try
        {
            Runtime.SaveRecovery();
            Runtime.SavePreferences();
            Runtime.SavePerformance();
        }
        catch (Exception ex)
        {
            Store.Log(ex);
            SafeFiles.Notice("No se pudieron guardar los últimos cambios: " + ex.Message);
            if (MessageBox.Show(
                    this,
                    "No se pudieron guardar todos los cambios: " + ex.Message + "\n¿Cerrar igualmente?",
                    "Error al guardar",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Exclamation) != MessageBoxResult.Yes)
            {
                closing = false;
                IsEnabled = true;
                tray?.SetStatusText("NOVA Studio");
                tickTimer.Start();
                return;
            }
        }

        openRegistration?.Unregister(null);
        openSignal?.Dispose();
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;

        try
        {
            virtualDevice?.Dispose();
            Simulation.Dispose();
            await Runtime.DisposeAsync();
        }
        catch (Exception ex)
        {
            Store.Log(ex);
        }
        finally
        {
            tray?.Dispose();
            resourcesReleased = true;
            Close();
        }
    }

    public async Task RunVisualAuditAsync(string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        try
        {
            Simulation.UseSimulatedSensors = true;
            Simulation.SensorSource.Scenario = SimulationScenario.Gaming;
            Simulation.TickSensors(Runtime.Sensors, 1.0);
            Runtime.Project = Templates.Hardware("NOVA Studio 5.0 · Gaming", advanced: true);
            editorView?.BindProject();
            ForceRenderNow();
            RunVirtualFrameVerification();

            Sample sample = Runtime.AcquireDiagnosticMeter(false).Read();
            homeView?.RefreshStats(sample);
            diagnosticsView?.Update(sample);
            sensorsView?.RefreshSensors();
            deviceView?.RefreshSimulationTelemetry();
            SyncShellFromRuntime();

            // 1. Capture all 7 views at laptop resolution (1280x760, Dark)
            Width = 1280;
            Height = 760;
            foreach (NavSection section in Enum.GetValues<NavSection>())
            {
                Shell.ActiveSection = section;
                await Task.Delay(220);
                UpdateLayout();
                SaveWindowSnapshot(Path.Combine(outputDir, $"dark_1280_{section.ToString().ToLowerInvariant()}.png"));
            }

            // 2. Capture Editor & Device at desktop resolution (1600x960, Dark)
            Width = 1600;
            Height = 960;
            Shell.ActiveSection = NavSection.Editor;
            await Task.Delay(220);
            UpdateLayout();
            SaveWindowSnapshot(Path.Combine(outputDir, "dark_1600_editor.png"));

            // 3. Capture Home & Editor in Light theme (1280x760)
            Width = 1280;
            Height = 760;
            Runtime.Preferences.Light = true;
            ThemeManager.ApplyTheme(Application.Current, true);
            SyncShellFromRuntime();
            Shell.ActiveSection = NavSection.Home;
            await Task.Delay(220);
            UpdateLayout();
            SaveWindowSnapshot(Path.Combine(outputDir, "light_1280_home.png"));

            Shell.ActiveSection = NavSection.Editor;
            await Task.Delay(220);
            UpdateLayout();
            SaveWindowSnapshot(Path.Combine(outputDir, "light_1280_editor.png"));
        }
        finally
        {
            closing = true;
            Close();
        }
    }

    private void SaveWindowSnapshot(string path)
    {
        int w = Math.Max(1, (int)Math.Round(ActualWidth));
        int h = Math.Max(1, (int)Math.Round(ActualHeight));
        RenderTargetBitmap rtb = new(w, h, 96.0, 96.0, System.Windows.Media.PixelFormats.Pbgra32);
        rtb.Render(this);
        Renderer.Save(rtb, path);
    }

    private void SafeExecute(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Store.Log(ex);
            SafeFiles.Notice(ex.Message);
            SyncShellFromRuntime();
        }
    }
}
