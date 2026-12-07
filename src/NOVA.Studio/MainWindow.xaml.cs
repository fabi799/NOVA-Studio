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

    private readonly DispatcherTimer tickTimer = new(DispatcherPriority.Render);
    private readonly Dictionary<NavSection, UIElement> views = new();
    private HomeView? homeView;
    private EditorView? editorView;
    private LibraryView? libraryView;
    private SensorsView? sensorsView;
    private DeviceView? deviceView;
    private SettingsView? settingsView;
    private DiagnosticsView? diagnosticsView;

    private readonly bool startedHidden;
    private TrayController? tray;
    private Device? virtualDevice;
    private EventWaitHandle? openSignal;
    private RegisteredWaitHandle? openRegistration;
    private bool hwndHookAttached;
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
    private bool lastDemandSimSensors;
    private bool lastGaming;
    private bool wasVisible = true;
    private readonly HashSet<string> usedSensors = new();
    private readonly List<string> chartSensors = new();
    private long lastPolicyTick;
    private long lastAutosaveTick;
    private long lastDiagTick;
    private long lastSensorUiTick;
    private long lastShellSyncTick;
    private long lastSimTick;
    private long lastFrameTick;
    private RenderTargetBitmap? lastRenderedFrame;

    public MainWindow() : this(startHidden: false)
    {
    }

    public MainWindow(bool startHidden)
    {
        startedHidden = startHidden;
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
        if (startHidden)
        {
            ShowInTaskbar = false;
            Opacity = 1.0;
            RuntimeState.Visible = false;
            ConfigureDemand();
        }
        else
        {
            OnSectionChanged(Shell.ActiveSection);
        }
        Runtime.Renderer.ImageReady += OnRendererImageReady;

        InitSystemIntegration();
        EnvironmentPolicy.Priority();

        tickTimer.Interval = TimeSpan.FromMilliseconds(startHidden ? FrameScheduler.IdleHiddenTickMs : 500);
        tickTimer.Tick += OnTick;
        tickTimer.Start();
        if (!startHidden)
        {
            ForceRenderNow();
        }
    }

    /// <summary>
    /// Creates the Win32 HWND without calling Show() so InstanceSignal and WM_DEVICECHANGE hooks work
    /// while IsWindowVisible(hwnd) remains false (zero black window, zero flash).
    /// </summary>
    public nint PrepareHiddenStartup()
    {
        ShowInTaskbar = false;
        Opacity = 1.0;
        RuntimeState.Visible = false;
        nint hwnd = new WindowInteropHelper(this).EnsureHandle();
        AttachHwndHookIfNeeded(hwnd);
        return hwnd;
    }

    private void AttachHwndHookIfNeeded(nint hwnd)
    {
        if (hwndHookAttached || hwnd == IntPtr.Zero)
        {
            return;
        }
        if (HwndSource.FromHwnd(hwnd) is HwndSource source)
        {
            hwndHookAttached = true;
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

    public void ReloadAfterBackupRestore()
    {
        Runtime.ReloadFromDisk();
        ThemeManager.ApplyTheme(Application.Current, Runtime.Preferences.Light);
        editorView?.BindProject();
        libraryView?.RefreshLibrary();
        deviceView?.LoadFromRuntime();
        settingsView?.LoadFromRuntime();
        homeView?.RefreshRecent();
        ForceRenderNow();
        NotifyStateChanged();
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
        Runtime.RecoveryDirty = false;
        Runtime.Renderer.Invalidate();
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

    private void OnRendererImageReady(string _)
    {
        if (closing || resourcesReleased) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (closing || resourcesReleased) return;
            invalidateFrame = true;
            RenderFrame(force: false);
        });
    }

    private void InitSystemIntegration()
    {
        openSignal = App.CreateOpenSignalEvent("Local\\NOVA-Studio-Open" + RuntimeState.InstanceSuffix);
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
                AttachHwndHookIfNeeded(source.Handle);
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

        bool simSensors = Simulation.UseSimulatedSensors;
        bool includeAll = visible && Shell.ActiveSection == NavSection.Sensors;
        bool activeOutput = visible || simSensors || (!Runtime.Preferences.Simulation && Runtime.Device.Connected && !Runtime.Options.Paused && !Runtime.Options.ScreenOff && !RuntimeState.OutputOff);

        Project proj = Runtime.Project;
        int layerCount = proj.Layers.Count;
        if (!demandDirty && ReferenceEquals(lastDemandProject, proj) && lastDemandLayerCount == layerCount && lastDemandIncludeAll == includeAll && lastDemandActiveOutput == activeOutput && lastDemandSimSensors == simSensors)
        {
            return;
        }
        demandDirty = false;
        lastDemandProject = proj;
        lastDemandLayerCount = layerCount;
        lastDemandIncludeAll = includeAll;
        lastDemandActiveOutput = activeOutput;
        lastDemandSimSensors = simSensors;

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
        // When simulated sensors are active, keep hardware LibreHardwareMonitor polling dormant
        // to eliminate redundant ~1 MiB/s background allocations and prevent hardware overwrites.
        Runtime.Sensors.SetDemand(simSensors ? Array.Empty<string>() : usedSensors, includeAll && !simSensors);
    }

    internal void RefreshSensorDemandForTest()
    {
        demandDirty = true;
        ConfigureDemand();
    }

    private void UpdateTickInterval(bool visible, bool usbActive, bool animated, bool smoothing)
    {
        int targetMs = FrameScheduler.ComputeTickIntervalMs(
            Runtime.Options,
            visible,
            usbActive,
            Simulation.UseSimulatedSensors,
            animated,
            smoothing,
            RuntimeState.Gaming,
            Shell.ActiveSection == NavSection.Editor);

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
            long nowTick = Environment.TickCount64;

            if (nowTick - lastPolicyTick >= 2000)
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
                lastPolicyTick = nowTick;
            }

            ConfigureDemand();

            if (Simulation.UseSimulatedSensors)
            {
                long simPeriodMs = Simulation.SensorSource.Scenario == SimulationScenario.WaveAnimation ? 250 : 1000;
                long elapsedSimMs = lastSimTick == 0 ? simPeriodMs : (nowTick - lastSimTick);
                if (elapsedSimMs >= simPeriodMs)
                {
                    Simulation.TickSensors(Runtime.Sensors, Math.Min(elapsedSimMs / 1000.0, 2.0));
                    lastSimTick = nowTick;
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
                int minFrameMs = FrameScheduler.ComputeMinFrameIntervalMs(Runtime.Options, visible, usbActive, animated, smoothing, RuntimeState.Gaming);

                if (changed && (invalidateFrame || lastFrameTick == 0 || nowTick - lastFrameTick >= minFrameMs))
                {
                    if (!visible && usbActive && !invalidateFrame && Runtime.Device.HasPendingFrame)
                    {
                        RuntimeState.Metrics.RenderSkipped++;
                    }
                    else
                    {
                        RenderFrame(force: false);
                        lastFrameTick = nowTick;
                    }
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

            if (Runtime.RecoveryDirty && !RuntimeState.Gaming && (nowTick - lastAutosaveTick) >= 3000)
            {
                Runtime.SaveRecovery();
                lastAutosaveTick = nowTick;
            }

            if (visible)
            {
                if (Shell.ActiveSection == NavSection.Sensors && (nowTick - lastSensorUiTick) >= 1000)
                {
                    sensorsView?.RefreshSensors();
                    lastSensorUiTick = nowTick;
                }
                long diagPeriodMs = Shell.ActiveSection == NavSection.Diagnostics ? 1000 : 2500;
                if ((Shell.ActiveSection == NavSection.Diagnostics || Shell.ActiveSection == NavSection.Home) && (nowTick - lastDiagTick) >= diagPeriodMs)
                {
                    bool allowGpuPdh = intensiveDiagnostics && !RuntimeState.Gaming;
                    Sample sample = Runtime.AcquireDiagnosticMeter(allowGpuPdh).Read();
                    if (Shell.ActiveSection == NavSection.Home) homeView?.RefreshStats(sample);
                    else diagnosticsView?.Update(sample);
                    lastDiagTick = nowTick;
                }
                if (Shell.ActiveSection == NavSection.Device && (nowTick - lastSensorUiTick) >= 1000)
                {
                    deviceView?.RefreshSimulationTelemetry();
                    lastSensorUiTick = nowTick;
                }
                if ((nowTick - lastShellSyncTick) >= 1000)
                {
                    SyncShellFromRuntime();
                    lastShellSyncTick = nowTick;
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
            Runtime.RecoveryDirty = false;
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
        if (e.Mode == PowerModes.Suspend)
        {
            RuntimeState.Suspended = true;
            Runtime.Device.Notify();
        }
        else if (e.Mode == PowerModes.Resume)
        {
            RuntimeState.Suspended = false;
            Runtime.Device.Notify();
            Dispatcher.BeginInvoke(() =>
            {
                Runtime.Sensors.RefreshIntervals();
                invalidateFrame = true;
            });
        }
    }

    private void RestoreWindow()
    {
        if (closing || resourcesReleased) return;
        if (ViewHost.Content == null)
        {
            OnSectionChanged(Shell.ActiveSection);
        }
        Opacity = 1.0;
        ShowInTaskbar = true;
        Show();
        WindowState = WindowState.Normal;
        Activate();
        demandDirty = true;
        ForceRenderNow();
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

        Runtime.Renderer.ImageReady -= OnRendererImageReady;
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
            if (Application.Current != null && (startedHidden || Application.Current.ShutdownMode == ShutdownMode.OnExplicitShutdown))
            {
                Application.Current.Shutdown();
            }
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hWnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetGuiResources(nint hProcess, uint uiFlags);

    public async Task RunHiddenStartupVerificationAsync(string outputJsonPath, double hiddenStartupMs)
    {
        try
        {
            await Task.Delay(1500);
            nint hwnd = new WindowInteropHelper(this).Handle;
            bool win32VisibleWhileHidden = hwnd != IntPtr.Zero && IsWindowVisible(hwnd);
            bool wpfVisibleWhileHidden = IsVisible;
            double opacityWhileHidden = Opacity;
            bool runtimeVisibleWhileHidden = RuntimeState.Visible;
            bool viewDeferredWhileHidden = ViewHost.Content == null;
            bool hookAttached = hwndHookAttached;

            RestoreWindow();
            await Task.Delay(250);
            bool win32VisibleAfterRestore = hwnd != IntPtr.Zero && IsWindowVisible(hwnd);
            bool wpfVisibleAfterRestore = IsVisible;
            double opacityAfterRestore = Opacity;
            bool viewLoadedAfterRestore = ViewHost.Content != null;

            var report = new Dictionary<string, object>
            {
                ["timestampUtc"] = DateTime.UtcNow.ToString("O"),
                ["hiddenStartupMs"] = Math.Round(hiddenStartupMs, 1),
                ["hwndCreated"] = hwnd != IntPtr.Zero,
                ["hwndHookAttached"] = hookAttached,
                ["hiddenWin32IsWindowVisible"] = win32VisibleWhileHidden,
                ["hiddenWpfIsVisible"] = wpfVisibleWhileHidden,
                ["hiddenOpacity"] = opacityWhileHidden,
                ["hiddenRuntimeStateVisible"] = runtimeVisibleWhileHidden,
                ["hiddenViewDeferred"] = viewDeferredWhileHidden,
                ["restoredWin32IsWindowVisible"] = win32VisibleAfterRestore,
                ["restoredWpfIsVisible"] = wpfVisibleAfterRestore,
                ["restoredOpacity"] = opacityAfterRestore,
                ["restoredViewLoaded"] = viewLoadedAfterRestore,
                ["passed"] = (hwnd != IntPtr.Zero) && hookAttached && !win32VisibleWhileHidden && !wpfVisibleWhileHidden && Math.Abs(opacityWhileHidden - 1.0) < 0.001 && !runtimeVisibleWhileHidden && viewDeferredWhileHidden && win32VisibleAfterRestore && wpfVisibleAfterRestore && viewLoadedAfterRestore
            };

            string? dir = Path.GetDirectoryName(outputJsonPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(outputJsonPath, System.Text.Json.JsonSerializer.Serialize(report, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        }
        finally
        {
            closing = true;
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
        TimeSpan prevCpu = cpu0;
        double prevElapsed = 0.0;
        List<double> cpuSamples = new();
        double privSum = 0.0, wsSum = 0.0, commSum = 0.0;
        double privMax = 0.0, wsMax = 0.0, commMax = 0.0;
        int sampleCount = 0;

        int remaining = durationMs;
        while (remaining > 0)
        {
            int step = Math.Min(500, remaining);
            await Task.Delay(step);
            remaining -= step;

            proc.Refresh();
            double nowElapsed = sw.Elapsed.TotalSeconds;
            double dt = Math.Max(0.05, nowElapsed - prevElapsed);
            TimeSpan nowCpu = proc.TotalProcessorTime;
            double intervalCpu = (nowCpu - prevCpu).TotalSeconds / (dt * Environment.ProcessorCount) * 100.0;
            cpuSamples.Add(Math.Max(0.0, intervalCpu));
            prevCpu = nowCpu;
            prevElapsed = nowElapsed;

            double pMiB = proc.PrivateMemorySize64 / (1024.0 * 1024.0);
            double wMiB = proc.WorkingSet64 / (1024.0 * 1024.0);
            double cMiB = proc.PagedMemorySize64 / (1024.0 * 1024.0);
            privSum += pMiB; wsSum += wMiB; commSum += cMiB;
            if (pMiB > privMax) privMax = pMiB;
            if (wMiB > wsMax) wsMax = wMiB;
            if (cMiB > commMax) commMax = cMiB;
            sampleCount++;
        }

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
        cpuSamples.Sort();
        double cpuMaxPct = cpuSamples.Count > 0 ? cpuSamples[^1] : cpuPct;
        double cpuP95Pct = cpuSamples.Count > 0 ? cpuSamples[Math.Min(cpuSamples.Count - 1, (int)Math.Ceiling(cpuSamples.Count * 0.95) - 1)] : cpuPct;
        double privMiB = sampleCount > 0 ? privSum / sampleCount : proc.PrivateMemorySize64 / (1024.0 * 1024.0);
        double wsMiB = sampleCount > 0 ? wsSum / sampleCount : proc.WorkingSet64 / (1024.0 * 1024.0);
        double committedMiB = sampleCount > 0 ? commSum / sampleCount : proc.PagedMemorySize64 / (1024.0 * 1024.0);
        uint gdiObjects = GetGuiResources(proc.Handle, 0u);
        uint userObjects = GetGuiResources(proc.Handle, 1u);
        long readBytes = (long)(io1.ReadTransferCount - io0.ReadTransferCount);
        long readOps = (long)(io1.ReadOperationCount - io0.ReadOperationCount);
        long writeBytes = (long)(io1.WriteTransferCount - io0.WriteTransferCount);
        long writeOps = (long)(io1.WriteOperationCount - io0.WriteOperationCount);
        double allocKiBPerSec = (alloc1 - alloc0) / 1024.0 / secs;

        return new Dictionary<string, object>
        {
            ["cpuPct"] = Math.Round(cpuPct, 3),
            ["cpuMaxPct"] = Math.Round(cpuMaxPct, 3),
            ["cpuP95Pct"] = Math.Round(cpuP95Pct, 3),
            ["privateMiB"] = Math.Round(privMiB, 2),
            ["privateMaxMiB"] = Math.Round(privMax, 2),
            ["workingSetMiB"] = Math.Round(wsMiB, 2),
            ["workingSetMaxMiB"] = Math.Round(wsMax, 2),
            ["committedMiB"] = Math.Round(committedMiB, 2),
            ["committedMaxMiB"] = Math.Round(commMax, 2),
            ["threads"] = proc.Threads.Count,
            ["handles"] = proc.HandleCount,
            ["gdiObjects"] = gdiObjects,
            ["userObjects"] = userObjects,
            ["diskReadBytes"] = readBytes,
            ["diskReadOps"] = readOps,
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

            // Phase 1: UI visible on Home (no interaction)
            Shell.ActiveSection = NavSection.Home;
            report["uiOpenHome"] = await MeasurePhaseAsync(settleMs: 1200, durationMs: 3000);

            // Phase 2: Real hardware sensor monitoring active (Sensors view open, UseSimulatedSensors = false)
            Simulation.UseSimulatedSensors = false;
            Shell.ActiveSection = NavSection.Sensors;
            report["realSensorsActive"] = await MeasurePhaseAsync(settleMs: 1200, durationMs: 4000);

            // Phase 3: Hidden in tray, idle (no simulation, no USB)
            Shell.ActiveSection = NavSection.Home;
            Hide();
            report["idleHidden"] = await MeasurePhaseAsync(settleMs: 2000, durationMs: 5000);

            // Phase 4: Hidden in tray, simulated sensors active + active advanced hardware template
            Simulation.UseSimulatedSensors = true;
            Simulation.SensorSource.Scenario = SimulationScenario.Gaming;
            Runtime.Project = Templates.Hardware("NOVA Probe Gaming", advanced: true);
            ForceRenderNow();
            report["backgroundActiveSensors"] = await MeasurePhaseAsync(settleMs: 1500, durationMs: 5000);

            // Phase 5: Visible on Editor with simple 4-layer project
            RestoreWindow();
            Runtime.Project = new Project
            {
                Name = "NOVA Probe Simple",
                Background = "#0D1017",
                Layers =
                [
                    new Layer { Name = "Title", Kind = "Text", Text = "NOVA", Color = "#FFFFFF", X = 20, Y = 20, Width = 280, Height = 36, FontSize = 24 },
                    new Layer { Name = "CPU", Kind = "Sensor", Sensor = "cpu.load", Unit = "%", Color = "#4CC9F0", X = 20, Y = 80, Width = 140, Height = 36, FontSize = 22 },
                    new Layer { Name = "GPU", Kind = "Sensor", Sensor = "gpu.load", Unit = "%", Color = "#72EFDD", X = 170, Y = 80, Width = 130, Height = 36, FontSize = 22 },
                    new Layer { Name = "Clock", Kind = "Clock", Text = "HH:mm", Color = "#CBD5E1", X = 20, Y = 140, Width = 280, Height = 36, FontSize = 20 }
                ]
            };
            Shell.ActiveSection = NavSection.Editor;
            editorView?.BindProject();
            ForceRenderNow();
            report["simpleEditorVisible"] = await MeasurePhaseAsync(settleMs: 1000, durationMs: 4000);

            // Phase 6: Visible on Editor with complex project (Shinobi if provided, else advanced hardware template)
            Runtime.Project = (!string.IsNullOrEmpty(projectPath) && File.Exists(projectPath))
                ? Store.Import(projectPath)
                : Templates.Hardware("NOVA Probe Complex", advanced: true);
            editorView?.BindProject();
            ForceRenderNow();
            report["complexVisible"] = await MeasurePhaseAsync(settleMs: 1500, durationMs: 5000);

            // Phase 5: Animated GIF background + Editor
            AnimatedBackground.Create();
            Runtime.Project = new Project
            {
                Name = "NOVA Probe GIF",
                Background = "#0D1017",
                BackgroundAsset = AnimatedBackground.Name,
                Layers = [new Layer { Name = "CPU", Kind = "Sensor", Sensor = "cpu.load", Unit = "%", X = 20, Y = 20, Width = 140, Height = 36 }]
            };
            editorView?.BindProject();
            ForceRenderNow();
            report["animatedGifVisible"] = await MeasurePhaseAsync(settleMs: 800, durationMs: 3000);

            // Phase 6: Library view open + rapid project switches + hide/show window cycles
            Shell.ActiveSection = NavSection.Library;
            libraryView?.RefreshLibrary();
            report["libraryView"] = await MeasurePhaseAsync(settleMs: 500, durationMs: 2500);

            Stopwatch swSwitch = Stopwatch.StartNew();
            Project[] tpls = Templates.All().ToArray();
            for (int i = 0; i < 6; i++)
            {
                OpenProjectObject(Store.Clone(tpls[i % tpls.Length]), "");
            }
            swSwitch.Stop();
            report["projectSwitch6xMs"] = Math.Round(swSwitch.Elapsed.TotalMilliseconds, 1);

            Stopwatch swHideShow = Stopwatch.StartNew();
            for (int i = 0; i < 5; i++)
            {
                Hide();
                await Task.Delay(80);
                RestoreWindow();
                await Task.Delay(80);
            }
            swHideShow.Stop();
            report["hideShow5xMs"] = Math.Round(swHideShow.Elapsed.TotalMilliseconds, 1);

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
