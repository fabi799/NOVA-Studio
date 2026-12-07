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
}
