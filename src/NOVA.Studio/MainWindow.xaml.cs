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
    private bool demandDirty = true;
    private long renderedRevision = -1;
    private long animationStamp = long.MinValue;
    private long deviceGeneration = -1;
    private Project? lastDemandProject;
    private int lastDemandLayerCount = -1;
    private bool lastDemandIncludeAll;
    private bool lastDemandActiveOutput;
    private bool lastGaming;
    private bool wasVisible = true;
    private readonly HashSet<string> usedSensors = new();
    private readonly List<string> chartSensors = new();
    private DateTime lastPolicyUtc;
    private DateTime lastAutosaveUtc;
    private DateTime lastDiagUtc;
    private DateTime lastSensorUiUtc;
    private DateTime lastShellSyncUtc;
    private DateTime lastSimTickUtc;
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
        SyncShellFromRuntime();

        Shell.SectionChanged += OnSectionChanged;
        OnSectionChanged(Shell.ActiveSection);

        InitSystemIntegration();
        EnvironmentPolicy.Priority();

        tickTimer.Interval = TimeSpan.FromMilliseconds(500);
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

    private UIElement GetOrCreateView(NavSection section)
    {
        if (views.TryGetValue(section, out UIElement? existing))
        {
            return existing;
        }
        UIElement created = section switch
        {
            NavSection.Home => homeView = new HomeView(this),
            NavSection.Editor => editorView = new EditorView(this),
            NavSection.Library => libraryView = new LibraryView(this),
            NavSection.Sensors => sensorsView = new SensorsView(this),
            NavSection.Device => deviceView = new DeviceView(this),
            NavSection.Settings => settingsView = new SettingsView(this),
            NavSection.Diagnostics => diagnosticsView = new DiagnosticsView(this),
            _ => homeView ??= new HomeView(this)
        };
        views[section] = created;
        return created;
    }

    public void NotifyStateChanged()
    {
        demandDirty = true;
        EnvironmentPolicy.Priority();
        Runtime.Sensors.RefreshIntervals();
        SyncShellFromRuntime();
        homeView?.RefreshStats(null);
        deviceView?.LoadFromRuntime();
    }

    public void ForceRenderNow()
    {
        demandDirty = true;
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
        demandDirty = true;
        Shell.ActiveSection = NavSection.Editor;
        editorView?.BindProject();
        ForceRenderNow();
        homeView?.RefreshRecent();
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
        demandDirty = true;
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
                Runtime.Options.ApplyPreset(profile);
                Runtime.SavePerformance();
                settingsView?.LoadFromRuntime();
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
        bool existed = views.ContainsKey(section);
        ViewHost.Content = GetOrCreateView(section);
        demandDirty = true;
        ConfigureDemand();

        if (existed)
        {
            if (section == NavSection.Home) homeView?.RefreshRecent();
            else if (section == NavSection.Library) libraryView?.RefreshLibrary();
            else if (section == NavSection.Sensors) sensorsView?.RefreshSensors();
            else if (section == NavSection.Device) deviceView?.LoadFromRuntime();
            else if (section == NavSection.Settings) settingsView?.LoadFromRuntime();
        }
        if (section == NavSection.Editor && lastRenderedFrame != null)
        {
            editorView?.UpdateFrame(lastRenderedFrame);
        }
        else if (section == NavSection.Home && lastRenderedFrame != null)
        {
            homeView?.UpdatePreview(lastRenderedFrame);
        }
    }

    private void ConfigureDemand()
    {
        bool visible = IsVisible && WindowState != WindowState.Minimized && !RuntimeState.Locked && !RuntimeState.Suspended;
        RuntimeState.Visible = visible;
        if (wasVisible && !visible)
        {
            Runtime.ResetDiagnosticMeter();
        }
        wasVisible = visible;

        bool includeAll = visible && Shell.ActiveSection == NavSection.Sensors;
        bool activeOutput = visible || Simulation.UseSimulatedSensors || (!Runtime.Preferences.Simulation && Runtime.Device.Connected && !Runtime.Options.Paused && !Runtime.Options.ScreenOff && !RuntimeState.OutputOff);

        Project proj = Runtime.Project;
        int layerCount = proj.Layers.Count;
        if (!demandDirty && ReferenceEquals(lastDemandProject, proj) && lastDemandLayerCount == layerCount && lastDemandIncludeAll == includeAll && lastDemandActiveOutput == activeOutput)
        {
            return;
        }
        demandDirty = false;
        lastDemandProject = proj;
        lastDemandLayerCount = layerCount;
        lastDemandIncludeAll = includeAll;
        lastDemandActiveOutput = activeOutput;

        usedSensors.Clear();
        chartSensors.Clear();
        if (activeOutput)
        {
            for (int i = 0; i < proj.Layers.Count; i++)
            {
                Layer l = proj.Layers[i];
                if (l.Visible && !string.IsNullOrEmpty(l.Sensor))
                {
                    usedSensors.Add(l.Sensor);
                    if (l.Kind == "Chart")
                    {
                        chartSensors.Add(l.Sensor);
                    }
                }
            }
        }
        Runtime.Sensors.SetCharts(chartSensors);
        Runtime.Sensors.SetDemand(usedSensors, includeAll);
    }

    private void UpdateTickInterval(bool visible, bool usbActive, bool animated, bool smoothing)
    {
        int targetMs;
        if (!visible)
        {
            if (!usbActive && !Simulation.UseSimulatedSensors)
            {
                targetMs = 2000;
            }
            else if (animated || smoothing)
            {
                int fps = Math.Clamp(Runtime.Options.Fps(RuntimeState.Gaming), 1, 60);
                targetMs = Math.Clamp(1000 / fps, 50, 500);
            }
            else
            {
                targetMs = 1000;
            }
        }
        else if (animated || smoothing)
        {
            int fps = Math.Clamp(Math.Min(Runtime.Options.RenderHz, Runtime.Options.Fps(RuntimeState.Gaming)), 1, 60);
            targetMs = Math.Clamp(1000 / fps, 33, 250);
        }
        else
        {
            targetMs = Shell.ActiveSection == NavSection.Editor ? 250 : 500;
        }

        if ((int)tickTimer.Interval.TotalMilliseconds != targetMs)
        {
            tickTimer.Interval = TimeSpan.FromMilliseconds(targetMs);
        }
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

        long swStart = Stopwatch.GetTimestamp();
        RenderTargetBitmap bmp = Runtime.Renderer.Render(Runtime.Project, Runtime.Sensors, reuse: true);
        RuntimeState.Metrics.RenderMs = Stopwatch.GetElapsedTime(swStart).TotalMilliseconds;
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

            if ((now - lastPolicyUtc).TotalSeconds >= 2.0)
            {
                if (!RuntimeState.Testing)
                {
                    EnvironmentPolicy.Update();
                }
                bool outputOff = (RuntimeState.Locked && Runtime.Options.LockAction == "Apagar")
                    || (!RuntimeState.Testing && Runtime.Options.IdleAction == "Apagar" && EnvironmentPolicy.Idle());
                if (RuntimeState.OutputOff != outputOff)
                {
                    RuntimeState.OutputOff = outputOff;
                    Runtime.Device.Notify();
                    demandDirty = true;
                }
                if (RuntimeState.Gaming != lastGaming)
                {
                    lastGaming = RuntimeState.Gaming;
                    EnvironmentPolicy.Priority();
                    Runtime.Sensors.RefreshIntervals();
                    Runtime.Device.Notify();
                    if (lastGaming && intensiveDiagnostics)
                    {
                        Runtime.ResetDiagnosticMeter();
                    }
                }
                lastPolicyUtc = now;
            }

            ConfigureDemand();

            if (Simulation.UseSimulatedSensors)
            {
                double simPeriodMs = Simulation.SensorSource.Scenario == SimulationScenario.WaveAnimation ? 250.0 : 1000.0;
                double elapsedSimMs = (now - lastSimTickUtc).TotalMilliseconds;
                if (elapsedSimMs >= simPeriodMs)
                {
                    Simulation.TickSensors(Runtime.Sensors, Math.Min(elapsedSimMs / 1000.0, 2.0));
                    lastSimTickUtc = now;
                }
            }

            bool visible = RuntimeState.Visible;
            bool usbActive = !Runtime.Preferences.Simulation && Runtime.Device.Connected && !Runtime.Options.Paused && !Runtime.Options.ScreenOff && !RuntimeState.OutputOff;
            bool animated = (visible || usbActive) && Runtime.Renderer.Animated(Runtime.Project);
            bool smoothing = (visible || usbActive) && Runtime.Sensors.HasPendingSmoothing(usedSensors);

            UpdateTickInterval(visible, usbActive, animated, smoothing);

            if (visible || usbActive)
            {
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
            }
            else
            {
                RuntimeState.Metrics.RenderSkipped++;
            }

            if (Runtime.Dirty && !RuntimeState.Gaming && (now - lastAutosaveUtc).TotalSeconds >= 3.0)
            {
                Runtime.SaveRecovery();
                Runtime.Dirty = false;
                lastAutosaveUtc = now;
            }

            if (visible)
            {
                if (Shell.ActiveSection == NavSection.Sensors && (now - lastSensorUiUtc).TotalSeconds >= 1.0)
                {
                    sensorsView?.RefreshSensors();
                    lastSensorUiUtc = now;
                }
                double diagPeriodSec = Shell.ActiveSection == NavSection.Diagnostics ? 1.0 : 2.5;
                if ((Shell.ActiveSection == NavSection.Diagnostics || Shell.ActiveSection == NavSection.Home) && (now - lastDiagUtc).TotalSeconds >= diagPeriodSec)
                {
                    bool allowGpuPdh = intensiveDiagnostics && !RuntimeState.Gaming;
                    Sample sample = Runtime.AcquireDiagnosticMeter(allowGpuPdh).Read();
                    if (Shell.ActiveSection == NavSection.Home) homeView?.RefreshStats(sample);
                    else diagnosticsView?.Update(sample);
                    lastDiagUtc = now;
                }
                if (Shell.ActiveSection == NavSection.Device && (now - lastSensorUiUtc).TotalSeconds >= 1.0)
                {
                    deviceView?.RefreshSimulationTelemetry();
                    lastSensorUiUtc = now;
                }
                if ((now - lastShellSyncUtc).TotalSeconds >= 1.0)
                {
                    SyncShellFromRuntime();
                    lastShellSyncUtc = now;
                }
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
            GetOrCreateView(NavSection.Editor);
            GetOrCreateView(NavSection.Diagnostics);
            GetOrCreateView(NavSection.Sensors);
            GetOrCreateView(NavSection.Device);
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

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessIoCounters(IntPtr hProcess, out IoCounters lpIoCounters);

    private static async Task<Dictionary<string, object>> MeasurePhaseAsync(int settleMs, int durationMs)
    {
        if (settleMs > 0)
        {
            await Task.Delay(settleMs);
        }

        using Process proc = Process.GetCurrentProcess();
        proc.Refresh();
        TimeSpan cpu0 = proc.TotalProcessorTime;
        GetProcessIoCounters(proc.Handle, out IoCounters io0);
        long alloc0 = GC.GetTotalAllocatedBytes(precise: false);
        int g0_0 = GC.CollectionCount(0);
        int g1_0 = GC.CollectionCount(1);
        int g2_0 = GC.CollectionCount(2);
        Stopwatch sw = Stopwatch.StartNew();

        await Task.Delay(durationMs);

        sw.Stop();
        proc.Refresh();
        TimeSpan cpu1 = proc.TotalProcessorTime;
        GetProcessIoCounters(proc.Handle, out IoCounters io1);
        long alloc1 = GC.GetTotalAllocatedBytes(precise: false);
        int g0 = GC.CollectionCount(0) - g0_0;
        int g1 = GC.CollectionCount(1) - g1_0;
        int g2 = GC.CollectionCount(2) - g2_0;

        double secs = Math.Max(0.001, sw.Elapsed.TotalSeconds);
        double cpuPct = (cpu1 - cpu0).TotalSeconds / (secs * Environment.ProcessorCount) * 100.0;
        double privMiB = proc.PrivateMemorySize64 / (1024.0 * 1024.0);
        double wsMiB = proc.WorkingSet64 / (1024.0 * 1024.0);
        long writeBytes = (long)(io1.WriteTransferCount - io0.WriteTransferCount);
        long writeOps = (long)(io1.WriteOperationCount - io0.WriteOperationCount);
        double allocKiBPerSec = (alloc1 - alloc0) / 1024.0 / secs;

        return new Dictionary<string, object>
        {
            ["cpuPct"] = Math.Round(cpuPct, 3),
            ["privateMiB"] = Math.Round(privMiB, 2),
            ["workingSetMiB"] = Math.Round(wsMiB, 2),
            ["threads"] = proc.Threads.Count,
            ["diskWriteBytes"] = writeBytes,
            ["diskWriteOps"] = writeOps,
            ["allocKiBPerSec"] = Math.Round(allocKiBPerSec, 2),
            ["gc0"] = g0,
            ["gc1"] = g1,
            ["gc2"] = g2,
            ["durationSec"] = Math.Round(secs, 2)
        };
    }

    public async Task RunProfileProbeAsync(string outputJsonPath, double startupToLoadedMs, string? projectPath)
    {
        try
        {
            var report = new Dictionary<string, object>
            {
                ["timestampUtc"] = DateTime.UtcNow.ToString("O"),
                ["os"] = Environment.OSVersion.ToString(),
                ["cpuCores"] = Environment.ProcessorCount,
                ["startupToLoadedMs"] = Math.Round(startupToLoadedMs, 1),
                ["profile"] = RuntimeState.Options.Profile
            };

            // Phase 1: UI visible on Home
            Shell.ActiveSection = NavSection.Home;
            report["uiOpenHome"] = await MeasurePhaseAsync(settleMs: 1200, durationMs: 3000);

            // Phase 2: Hidden in tray, idle (no simulation, no USB)
            Hide();
            report["idleHidden"] = await MeasurePhaseAsync(settleMs: 2000, durationMs: 5000);

            // Phase 3: Hidden in tray, simulated sensors active + active advanced hardware template
            Simulation.UseSimulatedSensors = true;
            Simulation.SensorSource.Scenario = SimulationScenario.Gaming;
            Runtime.Project = Templates.Hardware("NOVA Probe Gaming", advanced: true);
            ForceRenderNow();
            report["backgroundActiveSensors"] = await MeasurePhaseAsync(settleMs: 1500, durationMs: 5000);

            // Phase 4: Visible on Editor with complex project (Shinobi if provided) + active sensors
            RestoreWindow();
            if (!string.IsNullOrEmpty(projectPath) && File.Exists(projectPath))
            {
                Runtime.Project = Store.Import(projectPath);
            }
            Shell.ActiveSection = NavSection.Editor;
            editorView?.BindProject();
            ForceRenderNow();
            report["complexVisible"] = await MeasurePhaseAsync(settleMs: 1500, durationMs: 5000);

            string? dir = Path.GetDirectoryName(outputJsonPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            string json = System.Text.Json.JsonSerializer.Serialize(report, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(outputJsonPath, json);
        }
        finally
        {
            closing = true;
            Close();
        }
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
