using System;
using System.IO.Ports;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Nova.Views;

public partial class DeviceView : UserControl
{
    private readonly MainWindow host;
    private bool loading;
    private WriteableBitmap? virtualBitmap;

    public DeviceView(MainWindow host)
    {
        this.host = host;
        InitializeComponent();
        LoadFromRuntime();
    }

    public void LoadFromRuntime()
    {
        loading = true;
        try
        {
            Preferences p = host.Runtime.Preferences;
            HardwareStatusText.Text = host.Runtime.Device.Status;

            string[] ports = new[] { "AUTO" }.Concat(SerialPort.GetPortNames().OrderBy(x => x)).Distinct().ToArray();
            PortCombo.ItemsSource = ports;
            PortCombo.SelectedItem = ports.Contains(p.Port) ? p.Port : "AUTO";

            BrightnessSlider.Value = p.Brightness;
            BrightnessValue.Text = $"{p.Brightness} %";

            OrientationCombo.ItemsSource = new[] { "0° (Vertical)", "180° (Vertical invertido)", "90° (Horizontal)", "270° (Horizontal invertido)" };
            OrientationCombo.SelectedIndex = Math.Clamp(p.Orientation, 0, 3);

            ReconnectCheck.IsChecked = p.Reconnect;
            SimulationModeCheck.IsChecked = p.Simulation;

            SimSensorsCheck.IsChecked = host.Simulation.UseSimulatedSensors;
            ScenarioCombo.ItemsSource = new[] { "Reposo", "Gaming", "Estrés", "Animación (barrido 0-100%)" };
            ScenarioCombo.SelectedIndex = (int)host.Simulation.SensorSource.Scenario;

            RefreshSimulationTelemetry();
        }
        finally
        {
            loading = false;
        }
    }

    public void RefreshSimulationTelemetry()
    {
        HardwareStatusText.Text = host.Runtime.Device.Status;
        VirtualScreenPort vp = host.Simulation.VirtualPort;
        BtnToggleVirtualUsb.Content = vp.SimulatedConnected ? "Desconectar USB virtual" : "Conectar USB virtual";
        BtnToggleSuspend.Content = host.Simulation.SimulatedSuspended ? "Reanudar sistema" : "Simular suspensión";

        SimSummaryText.Text = $"Paquetes: {vp.TotalPacketsReceived} · Regiones bitmap: {vp.TotalBitmapRegionsReceived} · Bytes: {vp.TotalBytesReceived:N0} B · Pantalla: {(vp.ScreenOn ? "ON" : "OFF")} · Brillo: {vp.BrightnessPercent}%";

        var entries = vp.GetPacketLog()
            .Reverse()
            .Take(60)
            .Select(e => $"[{e.UtcTimestamp:HH:mm:ss.fff}] CMD {e.CommandCode,3} {e.CommandName,-16} rect=({e.X},{e.Y} {e.Width}x{e.Height}) {e.PayloadBytes,7:N0} B")
            .ToArray();
        PacketLogList.ItemsSource = entries;

        byte[] bgra = vp.ReconstructBgra32();
        if (virtualBitmap == null || virtualBitmap.PixelWidth != vp.Width || virtualBitmap.PixelHeight != vp.Height)
        {
            virtualBitmap = new WriteableBitmap(vp.Width, vp.Height, 96, 96, PixelFormats.Bgra32, null);
            VirtualScreenImage.Source = virtualBitmap;
        }
        virtualBitmap.WritePixels(new Int32Rect(0, 0, vp.Width, vp.Height), bgra, vp.Width * 4, 0);
    }

    private void OnPortChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading || PortCombo.SelectedItem is not string port)
        {
            return;
        }
        host.Runtime.Preferences.Port = port;
        host.Runtime.SavePreferences();
        host.NotifyStateChanged();
    }

    private void OnBrightnessChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        int val = (int)Math.Round(e.NewValue);
        if (BrightnessValue != null)
        {
            BrightnessValue.Text = $"{val} %";
        }
        if (loading)
        {
            return;
        }
        host.Runtime.Preferences.Brightness = val;
        host.Runtime.SavePreferences();
    }

    private void OnOrientationChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading || OrientationCombo.SelectedIndex < 0)
        {
            return;
        }
        host.Runtime.Preferences.Orientation = OrientationCombo.SelectedIndex;
        host.Runtime.SavePreferences();
    }

    private void OnHardwareOptionChanged(object sender, RoutedEventArgs e)
    {
        if (loading)
        {
            return;
        }
        host.Runtime.Preferences.Reconnect = ReconnectCheck.IsChecked == true;
        host.Runtime.Preferences.Simulation = SimulationModeCheck.IsChecked == true;
        host.Runtime.SavePreferences();
        host.NotifyStateChanged();
    }

    private void OnReconnectClick(object sender, RoutedEventArgs e)
    {
        host.Runtime.Device.Reconnect();
        SafeFiles.Notice("Reconexión solicitada.", TimeSpan.FromSeconds(4));
        host.NotifyStateChanged();
    }

    private void OnSimSensorsChanged(object sender, RoutedEventArgs e)
    {
        if (loading)
        {
            return;
        }
        host.Simulation.UseSimulatedSensors = SimSensorsCheck.IsChecked == true;
        if (host.Simulation.UseSimulatedSensors)
        {
            host.Simulation.TickSensors(host.Runtime.Sensors, 0.25);
        }
        host.ForceRenderNow();
    }

    private void OnScenarioChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading || ScenarioCombo.SelectedIndex < 0)
        {
            return;
        }
        host.Simulation.SensorSource.Scenario = (SimulationScenario)ScenarioCombo.SelectedIndex;
        if (host.Simulation.UseSimulatedSensors)
        {
            host.Simulation.TickSensors(host.Runtime.Sensors, 0.25);
            host.ForceRenderNow();
        }
    }

    private void OnToggleVirtualUsbClick(object sender, RoutedEventArgs e)
    {
        host.Simulation.SimulatedUsbConnected = !host.Simulation.SimulatedUsbConnected;
        RefreshSimulationTelemetry();
    }

    private void OnInjectFaultClick(object sender, RoutedEventArgs e)
    {
        host.Simulation.InjectCommsError();
        SafeFiles.Notice("Error de escritura USB inyectado para el próximo envío simulado.", TimeSpan.FromSeconds(5));
        host.Shell.RefreshNotice();
    }

    private void OnToggleSuspendClick(object sender, RoutedEventArgs e)
    {
        host.Simulation.SimulatedSuspended = !host.Simulation.SimulatedSuspended;
        host.Runtime.Device.Notify();
        RefreshSimulationTelemetry();
    }

    private void OnVerifyFrameClick(object sender, RoutedEventArgs e)
    {
        DiffComparisonResult res = host.RunVirtualFrameVerification();
        ParityStatusText.Text = res.ExactMatch
            ? $"Paridad RGB565: 0 px diff ({res.TotalPixels:N0} px OK)"
            : $"Discrepancia: {res.MismatchedPixels:N0} / {res.TotalPixels:N0} px";
        RefreshSimulationTelemetry();
    }

    private void OnClearLogClick(object sender, RoutedEventArgs e)
    {
        host.Simulation.VirtualPort.ClearPacketLog();
        RefreshSimulationTelemetry();
    }
}
