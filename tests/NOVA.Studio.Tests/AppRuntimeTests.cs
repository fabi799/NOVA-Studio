using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Resources;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Nova;

namespace NOVA.Studio.Tests;

[TestClass]
public sealed class AppRuntimeTests
{
    [TestMethod]
    public async Task AppRuntimeManagesLifecycleAndProfilesWithoutUi()
    {
        string root = TestHelpers.CreateIsolatedRoot();
        try
        {
            using AppRuntime runtime = new(portFactory: _ => new FakePort(), portDetector: () => null, startSensors: false);
            Assert.IsNotNull(runtime.Project);
            Assert.IsNotNull(runtime.Renderer);
            Assert.IsNotNull(runtime.Device);

            runtime.Project.Name = "ModularRuntime";
            runtime.SaveRecovery();
            Assert.IsTrue(File.Exists(Path.Combine(Store.Root, "autosave.json")));

            // Efficiency and Fluidity profile names work identically to legacy v4 names
            var opts = new PerformanceOptions { Profile = "Eficiencia" };
            Assert.AreEqual(2500, opts.Interval("cpu.load", "Load", gaming: false));
            Assert.AreEqual(10, opts.Fps(gaming: false));
            opts.Profile = "Fluidez";
            Assert.AreEqual(500, opts.Interval("cpu.load", "Load", gaming: false));

            await runtime.DisposeAsync();
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }

    [TestMethod]
    public void EmbeddedWpfThemeAndViewResourcesExist()
    {
        using Stream? stream = typeof(ThemeManager).Assembly.GetManifestResourceStream("NOVA.Studio.g.resources");
        Assert.IsNotNull(stream, "NOVA.Studio.g.resources manifest stream is missing.");

        HashSet<string> keys = new(StringComparer.OrdinalIgnoreCase);
        using (ResourceReader reader = new(stream))
        {
            foreach (DictionaryEntry entry in reader)
            {
                if (entry.Key is string k)
                {
                    keys.Add(k);
                }
            }
        }

        string[] required =
        {
            "themes/tokensdark.baml",
            "themes/tokenslight.baml",
            "themes/icons.baml",
            "themes/controls.baml",
            "mainwindow.baml",
            "views/homeview.baml",
            "views/editorview.baml",
            "views/libraryview.baml",
            "views/sensorsview.baml",
            "views/deviceview.baml",
            "views/settingsview.baml",
            "views/diagnosticsview.baml"
        };

        foreach (string res in required)
        {
            Assert.IsTrue(keys.Contains(res), $"Missing required embedded WPF BAML resource: {res}");
        }
    }

    [TestMethod]
    public async Task AppRuntimeReloadFromDiskUpdatesMemoryAndSaveOnCloseDoesNotOverwriteRestore()
    {
        string root = TestHelpers.CreateIsolatedRoot("nova_reload_");
        try
        {
            using AppRuntime runtime = new(portFactory: _ => new FakePort(), portDetector: () => null, startSensors: false);
            runtime.Preferences.Brightness = 42;
            runtime.Preferences.Light = true;
            RuntimeState.Options.SendHz = 6;
            runtime.Project.Name = "BackupOriginal";
            runtime.SavePreferences();
            runtime.SavePerformance();
            runtime.SaveRecovery();

            string backupDir = MigrationService.CreateBackup(root, "snap");

            // Mutate in-memory + disk state
            runtime.Preferences.Brightness = 95;
            runtime.Preferences.Light = false;
            RuntimeState.Options.SendHz = 18;
            runtime.Project.Name = "ModifiedAfterBackup";
            runtime.SavePreferences();
            runtime.SavePerformance();
            runtime.SaveRecovery();

            // Restore and reload in-memory AppRuntime
            MigrationService.RestoreBackup(root, backupDir);
            runtime.ReloadFromDisk();

            Assert.AreEqual(42, runtime.Preferences.Brightness);
            Assert.IsTrue(runtime.Preferences.Light);
            Assert.AreEqual(6, RuntimeState.Options.SendHz);
            Assert.AreEqual("BackupOriginal", runtime.Project.Name);

            // Simulate clean shutdown saving state back to disk: must NOT overwrite restored values
            runtime.SavePreferences();
            runtime.SavePerformance();
            runtime.SaveRecovery();

            Assert.AreEqual(42, Configuration.Preferences().Brightness);
            Assert.AreEqual(6, Configuration.Performance().SendHz);
            Assert.AreEqual("BackupOriginal", Store.Load(Path.Combine(root, "autosave.json")).Name);

            await runtime.DisposeAsync();
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }

    [TestMethod]
    public async Task AutosavePreservesDirtyFlagSkipsRedundantWritesAndHandlesRepeatedLifecycle()
    {
        string root = TestHelpers.CreateIsolatedRoot("nova_dirty_");
        try
        {
            for (int cycle = 0; cycle < 3; cycle++)
            {
                using AppRuntime runtime = new(portFactory: _ => new FakePort(), portDetector: () => null, startSensors: false);
                runtime.Project.Name = $"Cycle_{cycle}";
                runtime.Dirty = true;
                Assert.IsTrue(runtime.Dirty);
                Assert.IsTrue(runtime.RecoveryDirty);

                // First SaveRecovery writes autosave.json, clears RecoveryDirty, and preserves Dirty=true
                Assert.IsTrue(runtime.SaveRecovery(), "First SaveRecovery should write to disk.");
                Assert.IsFalse(runtime.RecoveryDirty, "RecoveryDirty should clear after SaveRecovery.");
                Assert.IsTrue(runtime.Dirty, "Dirty must remain true until user explicitly saves project file.");

                // Second SaveRecovery with unchanged project skips redundant disk write
                Assert.IsFalse(runtime.SaveRecovery(), "Identical project must skip redundant autosave disk write.");

                await runtime.DisposeAsync();
            }
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hWnd);

    [TestMethod]
    public void HiddenStartupCreatesHwndWithoutShowingWindowOrBlackSurface()
    {
        string root = TestHelpers.CreateIsolatedRoot("nova_hid_");
        try
        {
            RuntimeState.Testing = true;
            RuntimeState.InstanceSuffix = "-test-hid-" + Guid.NewGuid().ToString("N")[..6];
            RuntimeState.Options.StartHidden = true;
            RuntimeState.Options.SoftwareRender = true;

            TestHelpers.RunSta(() =>
            {
                System.Windows.Application app = System.Windows.Application.Current
                    ?? new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
                ThemeManager.Initialize(app, light: false);

                MainWindow win = new(startHidden: true);
                try
                {
                    nint hwnd = win.PrepareHiddenStartup();
                    Assert.AreNotEqual(IntPtr.Zero, hwnd, "Hidden startup must create Win32 HWND for InstanceSignal and WM_DEVICECHANGE.");
                    Assert.IsFalse(IsWindowVisible(hwnd), "Win32 IsWindowVisible must be false during hidden startup (no black window!).");
                    Assert.IsFalse(win.IsVisible, "WPF Window.IsVisible must be false during hidden startup.");
                    Assert.AreEqual(1.0, win.Opacity, 0.001, "Window opacity must remain 1.0 (never use Opacity=0.0 hack on non-layered window).");
                    Assert.IsFalse(RuntimeState.Visible, "RuntimeState.Visible must be false when started hidden.");
                    Assert.IsNull(win.ViewHost.Content, "HomeView should stay deferred until the user actually opens the window.");
                }
                finally
                {
                    win.Runtime.Dispose();
                    win.Close();
                }
            });
        }
        finally
        {
            RuntimeState.InstanceSuffix = "";
            RuntimeState.Testing = false;
            TestHelpers.CleanupRoot(root);
        }
    }

    [TestMethod]
    public void LaunchPolicyAndOpenSignalEventSupportHiddenStartupAndSingleInstance()
    {
        Assert.IsTrue(LaunchPolicy.Hidden(["--startup"], requested: true));
        Assert.IsFalse(LaunchPolicy.Hidden(["--startup"], requested: false));
        Assert.IsFalse(LaunchPolicy.Hidden(Array.Empty<string>(), requested: true));
        Assert.IsFalse(LaunchPolicy.RevealExisting(["--startup"]));
        Assert.IsTrue(LaunchPolicy.RevealExisting(Array.Empty<string>()));

        string evName = "Local\\NOVA-Studio-TestSignal-" + Guid.NewGuid().ToString("N")[..8];
        using System.Threading.EventWaitHandle ev = App.CreateOpenSignalEvent(evName);
        using System.Threading.EventWaitHandle opened = System.Threading.EventWaitHandle.OpenExisting(evName);
        Assert.IsTrue(opened.Set());
        Assert.IsTrue(ev.WaitOne(500));
    }

    [TestMethod]
    public void SimulatedSensorsKeepHardwareSensorDemandDormant()
    {
        string root = TestHelpers.CreateIsolatedRoot("nova_simdem_");
        try
        {
            RuntimeState.Testing = true;
            RuntimeState.InstanceSuffix = "-test-simdem-" + Guid.NewGuid().ToString("N")[..6];
            TestHelpers.RunSta(() =>
            {
                System.Windows.Application app = System.Windows.Application.Current
                    ?? new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
                ThemeManager.Initialize(app, light: false);

                MainWindow win = new(startHidden: true);
                try
                {
                    win.PrepareHiddenStartup();
                    win.Runtime.Project = Templates.Hardware("Test Sim Demand", advanced: true);
                    win.Simulation.UseSimulatedSensors = true;
                    win.RefreshSensorDemandForTest();
                    // Wait briefly for Sensors.Poll to process empty demand
                    System.Threading.Thread.Sleep(250);
                    Assert.AreEqual(0, RuntimeState.Metrics.ActiveSensors, "Hardware sensor polling demand must be 0 when simulated sensors are enabled.");
                    Assert.AreEqual(0, RuntimeState.Metrics.ActiveHardware, "LibreHardwareMonitor hardware updates must stay dormant during simulated sensors.");
                }
                finally
                {
                    win.Runtime.Dispose();
                    win.Close();
                }
            });
        }
        finally
        {
            RuntimeState.InstanceSuffix = "";
            RuntimeState.Testing = false;
            TestHelpers.CleanupRoot(root);
        }
    }
}
