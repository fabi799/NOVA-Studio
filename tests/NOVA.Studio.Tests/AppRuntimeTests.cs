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
}
