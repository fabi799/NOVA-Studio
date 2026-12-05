using System;

namespace Nova;

/// <summary>
/// Coordinates VirtualScreenPort and SimulatedSensorSource using the exact same Device/Protocol pipeline as physical hardware.
/// </summary>
public sealed class SimulationController : IDisposable
{
    public VirtualScreenPort VirtualPort { get; } = new();
    public SimulatedSensorSource SensorSource { get; } = new();

    public bool UseSimulatedSensors { get; set; }
    public bool SimulatedUsbConnected
    {
        get => VirtualPort.SimulatedConnected;
        set => VirtualPort.SimulatedConnected = value;
    }

    public bool SimulatedSuspended
    {
        get => RuntimeState.Suspended;
        set => RuntimeState.Suspended = value;
    }

    public Device CreateSimulatedDevice(Preferences preferences)
    {
        Preferences virtualPrefs = Store.Clone(preferences);
        virtualPrefs.Simulation = false;
        virtualPrefs.Port = "SIM-USB0";
        return new Device(
            virtualPrefs,
            _ => VirtualPort,
            () => VirtualPort.SimulatedConnected ? "SIM-USB0" : null);
    }

    public void InjectCommsError() => VirtualPort.InjectNextWriteError = true;

    public void TickSensors(Sensors sensors, double deltaSeconds)
    {
        if (!UseSimulatedSensors)
        {
            return;
        }
        sensors.ApplySimulatedReadings(SensorSource.Sample(deltaSeconds));
    }

    public DiffComparisonResult VerifyFrameParity(byte[] renderedBgra, int width, int height)
    {
        return VirtualPort.CompareAgainstRenderedBgra(renderedBgra, width, height);
    }

    public void Dispose()
    {
        VirtualPort.Dispose();
    }
}
