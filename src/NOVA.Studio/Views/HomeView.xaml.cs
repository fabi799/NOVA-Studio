using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace Nova.Views;

public sealed record RecentProjectItem(string Name, string Path, string Meta);

public partial class HomeView : UserControl
{
    private readonly MainWindow host;

    public HomeView(MainWindow host)
    {
        this.host = host;
        InitializeComponent();
        RefreshRecent();
        RefreshStats(null);
    }

    public void UpdatePreview(BitmapSource? frame)
    {
        if (frame != null)
        {
            LivePreviewImage.Source = frame;
        }
        ActiveDesignLabel.Text = host.Runtime.Project.Name;
        PreviewMeta.Text = $"{host.Runtime.Project.Width} × {host.Runtime.Project.Height} · {host.Runtime.Project.Layers.Count} capas";
    }

    public void RefreshStats(Sample? sample)
    {
        AppRuntime rt = host.Runtime;
        DeviceStateText.Text = rt.Device.Status;
        ServiceStateText.Text = $"{rt.Sensors.Status} · Perfil {rt.Options.Profile}";
        BtnPause.Content = rt.Options.Paused ? "Reanudar" : "Pausar";
        BtnScreenOff.Content = rt.Options.ScreenOff ? "Encender pantalla" : "Apagar pantalla";
        BtnSim.Content = rt.Preferences.Simulation ? "Simulación: ON" : "Modo USB físico";

        if (sample != null)
        {
            CpuStat.Text = $"{sample.Cpu:F2} %";
            RamStat.Text = $"{sample.RamMiB:F1} MiB";
        }
        Metrics m = RuntimeState.Metrics;
        FramesStat.Text = $"{m.Sent} / {m.RenderSkipped}";
        SensorsStat.Text = $"{m.ActiveSensors}";
    }

    public void RefreshRecent()
    {
        List<RecentProjectItem> items = new();
        if (Directory.Exists(Store.Projects))
        {
            foreach (string file in Directory.GetFiles(Store.Projects, "*.json")
                         .OrderByDescending(File.GetLastWriteTimeUtc)
                         .Take(12))
            {
                try
                {
                    Project p = Store.Load(file);
                    items.Add(new RecentProjectItem(
                        p.Name,
                        file,
                        $"{p.Width}×{p.Height} · {p.Layers.Count} capas · {File.GetLastWriteTime(file):dd/MM HH:mm}"));
                }
                catch
                {
                }
            }
        }
        RecentList.ItemsSource = items;
    }

    private void OnPauseClick(object sender, RoutedEventArgs e)
    {
        host.Runtime.Options.Paused = !host.Runtime.Options.Paused;
        host.Runtime.SavePerformance();
        host.NotifyStateChanged();
    }

    private void OnScreenOffClick(object sender, RoutedEventArgs e)
    {
        host.Runtime.Options.ScreenOff = !host.Runtime.Options.ScreenOff;
        host.Runtime.SavePerformance();
        host.NotifyStateChanged();
    }

    private void OnToggleSimClick(object sender, RoutedEventArgs e)
    {
        host.Runtime.Preferences.Simulation = !host.Runtime.Preferences.Simulation;
        host.Runtime.SavePreferences();
        host.NotifyStateChanged();
    }

    private void OnOpenEditorClick(object sender, RoutedEventArgs e)
    {
        host.Shell.ActiveSection = NavSection.Editor;
    }

    private void OnOpenProjectItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path })
        {
            host.OpenProjectFile(path);
        }
    }

    private void OnRecentDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (RecentList.SelectedItem is RecentProjectItem item)
        {
            host.OpenProjectFile(item.Path);
        }
    }
}
