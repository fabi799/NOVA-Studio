using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace Nova;

/// <summary>
/// Owns core application runtime state, hardware sensors, renderer, device pipeline, and recovery persistence.
/// </summary>
public sealed class AppRuntime : IAsyncDisposable, IDisposable
{
    private readonly object meterGate = new();
    private readonly object saveGate = new();
    private ProcessMeter? diagnosticMeter;
    private string? lastSavedRecoveryJson;
    private bool dirty;
    private bool disposed;

    public Preferences Preferences { get; private set; }
    public PerformanceOptions Options => RuntimeState.Options;
    public Project Project { get; set; }
    public string CurrentProjectPath { get; set; } = "";
    public bool Dirty
    {
        get => dirty;
        set
        {
            dirty = value;
            if (value)
            {
                RecoveryDirty = true;
            }
        }
    }
    public bool RecoveryDirty { get; set; }
    public Sensors Sensors { get; }
    public Renderer Renderer { get; }
    public ThumbnailService Thumbnails { get; } = new();
    public History History { get; }
    public Device Device { get; private set; }
    public Stopwatch Uptime { get; } = Stopwatch.StartNew();

    public AppRuntime(Func<string, IScreenPort>? portFactory = null, Func<string?>? portDetector = null, bool startSensors = true)
    {
        MigrationService.MigrateIfNeeded(Store.Root);
        Preferences = Configuration.Preferences();
        if (RuntimeState.Testing)
        {
            Preferences.Simulation = !RuntimeState.PhysicalTest;
        }
        if (LaunchPolicy.IsStartup(Environment.GetCommandLineArgs()) && !RuntimeState.Options.AutoConnect)
        {
            Preferences.Simulation = true;
        }

        Project = LoadInitialProject();
        Sensors = new Sensors { Interval = Preferences.SensorMs };
        if (startSensors)
        {
            Sensors.Start(Preferences.Motherboard);
        }

        Renderer = new Renderer { AsyncGifLoading = true };
        History = new History();
        Device = new Device(Preferences, portFactory, portDetector);
    }

    private static Project LoadInitialProject()
    {
        try
        {
            string autosave = Path.Combine(Store.Root, "autosave.json");
            if (File.Exists(autosave) && RuntimeState.Options.RestoreDesign)
            {
                try
                {
                    return Store.Load(autosave);
                }
                catch
                {
                    if (File.Exists(autosave + ".bak"))
                    {
                        return Store.Load(autosave + ".bak");
                    }
                    throw;
                }
            }
        }
        catch (Exception ex)
        {
            Store.Log(ex);
        }
        return Templates.Hardware("Mi pantalla");
    }

    public ProcessMeter AcquireDiagnosticMeter(bool enableGpuCounters)
    {
        lock (meterGate)
        {
            if (diagnosticMeter == null)
            {
                diagnosticMeter = new ProcessMeter(enableGpuCounters);
            }
            return diagnosticMeter;
        }
    }

    public void ResetDiagnosticMeter()
    {
        lock (meterGate)
        {
            diagnosticMeter?.Dispose();
            diagnosticMeter = null;
        }
    }

    public bool SaveRecovery()
    {
        lock (saveGate)
        {
            string autosavePath = Path.Combine(Store.Root, "autosave.json");
            Store.Validate(Project);
            string serialized = Store.Serialize(Project);
            if (string.Equals(serialized, lastSavedRecoveryJson, StringComparison.Ordinal) && File.Exists(autosavePath))
            {
                RecoveryDirty = false;
                return false;
            }
            Store.Atomic(autosavePath, serialized);
            lastSavedRecoveryJson = serialized;
            RecoveryDirty = false;
            return true;
        }
    }

    public void SavePreferences()
    {
        lock (saveGate)
        {
            Configuration.Normalize(Preferences);
            Sensors.Interval = Preferences.SensorMs;
            Store.Atomic(Path.Combine(Store.Root, "settings.json"), Store.Serialize(Preferences));
            Device.Settings = Preferences;
            Device.Notify();
        }
    }

    public void SavePerformance()
    {
        lock (saveGate)
        {
            Configuration.Normalize(RuntimeState.Options);
            RuntimeState.PublishOptions();
            Sensors.RefreshIntervals();
            Store.Atomic(Path.Combine(Store.Root, "performance.json"), Store.Serialize(RuntimeState.Options));
            EnvironmentPolicy.Priority();
            Device.Notify();
        }
    }

    /// <summary>
    /// Reloads Preferences, PerformanceOptions, and active Project from disk (e.g. after MigrationService.RestoreBackup)
    /// so in-memory state matches restored files and clean shutdown never overwrites them.
    /// </summary>
    public void ReloadFromDisk()
    {
        lock (saveGate)
        {
            Preferences = Configuration.Preferences();
            RuntimeState.Options = Configuration.Performance();
            RuntimeState.PublishOptions();
            Project = LoadInitialProject();
            CurrentProjectPath = "";
            Dirty = false;
            RecoveryDirty = false;
            lastSavedRecoveryJson = null;
            History.Clear();
            Renderer.Invalidate();
            Sensors.Interval = Preferences.SensorMs;
            Sensors.RefreshIntervals();
            Device.Settings = Preferences;
            Device.Reconnect();
            EnvironmentPolicy.Priority();
        }
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        lock (meterGate)
        {
            diagnosticMeter?.Dispose();
            diagnosticMeter = null;
        }
        Thumbnails.Clear();
        Device.Dispose();
        Sensors.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        lock (meterGate)
        {
            diagnosticMeter?.Dispose();
            diagnosticMeter = null;
        }
        Thumbnails.Clear();
        await Task.WhenAll(Task.Run(Device.Dispose), Task.Run(Sensors.Dispose)).ConfigureAwait(false);
    }
}
