using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Nova;

namespace NOVA.Studio.Tests;

[TestClass]
public sealed class SimulationTests
{
    [TestMethod]
    public async Task VirtualScreenReconstructsFullAndDifferentialFramesPixelPerfectly()
    {
        string root = TestHelpers.CreateIsolatedRoot();
        try
        {
            RuntimeState.Options.SendHz = 30;
            RuntimeState.Options.Paused = false;
            RuntimeState.Options.ScreenOff = false;
            RuntimeState.OutputOff = false;
            RuntimeState.Suspended = false;

            using SimulationController sim = new();
            Preferences prefs = new() { Brightness = 70, Orientation = 0 };
            using Device dev = sim.CreateSimulatedDevice(prefs);

            // Render real template through the exact same Renderer used by hardware
            byte[] frame1 = null!;
            byte[] frame2 = null!;
            TestHelpers.RunSta(() =>
            {
                using Sensors sensors = new();
                sim.UseSimulatedSensors = true;
                sim.SensorSource.Scenario = SimulationScenario.Idle;
                sim.TickSensors(sensors, 0.5);

                Project proj = Templates.Hardware("SimParity");
                Renderer renderer = new();
                RenderTargetBitmap bmp1 = renderer.Render(proj, sensors);
                frame1 = Renderer.Pixels(bmp1);

                // Advance sensor simulation to Gaming to trigger partial diff updates
                sim.SensorSource.Scenario = SimulationScenario.Gaming;
                sim.TickSensors(sensors, 1.0);
                RenderTargetBitmap bmp2 = renderer.Render(proj, sensors);
                frame2 = Renderer.Pixels(bmp2);
            });

            dev.Submit((byte[])frame1.Clone(), 320, 480);
            await TestHelpers.WaitUntilAsync(() => dev.FramesSent >= 1);
            DiffComparisonResult r1 = sim.VerifyFrameParity(frame1, 320, 480);
            Assert.IsTrue(r1.ExactMatch, $"Frame 1 mismatch: {r1.MismatchedPixels}/{r1.TotalPixels}");
            Assert.IsTrue(sim.VirtualPort.ScreenOn);
            Assert.AreEqual(70, sim.VirtualPort.BrightnessPercent);

            dev.Submit((byte[])frame2.Clone(), 320, 480);
            await TestHelpers.WaitUntilAsync(() => dev.FramesSent >= 2);
            DiffComparisonResult r2 = sim.VerifyFrameParity(frame2, 320, 480);
            Assert.IsTrue(r2.ExactMatch, $"Frame 2 differential mismatch: {r2.MismatchedPixels}/{r2.TotalPixels}");
            Assert.IsTrue(sim.VirtualPort.GetPacketLog().Any(p => p.CommandCode == 197));
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }

    [TestMethod]
    public async Task SimulationHandlesDisconnectFaultInjectionAndSuspendResume()
    {
        string root = TestHelpers.CreateIsolatedRoot();
        try
        {
            RuntimeState.Options.SendHz = 30;
            RuntimeState.Suspended = false;

            using SimulationController sim = new();
            Preferences prefs = new() { Brightness = 80, Orientation = 0 };
            using Device dev = sim.CreateSimulatedDevice(prefs);

            byte[] frame = new byte[320 * 480 * 4];
            for (int i = 0; i < frame.Length; i += 4)
            {
                frame[i] = 40;
                frame[i + 1] = 120;
                frame[i + 2] = 200;
                frame[i + 3] = 255;
            }

            dev.Submit((byte[])frame.Clone(), 320, 480);
            await TestHelpers.WaitUntilAsync(() => dev.FramesSent >= 1);

            // Inject single comms error -> Device catches IOException, reconnects, and delivers next frame
            long errorsBefore = RuntimeState.Metrics.UsbErrors;
            sim.InjectCommsError();
            frame[0] = 250;
            dev.Submit((byte[])frame.Clone(), 320, 480);
            await TestHelpers.WaitUntilAsync(() => RuntimeState.Metrics.UsbErrors > errorsBefore, 4000);

            // Next frame recovers cleanly after backoff
            frame[4] = 240;
            dev.Submit((byte[])frame.Clone(), 320, 480);
            await TestHelpers.WaitUntilAsync(() => dev.FramesSent >= 2, 5000);
            Assert.IsTrue(sim.VerifyFrameParity(frame, 320, 480).ExactMatch);

            // Simulate suspend and resume
            sim.SimulatedSuspended = true;
            dev.Notify();
            await TestHelpers.WaitUntilAsync(() => dev.Status.Contains("Suspendido"), 3000);

            sim.SimulatedSuspended = false;
            dev.Notify();
            frame[8] = 180;
            dev.Submit((byte[])frame.Clone(), 320, 480);
            await TestHelpers.WaitUntilAsync(() => dev.FramesSent >= 3, 5000);
            Assert.IsTrue(sim.VerifyFrameParity(frame, 320, 480).ExactMatch);
        }
        finally
        {
            RuntimeState.Suspended = false;
            TestHelpers.CleanupRoot(root);
        }
    }

    [TestMethod]
    public void SimulatedSensorSourceCoversAllScenariosAndAnimatesSmoothly()
    {
        using Sensors sensors = new();
        sensors.SetCharts(["cpu.load", "gpu.load"]);
        SimulatedSensorSource source = new();

        foreach (SimulationScenario scenario in Enum.GetValues<SimulationScenario>())
        {
            source.Scenario = scenario;
            source.Reset();
            sensors.ApplySimulatedReadings(source.Sample(0.25));
            sensors.ApplySimulatedReadings(source.Sample(0.5));

            Reading? cpu = sensors.Get("cpu.load");
            Reading? gpu = sensors.Get("gpu.load");
            Reading? fps = sensors.Get("present.fps");
            Assert.IsNotNull(cpu?.Value, $"Missing cpu.load in {scenario}");
            Assert.IsNotNull(gpu?.Value, $"Missing gpu.load in {scenario}");
            Assert.IsNotNull(fps?.Value, $"Missing present.fps in {scenario}");
        }

        Assert.IsTrue(sensors.Trail("cpu.load").Length >= 2);
    }

    [TestMethod]
    public async Task SuspendSendsScreenOffBeforeClosingAndResumesCleanly()
    {
        string root = TestHelpers.CreateIsolatedRoot("nova_susp_");
        try
        {
            RuntimeState.Options.SendHz = 30;
            RuntimeState.Options.Paused = false;
            RuntimeState.Options.ScreenOff = false;
            RuntimeState.OutputOff = false;
            RuntimeState.Suspended = false;

            using SimulationController sim = new();
            Preferences prefs = new() { Brightness = 75, Orientation = 0 };
            using Device dev = sim.CreateSimulatedDevice(prefs);

            byte[] frame = new byte[320 * 480 * 4];
            for (int i = 0; i < frame.Length; i += 4)
            {
                frame[i] = 20;
                frame[i + 1] = 80;
                frame[i + 2] = 160;
                frame[i + 3] = 255;
            }

            dev.Submit((byte[])frame.Clone(), 320, 480);
            await TestHelpers.WaitUntilAsync(() => dev.FramesSent >= 1);
            Assert.IsTrue(sim.VirtualPort.ScreenOn);

            // Trigger Windows suspend -> Device must emit CMD 108 (SCREEN_OFF) before closing port
            sim.SimulatedSuspended = true;
            dev.Notify();
            await TestHelpers.WaitUntilAsync(() => dev.Status.Contains("Suspendido") && !sim.VirtualPort.IsOpen, 3000);
            Assert.IsFalse(sim.VirtualPort.ScreenOn, "Virtual screen must receive SCREEN_OFF (108) prior to port close on suspend.");
            Assert.IsTrue(sim.VirtualPort.GetPacketLog().Any(p => p.CommandCode == 108), "Packet log must contain CMD 108 (SCREEN_OFF).");

            // Resume -> Device reopens, sends CMD 109 (SCREEN_ON), and delivers full frame with 0 px diff
            sim.SimulatedSuspended = false;
            dev.Notify();
            frame[0] = 220;
            dev.Submit((byte[])frame.Clone(), 320, 480);
            await TestHelpers.WaitUntilAsync(() => dev.FramesSent >= 2 && sim.VirtualPort.ScreenOn, 4000);
            Assert.IsTrue(sim.VerifyFrameParity(frame, 320, 480).ExactMatch);
        }
        finally
        {
            RuntimeState.Suspended = false;
            TestHelpers.CleanupRoot(root);
        }
    }
}
