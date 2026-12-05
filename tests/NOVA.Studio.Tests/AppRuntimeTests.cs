using System.IO;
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
}
