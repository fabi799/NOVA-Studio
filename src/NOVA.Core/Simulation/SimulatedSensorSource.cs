using System;
using System.Collections.Generic;

namespace Nova;

public enum SimulationScenario
{
    Idle,
    Gaming,
    Stress,
    WaveAnimation
}

/// <summary>
/// Deterministic, scripted sensor value generator for hardware-free simulation and animation testing.
/// </summary>
public sealed class SimulatedSensorSource
{
    private double elapsedSeconds;

    public SimulationScenario Scenario { get; set; } = SimulationScenario.Gaming;

    public void Reset(double startSeconds = 0.0) => elapsedSeconds = startSeconds;

    public IReadOnlyList<Reading> Sample(double deltaSeconds)
    {
        elapsedSeconds += Math.Max(0.0, deltaSeconds);
        double t = elapsedSeconds;
        double wave = 0.5 + 0.5 * Math.Sin(t * 1.4);
        double fastWave = 0.5 + 0.5 * Math.Sin(t * 3.1);

        (double cpuLoad, double cpuTemp, double cpuPower, double cpuClock,
         double gpuLoad, double gpuTemp, double gpuPower, double gpuClock, double gpuVram,
         double ramLoad, double ramUsed, double fps) = Scenario switch
        {
            SimulationScenario.Idle => (
                6.0 + 4.0 * wave, 36.0 + 2.0 * wave, 18.0 + 4.0 * wave, 2600.0 + 400.0 * wave,
                3.0 + 3.0 * wave, 34.0 + 1.5 * wave, 14.0 + 3.0 * wave, 600.0 + 150.0 * wave, 1450.0 + 80.0 * wave,
                34.0 + 1.5 * wave, 10.9 + 0.4 * wave, 60.0),

            SimulationScenario.Gaming => (
                52.0 + 22.0 * wave, 64.0 + 8.0 * wave, 82.0 + 18.0 * wave, 4850.0 + 250.0 * wave,
                84.0 + 14.0 * fastWave, 69.0 + 6.0 * wave, 225.0 + 45.0 * fastWave, 2580.0 + 140.0 * wave, 7420.0 + 380.0 * wave,
                61.0 + 4.0 * wave, 19.5 + 1.2 * wave, 118.0 + 28.0 * fastWave),

            SimulationScenario.Stress => (
                96.0 + 4.0 * fastWave, 86.0 + 5.0 * wave, 142.0 + 12.0 * wave, 5100.0 + 100.0 * wave,
                98.0 + 2.0 * fastWave, 81.0 + 4.0 * wave, 310.0 + 20.0 * wave, 2720.0 + 60.0 * wave, 10850.0 + 250.0 * wave,
                88.0 + 3.0 * wave, 28.1 + 0.9 * wave, 72.0 + 10.0 * wave),

            _ => ( // WaveAnimation: full 0-100% sweep to test bars, gauges, charts & color rules
                5.0 + 95.0 * wave, 30.0 + 65.0 * wave, 15.0 + 135.0 * wave, 1800.0 + 3400.0 * wave,
                5.0 + 95.0 * fastWave, 30.0 + 60.0 * fastWave, 20.0 + 280.0 * fastWave, 800.0 + 2000.0 * fastWave, 1024.0 + 10240.0 * wave,
                15.0 + 80.0 * wave, 4.8 + 25.6 * wave, 24.0 + 216.0 * fastWave)
        };

        double frameMs = fps > 0.1 ? 1000.0 / fps : 0.0;
        return
        [
            Make("cpu.load", "Carga CPU", "CPU Simulada", "Load", "%", cpuLoad),
            Make("cpu.temp", "Temperatura CPU", "CPU Simulada", "Temperature", "°C", cpuTemp),
            Make("cpu.power", "Potencia CPU", "CPU Simulada", "Power", "W", cpuPower),
            Make("cpu.clock", "Frecuencia CPU", "CPU Simulada", "Clock", "MHz", cpuClock),
            Make("cpu.voltage", "Voltaje CPU", "CPU Simulada", "Voltage", "V", 1.12 + 0.22 * wave),
            Make("gpu.load", "Carga GPU", "GPU Simulada", "Load", "%", gpuLoad),
            Make("gpu.temp", "Temperatura GPU", "GPU Simulada", "Temperature", "°C", gpuTemp),
            Make("gpu.power", "Potencia GPU", "GPU Simulada", "Power", "W", gpuPower),
            Make("gpu.clock", "Frecuencia GPU", "GPU Simulada", "Clock", "MHz", gpuClock),
            Make("gpu.voltage", "Voltaje GPU", "GPU Simulada", "Voltage", "V", 0.88 + 0.18 * fastWave),
            Make("gpu.vram", "Memoria VRAM", "GPU Simulada", "Memory", "MB", gpuVram),
            Make("gpu.fan", "Ventilador GPU", "GPU Simulada", "Fan", "RPM", 900.0 + 1700.0 * (gpuTemp - 30.0) / 60.0),
            Make("system.ram.load", "Uso de RAM", "Memoria Simulada", "Load", "%", ramLoad),
            Make("system.ram.used", "RAM utilizada", "Memoria Simulada", "Memory", "GB", ramUsed),
            Make("system.net.down", "Descarga Red", "Red Simulada", "Network", "MB/s", 2.5 + 18.0 * fastWave),
            Make("system.net.up", "Subida Red", "Red Simulada", "Network", "MB/s", 0.6 + 4.5 * wave),
            Make("present.fps", "FPS en primer plano (Sim)", "ETW Simulado", "FPS", "FPS", fps),
            Make("present.ms", "Frametime (Sim)", "ETW Simulado", "FPS", "ms", frameMs)
        ];
    }

    private static Reading Make(string id, string name, string device, string type, string unit, double value)
    {
        return new Reading(id, name, device, type, unit, Math.Round(value, 2))
        {
            State = "Simulado"
        };
    }
}
