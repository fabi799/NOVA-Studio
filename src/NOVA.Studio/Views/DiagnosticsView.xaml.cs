using System;
using System.Windows;
using System.Windows.Controls;

namespace Nova.Views;

public partial class DiagnosticsView : UserControl
{
    private readonly MainWindow host;
    private double cpuTotal;
    private double cpuPeak;
    private int samples;
    private long prevRendered;
    private long prevSent;
    private DateTime prevTime = DateTime.UtcNow;

    public DiagnosticsView(MainWindow host)
    {
        this.host = host;
        InitializeComponent();
    }

    public void Update(Sample sample)
    {
        cpuTotal += sample.Cpu;
        cpuPeak = Math.Max(cpuPeak, sample.Cpu);
        samples++;

        DateTime now = DateTime.UtcNow;
        double dt = Math.Max(0.001, (now - prevTime).TotalSeconds);
        Metrics m = RuntimeState.Metrics;
        double renderHz = (m.Rendered - prevRendered) / dt;
        double sendHz = (m.Sent - prevSent) / dt;
        prevRendered = m.Rendered;
        prevSent = m.Sent;
        prevTime = now;

        TimeSpan up = host.Runtime.Uptime.Elapsed;
        UptimeBadge.Text = up.TotalDays >= 1.0 ? $"Uptime: {(int)up.TotalDays}d {up:hh\\:mm\\:ss}" : $"Uptime: {up:hh\\:mm\\:ss}";

        CpuValue.Text = $"{sample.Cpu:F3} %";
        CpuSub.Text = $"Media {cpuTotal / samples:F3} % · Pico {cpuPeak:F3} %";
        RamValue.Text = $"{sample.RamMiB:F1} MiB";
        RamSub.Text = $"Privada {sample.PrivateMiB:F1} MiB · GC {sample.GC0}/{sample.GC1}/{sample.GC2}";
        RateValue.Text = $"{renderHz:F1} / {sendHz:F1} Hz";
        RateSub.Text = $"Generados {m.Rendered} · Omitidos {m.RenderSkipped} · Idénticos {m.SameFrames}";
        UsbValue.Text = $"{m.UsbBytes:N0} B";
        UsbSub.Text = $"Errores USB: {m.UsbErrors} · Descartados: {m.Dropped}";

        DetailText.Text =
            $"Sensores activos: {m.ActiveSensors} · Dispositivos consultados: {m.ActiveHardware}\n" +
            $"Última consulta: {m.SensorMs:F2} ms · Render: {m.RenderMs:F2} ms · Codificación: {m.EncodeMs:F2} ms · Envío: {m.SendMs:F2} ms\n" +
            $"Caché LRU imágenes: {host.Runtime.Renderer.ImageCacheEntries} entradas ({host.Runtime.Renderer.ImageCacheBytes / 1048576.0:F2} MiB) · Hits {host.Runtime.Renderer.ImageCacheHits} / Miss {host.Runtime.Renderer.ImageCacheMisses}\n" +
            $"GPU motor máx: {sample.GpuMaxEnginePercent?.ToString("F2") ?? "N/D"} % · VRAM proceso: {sample.VramMiB?.ToString("F2") ?? "N/D"} MiB · Hilos: {sample.Threads}\n" +
            $"Estado sensores: {host.Runtime.Sensors.Status}\n" +
            $"Estado dispositivo: {host.Runtime.Device.Status} · BandDiff: {(host.Runtime.Options.BandDiff ? "ON" : "OFF")}\n" +
            $"Estado ETW: {m.FpsState}\n" +
            $"Gaming activo: {RuntimeState.Gaming} · Ventana primer plano: {(string.IsNullOrEmpty(RuntimeState.ForegroundName) ? "N/D" : RuntimeState.ForegroundName)}";
    }

    private void OnIntensiveChanged(object sender, RoutedEventArgs e)
    {
        bool intensive = IntensiveToggle.IsChecked == true;
        host.SetIntensiveDiagnostics(intensive);
    }
}
