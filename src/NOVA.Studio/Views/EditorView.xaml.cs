using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Nova.Views;

public sealed record LayerListItem(string Id, string KindTag, string Name, string Flags);

public partial class EditorView : UserControl
{
    private readonly MainWindow host;
    private readonly HashSet<string> selection = new();
    private List<Layer> clipboard = new();
    private double zoom = 1.0;
    private bool syncingSelection;

    public EditorView(MainWindow host)
    {
        this.host = host;
        InitializeComponent();

        CanvasSurface.Selected = selection;
        CanvasSurface.BeginEdit = () => host.Runtime.History.Push(host.Runtime.Project);
        CanvasSurface.Changed = () =>
        {
            host.Runtime.Dirty = true;
            host.ForceRenderNow();
            RefreshInspector();
            UpdateOutOfBoundsIndicator();
        };
        CanvasSurface.SelectionChanged = () =>
        {
            RefreshLayerList();
            RefreshInspector();
        };

        BindProject();
    }

    public void BindProject()
    {
        selection.Clear();
        Project p = host.Runtime.Project;
        CanvasSurface.Project = p;
        CanvasSurface.Width = p.Width;
        CanvasSurface.Height = p.Height;
        CanvasSurface.LayoutTransform = new ScaleTransform(zoom, zoom);
        RefreshLayerList();
        RefreshInspector();
        UpdateOutOfBoundsIndicator();
    }

    public void UpdateFrame(BitmapSource? frame)
    {
        CanvasSurface.Frame = frame;
        CanvasSurface.InvalidateVisual();
    }

    private List<Layer> SelectedLayers()
        => host.Runtime.Project.Layers.Where(l => selection.Contains(l.Id)).ToList();

    private void Edit(Action mutation)
    {
        host.Runtime.History.Push(host.Runtime.Project);
        mutation();
        host.Runtime.Dirty = true;
        host.ForceRenderNow();
        RefreshLayerList();
        RefreshInspector();
        UpdateOutOfBoundsIndicator();
        host.NotifyStateChanged();
    }

    private void RefreshLayerList()
    {
        syncingSelection = true;
        try
        {
            List<Layer> layers = host.Runtime.Project.Layers;
            LayerCountText.Text = layers.Count.ToString();
            List<LayerListItem> items = layers
                .AsEnumerable()
                .Reverse()
                .Select(l => new LayerListItem(
                    l.Id,
                    l.Kind.Length > 5 ? l.Kind[..5].ToUpperInvariant() : l.Kind.ToUpperInvariant(),
                    l.Name,
                    $"{(l.Visible ? "" : "O")}{(l.Locked ? "B" : "")}{(string.IsNullOrEmpty(l.Group) ? "" : "G")}"))
                .ToList();
            LayersList.ItemsSource = items;
            LayersList.SelectedItems.Clear();
            foreach (LayerListItem item in items.Where(i => selection.Contains(i.Id)))
            {
                LayersList.SelectedItems.Add(item);
            }
        }
        finally
        {
            syncingSelection = false;
        }
    }

    private void UpdateOutOfBoundsIndicator()
    {
        int oob = CanvasSurface.CountOutOfBounds();
        if (oob > 0)
        {
            OutOfBoundsBadge.Visibility = Visibility.Visible;
            OutOfBoundsText.Text = oob == 1 ? "1 elemento fuera del lienzo" : $"{oob} elementos fuera del lienzo";
        }
        else
        {
            OutOfBoundsBadge.Visibility = Visibility.Collapsed;
        }
    }

    private void RefreshInspector()
    {
        InspectorPanel.Children.Clear();
        List<Layer> selected = SelectedLayers();
        if (selected.Count == 0)
        {
            BuildProjectInspector();
            return;
        }

        if (selected.Count > 1)
        {
            AddSectionHeader($"SELECCIÓN MÚLTIPLE ({selected.Count} CAPAS)");
            AddInfo("Usa la barra superior para alinear, agrupar, duplicar o eliminar las capas seleccionadas.");
            return;
        }

        Layer layer = selected[0];
        AddSectionHeader($"INSPECTOR · {layer.Kind.ToUpperInvariant()}");
        AddTextField("Nombre", layer.Name, v => Edit(() => layer.Name = v));

        // Geometry
        AddSectionHeader("GEOMETRÍA");
        Grid geo = new() { Margin = new Thickness(0, 0, 0, 8) };
        geo.ColumnDefinitions.Add(new ColumnDefinition());
        geo.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        geo.ColumnDefinitions.Add(new ColumnDefinition());
        geo.RowDefinitions.Add(new RowDefinition());
        geo.RowDefinitions.Add(new RowDefinition());
        geo.RowDefinitions.Add(new RowDefinition());
        AddCompactNum(geo, 0, 0, "X", layer.X, v => Edit(() => layer.X = v));
        AddCompactNum(geo, 0, 2, "Y", layer.Y, v => Edit(() => layer.Y = v));
        AddCompactNum(geo, 1, 0, "Ancho", layer.Width, v => Edit(() => layer.Width = Math.Max(4, v)));
        AddCompactNum(geo, 1, 2, "Alto", layer.Height, v => Edit(() => layer.Height = Math.Max(4, v)));
        AddCompactNum(geo, 2, 0, "Rotación", layer.Rotation, v => Edit(() => layer.Rotation = v));
        AddCompactNum(geo, 2, 2, "Opacidad", layer.Opacity, v => Edit(() => layer.Opacity = Math.Clamp(v, 0, 1)));
        InspectorPanel.Children.Add(geo);

        // Appearance
        AddSectionHeader("APARIENCIA");
        if (layer.Kind is "Text" or "Clock" or "Icon")
        {
            AddTextField(layer.Kind == "Clock" ? "Formato hora" : "Texto", layer.Text, v => Edit(() => layer.Text = v));
        }
        if (layer.Kind is "Text" or "Sensor" or "Clock" or "Gauge" or "Icon")
        {
            AddTextField("Fuente", layer.Font, v => Edit(() => layer.Font = v));
            AddNumberField("Tamaño fuente", layer.FontSize, v => Edit(() => layer.FontSize = Math.Clamp(v, 6, 200)));
            AddChoiceField("Alineación", ["Left", "Center", "Right"], layer.Align, v => Edit(() => layer.Align = v));
        }
        AddTextField("Color principal (#hex)", layer.Color, v => { if (SafeFiles.Color(v)) Edit(() => layer.Color = v); });
        AddTextField("Relleno (#hex)", layer.Fill, v => { if (SafeFiles.Color(v)) Edit(() => layer.Fill = v); });
        AddNumberField("Borde (px)", layer.Stroke, v => Edit(() => layer.Stroke = Math.Clamp(v, 0, 24)));
        AddNumberField("Radio (px)", layer.Radius, v => Edit(() => layer.Radius = Math.Clamp(v, 0, 100)));

        // Sensor binding
        if (layer.Kind is "Sensor" or "Bar" or "Gauge" or "Chart")
        {
            AddSectionHeader("VINCULACIÓN DE SENSOR");
            List<string> sensorIds = host.Runtime.Sensors.Snapshot.Select(r => r.Id).Distinct().OrderBy(x => x).ToList();
            if (!string.IsNullOrEmpty(layer.Sensor) && !sensorIds.Contains(layer.Sensor))
            {
                sensorIds.Insert(0, layer.Sensor);
            }
            AddChoiceField("Sensor", sensorIds.ToArray(), layer.Sensor, v => Edit(() => layer.Sensor = v));
            AddTextField("Formato", layer.Format, v => Edit(() => layer.Format = v));
            AddTextField("Unidad", layer.Unit, v => Edit(() => layer.Unit = v));
            AddNumberField("Máximo", layer.Maximum, v => Edit(() => layer.Maximum = Math.Max(1, v)));
        }

        // Asset picker for Image
        if (layer.Kind == "Image")
        {
            AddSectionHeader("RECURSO IMAGEN / GIF");
            Button pick = new() { Content = string.IsNullOrEmpty(layer.Asset) ? "Elegir imagen o GIF..." : $"Cambiar ({layer.Asset})", Style = (Style)Application.Current.FindResource("NovaButton") };
            pick.Click += (_, _) =>
            {
                OpenFileDialog dlg = new() { Filter = "Imágenes y GIF|*.png;*.jpg;*.jpeg;*.gif;*.bmp" };
                if (dlg.ShowDialog() == true)
                {
                    string asset = Store.AddAsset(dlg.FileName);
                    Edit(() => layer.Asset = asset);
                }
            };
            InspectorPanel.Children.Add(pick);
        }
    }

    private void BuildProjectInspector()
    {
        Project p = host.Runtime.Project;
        AddSectionHeader("PROPIEDADES DEL DISEÑO");
        AddTextField("Nombre", p.Name, v => Edit(() => p.Name = v));
        AddChoiceField("Resolución", ["320 × 480 (Vertical)", "480 × 320 (Horizontal)"], p.Width == 480 ? "480 × 320 (Horizontal)" : "320 × 480 (Vertical)", v =>
        {
            Edit(() =>
            {
                if (v.StartsWith("480")) { p.Width = 480; p.Height = 320; }
                else { p.Width = 320; p.Height = 480; }
                CanvasSurface.Width = p.Width;
                CanvasSurface.Height = p.Height;
            });
        });
        AddTextField("Color de fondo (#hex)", p.Background, v => { if (SafeFiles.Color(v)) Edit(() => p.Background = v); });

        AddSectionHeader("FONDO IMAGEN / GIF");
        WrapPanel bgActions = new();
        Button pickBg = new() { Content = "Elegir fondo...", Style = (Style)Application.Current.FindResource("NovaButton"), Margin = new Thickness(0, 0, 6, 0) };
        pickBg.Click += (_, _) =>
        {
            OpenFileDialog dlg = new() { Filter = "Imágenes y GIF|*.png;*.jpg;*.jpeg;*.gif;*.bmp" };
            if (dlg.ShowDialog() == true)
            {
                string asset = Store.AddAsset(dlg.FileName);
                Edit(() => p.BackgroundAsset = asset);
            }
        };
        Button clearBg = new() { Content = "Quitar", Style = (Style)Application.Current.FindResource("NovaToolButton") };
        clearBg.Click += (_, _) => Edit(() => p.BackgroundAsset = "");
        bgActions.Children.Add(pickBg);
        bgActions.Children.Add(clearBg);
        InspectorPanel.Children.Add(bgActions);
    }

    private void AddSectionHeader(string text)
    {
        InspectorPanel.Children.Add(new TextBlock
        {
            Text = text,
            Style = (Style)Application.Current.FindResource("NovaPanelHeader"),
            Margin = new Thickness(0, 8, 0, 4)
        });
    }

    private void AddInfo(string text)
    {
        InspectorPanel.Children.Add(new TextBlock
        {
            Text = text,
            Foreground = (Brush)Application.Current.FindResource("TextSecondary"),
            FontSize = 11.5,
            TextWrapping = TextWrapping.Wrap
        });
    }

    private void AddTextField(string label, string value, Action<string> apply)
    {
        InspectorPanel.Children.Add(new TextBlock { Text = label, FontSize = 11, Foreground = (Brush)Application.Current.FindResource("TextMuted"), Margin = new Thickness(0, 2, 0, 2) });
        TextBox tb = new() { Text = value, Style = (Style)Application.Current.FindResource("NovaTextBox"), Margin = new Thickness(0, 0, 0, 6) };
        tb.LostFocus += (_, _) => { if (tb.Text != value) apply(tb.Text); };
        tb.KeyDown += (_, e) => { if (e.Key == Key.Enter) { apply(tb.Text); e.Handled = true; } };
        InspectorPanel.Children.Add(tb);
    }

    private void AddNumberField(string label, double value, Action<double> apply)
    {
        AddTextField(label, value.ToString("0.##", CultureInfo.InvariantCulture), text =>
        {
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
            {
                apply(v);
            }
        });
    }

    private void AddCompactNum(Grid grid, int row, int col, string label, double value, Action<double> apply)
    {
        StackPanel sp = new() { Margin = new Thickness(0, 0, 0, 4) };
        sp.Children.Add(new TextBlock { Text = label, FontSize = 10.5, Foreground = (Brush)Application.Current.FindResource("TextMuted") });
        TextBox tb = new() { Text = value.ToString("0.#", CultureInfo.InvariantCulture), Style = (Style)Application.Current.FindResource("NovaTextBox") };
        tb.LostFocus += (_, _) =>
        {
            if (double.TryParse(tb.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && Math.Abs(v - value) > 0.001)
            {
                apply(v);
            }
        };
        sp.Children.Add(tb);
        Grid.SetRow(sp, row);
        Grid.SetColumn(sp, col);
        grid.Children.Add(sp);
    }

    private void AddChoiceField(string label, string[] options, string value, Action<string> apply)
    {
        InspectorPanel.Children.Add(new TextBlock { Text = label, FontSize = 11, Foreground = (Brush)Application.Current.FindResource("TextMuted"), Margin = new Thickness(0, 2, 0, 2) });
        ComboBox cb = new() { ItemsSource = options, SelectedItem = value, Style = (Style)Application.Current.FindResource("NovaComboBox"), Margin = new Thickness(0, 0, 0, 6) };
        cb.SelectionChanged += (_, _) =>
        {
            if (cb.SelectedItem is string s && s != value) apply(s);
        };
        InspectorPanel.Children.Add(cb);
    }

    private void OnLayerListSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (syncingSelection) return;
        selection.Clear();
        foreach (LayerListItem item in LayersList.SelectedItems.OfType<LayerListItem>())
        {
            selection.Add(item.Id);
        }
        CanvasSurface.InvalidateVisual();
        RefreshInspector();
    }

    private void OnAddLayerClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string kind }) return;
        Layer l = new()
        {
            Name = kind,
            Kind = kind,
            X = 24,
            Y = 24,
            Width = kind is "Gauge" ? 96 : 160,
            Height = kind is "Gauge" ? 96 : kind is "Chart" ? 64 : 36,
            Text = kind == "Clock" ? "HH:mm:ss" : kind == "Icon" ? "\uE950" : "Texto",
            Sensor = kind is "Sensor" or "Bar" or "Gauge" or "Chart" ? "cpu.load" : "",
            Unit = kind is "Sensor" or "Gauge" ? "%" : ""
        };
        Edit(() =>
        {
            host.Runtime.Project.Layers.Add(l);
            selection.Clear();
            selection.Add(l.Id);
        });
    }

    private void OnAlignClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string mode }) return;
        List<Layer> sel = SelectedLayers().Where(l => !l.Locked).ToList();
        if (sel.Count == 0) return;
        Project p = host.Runtime.Project;
        Edit(() =>
        {
            foreach (Layer l in sel)
            {
                switch (mode)
                {
                    case "Left": l.X = 0; break;
                    case "Center": l.X = Math.Round((p.Width - l.Width) / 2.0); break;
                    case "Right": l.X = p.Width - l.Width; break;
                    case "Top": l.Y = 0; break;
                    case "Middle": l.Y = Math.Round((p.Height - l.Height) / 2.0); break;
                    case "Bottom": l.Y = p.Height - l.Height; break;
                }
            }
        });
    }

    private void OnUndoClick(object sender, RoutedEventArgs e)
    {
        if (!host.Runtime.History.CanUndo) return;
        host.Runtime.Project = host.Runtime.History.Undo(host.Runtime.Project);
        host.Runtime.Renderer.Invalidate();
        BindProject();
        host.ForceRenderNow();
    }

    private void OnRedoClick(object sender, RoutedEventArgs e)
    {
        if (!host.Runtime.History.CanRedo) return;
        host.Runtime.Project = host.Runtime.History.Redo(host.Runtime.Project);
        host.Runtime.Renderer.Invalidate();
        BindProject();
        host.ForceRenderNow();
    }

    private void OnGroupClick(object sender, RoutedEventArgs e)
    {
        List<Layer> sel = SelectedLayers();
        if (sel.Count < 2) return;
        string g = Guid.NewGuid().ToString("N")[..8];
        Edit(() => { foreach (Layer l in sel) l.Group = g; });
    }

    private void OnUngroupClick(object sender, RoutedEventArgs e)
    {
        List<Layer> sel = SelectedLayers();
        if (sel.Count == 0) return;
        Edit(() => { foreach (Layer l in sel) l.Group = ""; });
    }

    private void OnDuplicateClick(object sender, RoutedEventArgs e)
    {
        List<Layer> sel = SelectedLayers();
        if (sel.Count == 0) return;
        List<Layer> copies = LayerCommands.Copies(sel, 10);
        Edit(() =>
        {
            host.Runtime.Project.Layers.AddRange(copies);
            selection.Clear();
            foreach (Layer c in copies) selection.Add(c.Id);
        });
    }

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        clipboard = SelectedLayers().Select(Store.Clone).ToList();
    }

    private void OnPasteClick(object sender, RoutedEventArgs e)
    {
        if (clipboard.Count == 0) return;
        List<Layer> copies = LayerCommands.Copies(clipboard, 12);
        Edit(() =>
        {
            host.Runtime.Project.Layers.AddRange(copies);
            selection.Clear();
            foreach (Layer c in copies) selection.Add(c.Id);
        });
    }

    private void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if (selection.Count == 0) return;
        Edit(() =>
        {
            host.Runtime.Project.Layers.RemoveAll(l => selection.Contains(l.Id) && !l.Locked);
            selection.Clear();
        });
    }

    private void OnMoveUpClick(object sender, RoutedEventArgs e) => Edit(() => LayerCommands.Reorder(host.Runtime.Project, selection, 1));
    private void OnMoveDownClick(object sender, RoutedEventArgs e) => Edit(() => LayerCommands.Reorder(host.Runtime.Project, selection, -1));

    private void OnToggleVisibleClick(object sender, RoutedEventArgs e)
        => Edit(() => { foreach (Layer l in SelectedLayers()) l.Visible = !l.Visible; });

    private void OnToggleLockClick(object sender, RoutedEventArgs e)
        => Edit(() => { foreach (Layer l in SelectedLayers()) l.Locked = !l.Locked; });

    private void OnCanvasOptionClick(object sender, RoutedEventArgs e)
    {
        CanvasSurface.Grid = GridCheck.IsChecked == true;
        CanvasSurface.Snap = SnapCheck.IsChecked == true;
        CanvasSurface.InvalidateVisual();
    }

    private void OnZoomOutClick(object sender, RoutedEventArgs e) => SetZoom(Math.Max(0.5, zoom - 0.25));
    private void OnZoomInClick(object sender, RoutedEventArgs e) => SetZoom(Math.Min(3.0, zoom + 0.25));

    private void SetZoom(double next)
    {
        zoom = next;
        ZoomText.Text = $"{(int)Math.Round(zoom * 100)}%";
        CanvasSurface.LayoutTransform = new ScaleTransform(zoom, zoom);
    }

    private void OnExportNovaClick(object sender, RoutedEventArgs e)
    {
        SaveFileDialog dlg = new() { Filter = "Paquete NOVA (*.nova)|*.nova", FileName = host.Runtime.Project.Name + ".nova" };
        if (dlg.ShowDialog() == true)
        {
            Store.Export(host.Runtime.Project, dlg.FileName);
            SafeFiles.Notice("Diseño exportado a " + Path.GetFileName(dlg.FileName), TimeSpan.FromSeconds(4));
            host.Shell.RefreshNotice();
        }
    }

    private void OnEditorPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox) return;

        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);

        if (ctrl && e.Key == Key.Z) { OnUndoClick(sender, e); e.Handled = true; }
        else if (ctrl && e.Key == Key.Y) { OnRedoClick(sender, e); e.Handled = true; }
        else if (ctrl && e.Key == Key.C) { OnCopyClick(sender, e); e.Handled = true; }
        else if (ctrl && e.Key == Key.V) { OnPasteClick(sender, e); e.Handled = true; }
        else if (ctrl && e.Key == Key.D) { OnDuplicateClick(sender, e); e.Handled = true; }
        else if (ctrl && e.Key == Key.G) { if (shift) OnUngroupClick(sender, e); else OnGroupClick(sender, e); e.Handled = true; }
        else if (ctrl && e.Key == Key.A)
        {
            selection.Clear();
            foreach (Layer l in host.Runtime.Project.Layers) selection.Add(l.Id);
            RefreshLayerList();
            CanvasSurface.InvalidateVisual();
            e.Handled = true;
        }
        else if (e.Key == Key.Delete) { OnDeleteClick(sender, e); e.Handled = true; }
        else if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            double d = shift ? 10 : 1;
            Edit(() =>
            {
                foreach (Layer l in SelectedLayers().Where(x => !x.Locked))
                {
                    if (e.Key == Key.Left) l.X -= d;
                    else if (e.Key == Key.Right) l.X += d;
                    else if (e.Key == Key.Up) l.Y -= d;
                    else if (e.Key == Key.Down) l.Y += d;
                }
            });
            e.Handled = true;
        }
    }
}
