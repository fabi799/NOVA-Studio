using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Nova.Views;

public sealed class LibraryItem : ObservableObject
{
    private BitmapSource? thumbnail;
    private bool isFavorite;

    public string Kind { get; init; } = "Project"; // Project, Template, Asset
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string Subtitle { get; init; } = "";
    public string FilePath { get; init; } = "";
    public Project? TemplateProject { get; init; }

    public BitmapSource? Thumbnail
    {
        get => thumbnail;
        set => SetProperty(ref thumbnail, value);
    }

    public bool IsFavorite
    {
        get => isFavorite;
        set
        {
            if (SetProperty(ref isFavorite, value))
            {
                OnPropertyChanged(nameof(FavoriteGlyph));
            }
        }
    }

    public string FavoriteGlyph => isFavorite ? "★" : "☆";
    public string PrimaryActionText => Kind == "Asset" ? "Usar fondo" : "Abrir";
    public Visibility ProjectOnlyVisibility => Kind == "Project" ? Visibility.Visible : Visibility.Collapsed;
    public Visibility DeletableVisibility => Kind != "Template" ? Visibility.Visible : Visibility.Collapsed;
}

public partial class LibraryView : UserControl
{
    private readonly MainWindow host;
    private readonly ObservableCollection<LibraryItem> displayed = new();
    private List<LibraryItem> allItems = new();
    private HashSet<string> favorites = new(StringComparer.OrdinalIgnoreCase);
    private string activeFilter = "All";
    private CancellationTokenSource? loadCts;

    public LibraryView(MainWindow host)
    {
        this.host = host;
        InitializeComponent();
        LibraryList.ItemsSource = displayed;
        Unloaded += (_, _) => loadCts?.Cancel();
        LoadFavorites();
        RefreshLibrary();
    }

    private string FavoritesPath => Path.Combine(Store.Root, "favorites.json");

    private void LoadFavorites()
    {
        try
        {
            if (File.Exists(FavoritesPath))
            {
                List<string>? list = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(FavoritesPath));
                if (list != null)
                {
                    favorites = new HashSet<string>(list, StringComparer.OrdinalIgnoreCase);
                }
            }
        }
        catch
        {
        }
    }

    private void SaveFavorites()
    {
        try
        {
            Store.Atomic(FavoritesPath, JsonSerializer.Serialize(favorites.ToArray()));
        }
        catch (Exception ex)
        {
            Store.Log(ex);
        }
    }

    public void RefreshLibrary()
    {
        loadCts?.Cancel();
        loadCts = new CancellationTokenSource();
        CancellationToken ct = loadCts.Token;

        List<LibraryItem> items = new();

        if (Directory.Exists(Store.Projects))
        {
            foreach (string file in Directory.GetFiles(Store.Projects, "*.json").OrderByDescending(File.GetLastWriteTimeUtc))
            {
                try
                {
                    Project p = Store.Load(file);
                    string id = "proj:" + Path.GetFileName(file);
                    items.Add(new LibraryItem
                    {
                        Kind = "Project",
                        Id = id,
                        Title = p.Name,
                        Subtitle = $"Diseño guardado · {p.Width}×{p.Height} · {p.Layers.Count} capas",
                        FilePath = file,
                        IsFavorite = favorites.Contains(id)
                    });
                }
                catch
                {
                }
            }
        }

        foreach (Project tpl in Templates.All())
        {
            string id = "tpl:" + tpl.Name;
            items.Add(new LibraryItem
            {
                Kind = "Template",
                Id = id,
                Title = tpl.Name,
                Subtitle = $"Plantilla oficial · {tpl.Width}×{tpl.Height} · {tpl.Layers.Count} capas",
                TemplateProject = tpl,
                IsFavorite = favorites.Contains(id)
            });
        }

        if (Directory.Exists(Store.Assets))
        {
            foreach (string file in Directory.GetFiles(Store.Assets))
            {
                string name = Path.GetFileName(file);
                string id = "asset:" + name;
                long kb = Math.Max(1, new FileInfo(file).Length / 1024);
                items.Add(new LibraryItem
                {
                    Kind = "Asset",
                    Id = id,
                    Title = name,
                    Subtitle = $"Recurso gráfico · {kb} KiB",
                    FilePath = file,
                    IsFavorite = favorites.Contains(id)
                });
            }
        }

        allItems = items;
        ApplyFilter();

        // Generate asset & project/template thumbnails asynchronously so Library opens immediately with real previews
        _ = Task.Run(() =>
        {
            foreach (LibraryItem item in items)
            {
                if (ct.IsCancellationRequested)
                {
                    return;
                }
                if (item.Kind == "Asset" && File.Exists(item.FilePath))
                {
                    try
                    {
                        BitmapImage bi = new();
                        bi.BeginInit();
                        bi.CacheOption = BitmapCacheOption.OnLoad;
                        bi.DecodePixelWidth = 96;
                        bi.UriSource = new Uri(item.FilePath, UriKind.Absolute);
                        bi.EndInit();
                        bi.Freeze();
                        Dispatcher.BeginInvoke(() => item.Thumbnail = bi);
                    }
                    catch
                    {
                    }
                }
                else if (item.Kind is "Project" or "Template")
                {
                    Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
                    {
                        if (ct.IsCancellationRequested) return;
                        try
                        {
                            Project? proj = item.TemplateProject ?? (File.Exists(item.FilePath) ? Store.Load(item.FilePath) : null);
                            if (proj == null) return;
                            Renderer thumbRenderer = new();
                            RenderTargetBitmap rendered = thumbRenderer.Render(proj, host.Runtime.Sensors, reuse: false);
                            rendered.Freeze();
                            item.Thumbnail = rendered;
                        }
                        catch
                        {
                        }
                    });
                }
            }
        }, ct);
    }

    private void ApplyFilter()
    {
        string q = (SearchBox?.Text ?? "").Trim();
        IEnumerable<LibraryItem> filtered = allItems;
        filtered = activeFilter switch
        {
            "Favorites" => filtered.Where(i => i.IsFavorite),
            "Templates" => filtered.Where(i => i.Kind == "Template"),
            "Assets" => filtered.Where(i => i.Kind == "Asset"),
            _ => filtered
        };
        if (!string.IsNullOrEmpty(q))
        {
            filtered = filtered.Where(i =>
                i.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                i.Subtitle.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        displayed.Clear();
        foreach (LibraryItem item in filtered)
        {
            displayed.Add(item);
        }
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private void OnFilterClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag })
        {
            activeFilter = tag;
            ApplyFilter();
        }
    }

    private void OnToggleFavoriteClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: LibraryItem item })
        {
            item.IsFavorite = !item.IsFavorite;
            if (item.IsFavorite) favorites.Add(item.Id);
            else favorites.Remove(item.Id);
            SaveFavorites();
            if (activeFilter == "Favorites") ApplyFilter();
        }
    }

    private void OnOpenItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: LibraryItem item }) return;
        if (item.Kind == "Project")
        {
            host.OpenProjectFile(item.FilePath);
        }
        else if (item.Kind == "Template" && item.TemplateProject != null)
        {
            host.OpenProjectObject(Store.Clone(item.TemplateProject), "");
        }
        else if (item.Kind == "Asset")
        {
            host.Runtime.Project.BackgroundAsset = Path.GetFileName(item.FilePath);
            host.Runtime.Dirty = true;
            host.ForceRenderNow();
            SafeFiles.Notice("Fondo aplicado al diseño activo.", TimeSpan.FromSeconds(4));
            host.Shell.RefreshNotice();
        }
    }

    private void OnDuplicateItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: LibraryItem item } && item.Kind == "Project")
        {
            Project copy = Store.Load(item.FilePath);
            copy.Name += " copia";
            string dst = Path.Combine(Store.Projects, Guid.NewGuid().ToString("N") + ".json");
            Store.Save(copy, dst);
            RefreshLibrary();
        }
    }

    private void OnExportItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: LibraryItem item } && item.Kind == "Project")
        {
            SaveFileDialog dlg = new() { Filter = "Paquete NOVA (*.nova)|*.nova", FileName = item.Title + ".nova" };
            if (dlg.ShowDialog() == true)
            {
                Store.Export(Store.Load(item.FilePath), dlg.FileName);
                SafeFiles.Notice("Proyecto exportado a .nova.", TimeSpan.FromSeconds(4));
                host.Shell.RefreshNotice();
            }
        }
    }

    private void OnDeleteItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: LibraryItem item } && File.Exists(item.FilePath))
        {
            File.Delete(item.FilePath);
            RefreshLibrary();
        }
    }

    private void OnImportNovaClick(object sender, RoutedEventArgs e)
    {
        OpenFileDialog dlg = new() { Filter = "Paquete NOVA (*.nova)|*.nova" };
        if (dlg.ShowDialog() == true)
        {
            Project imported = Store.Import(dlg.FileName);
            string dst = Path.Combine(Store.Projects, Guid.NewGuid().ToString("N") + ".json");
            Store.Save(imported, dst);
            RefreshLibrary();
            host.OpenProjectFile(dst);
        }
    }

    private void OnAddAssetClick(object sender, RoutedEventArgs e)
    {
        OpenFileDialog dlg = new() { Filter = "Imágenes y GIF|*.png;*.jpg;*.jpeg;*.gif;*.bmp" };
        if (dlg.ShowDialog() == true)
        {
            Store.AddAsset(dlg.FileName);
            RefreshLibrary();
        }
    }
}
