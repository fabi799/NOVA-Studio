using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Nova.Views;

public sealed record SensorDisplayItem(
    string Id,
    string Device,
    string Type,
    string Name,
    string DisplayValue,
    string Unit,
    string State);

public partial class SensorsView : UserControl
{
    private readonly MainWindow host;
    private List<SensorDisplayItem> allItems = new();

    public SensorsView(MainWindow host)
    {
        this.host = host;
        InitializeComponent();
        ElevationBanner.Visibility = Startup.Elevated ? Visibility.Collapsed : Visibility.Visible;
        CategoryFilter.ItemsSource = new[] { "Todas las categorías", "Load", "Temperature", "Power", "Clock", "Voltage", "Memory", "Fan", "Network", "FPS" };
        CategoryFilter.SelectedIndex = 0;
        RefreshSensors();
    }

    public void RefreshSensors()
    {
        IReadOnlyList<Reading> snapshot = host.Runtime.Sensors.Snapshot;
        allItems = snapshot
            .OrderBy(r => r.Device, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Type, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .Select(r => new SensorDisplayItem(
                r.Id,
                r.Device,
                r.Type,
                r.Name,
                r.Value.HasValue ? $"{r.Value.Value:0.##} {r.Unit}".Trim() : "N/D",
                r.Unit,
                r.State))
            .ToList();
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        string query = (SearchBox?.Text ?? "").Trim();
        string? category = CategoryFilter?.SelectedItem as string;
        bool filterCat = !string.IsNullOrEmpty(category) && category != "Todas las categorías";

        IEnumerable<SensorDisplayItem> filtered = allItems;
        if (filterCat)
        {
            filtered = filtered.Where(i => string.Equals(i.Type, category, StringComparison.OrdinalIgnoreCase));
        }
        if (!string.IsNullOrEmpty(query))
        {
            filtered = filtered.Where(i =>
                i.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                i.Id.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                i.Device.Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        string? selectedId = (SensorGrid.SelectedItem as SensorDisplayItem)?.Id;
        List<SensorDisplayItem> list = filtered.ToList();
        SensorGrid.ItemsSource = list;
        if (selectedId != null)
        {
            SensorDisplayItem? match = list.FirstOrDefault(x => x.Id == selectedId);
            if (match != null)
            {
                SensorGrid.SelectedItem = match;
            }
        }
    }

    private void OnFilterChanged(object sender, EventArgs e) => ApplyFilter();

    private void OnAddSelectedSensorClick(object sender, RoutedEventArgs e)
    {
        if (SensorGrid.SelectedItem is not SensorDisplayItem item)
        {
            SafeFiles.Notice("Selecciona primero un sensor de la lista.", TimeSpan.FromSeconds(4));
            host.Shell.RefreshNotice();
            return;
        }

        host.AddSensorLayerToActiveProject(item.Id, item.Name, item.Unit);
    }
}
