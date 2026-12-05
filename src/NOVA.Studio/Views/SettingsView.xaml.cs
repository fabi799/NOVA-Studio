using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Nova.Views;

public partial class SettingsView : UserControl
{
    private readonly MainWindow host;
    private bool loading;

    public SettingsView(MainWindow host)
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
            PerformanceOptions o = host.Runtime.Options;

            ProfileCombo.ItemsSource = new[] { "Eficiencia", "Equilibrado", "Fluidez", "Personalizado" };
            string normalized = PerformanceOptions.IsEfficiencyProfile(o.Profile) ? "Eficiencia"
                : PerformanceOptions.IsFluidityProfile(o.Profile) ? "Fluidez"
                : o.Profile;
            ProfileCombo.SelectedItem = normalized;

            PriorityCombo.ItemsSource = new[] { "Idle", "BelowNormal", "Normal", "AboveNormal", "High" };
            PriorityCombo.SelectedItem = o.Priority;

            RenderHzBox.Text = o.RenderHz.ToString();
            SendHzBox.Text = o.SendHz.ToString();
            GamingFpsBox.Text = o.GamingFps.ToString();
            SmoothMsBox.Text = o.SmoothMs.ToString();

            AutoGamingCheck.IsChecked = o.AutoGaming;
            CaptureFpsCheck.IsChecked = o.CaptureFps;
            SoftwareRenderCheck.IsChecked = o.SoftwareRender;
            MotherboardCheck.IsChecked = p.Motherboard;

            ToTrayCheck.IsChecked = p.ToTray;
            StartHiddenCheck.IsChecked = o.StartHidden;
            RestoreDesignCheck.IsChecked = o.RestoreDesign;
            LightThemeCheck.IsChecked = p.Light;
            AutoStartCheck.IsChecked = p.AutoStart;

            StartupStateText.Text = Startup.State();
            StoragePathText.Text = Store.Root;
        }
        finally
        {
            loading = false;
        }
    }

    private void OnOptionChanged(object sender, EventArgs e)
    {
        if (loading)
        {
            return;
        }
        Preferences p = host.Runtime.Preferences;
        PerformanceOptions o = host.Runtime.Options;

        if (ProfileCombo.SelectedItem is string prof) o.Profile = prof;
        if (PriorityCombo.SelectedItem is string prio) o.Priority = prio;
        if (int.TryParse(RenderHzBox.Text, out int rhz)) o.RenderHz = Math.Clamp(rhz, 1, 60);
        if (int.TryParse(SendHzBox.Text, out int shz)) o.SendHz = Math.Clamp(shz, 1, 30);
        if (int.TryParse(GamingFpsBox.Text, out int gfps)) o.GamingFps = Math.Clamp(gfps, 1, 60);
        if (int.TryParse(SmoothMsBox.Text, out int sms)) o.SmoothMs = Math.Clamp(sms, 0, 2000);

        o.AutoGaming = AutoGamingCheck.IsChecked == true;
        o.CaptureFps = CaptureFpsCheck.IsChecked == true;
        o.SoftwareRender = SoftwareRenderCheck.IsChecked == true;
        o.StartHidden = StartHiddenCheck.IsChecked == true;
        o.RestoreDesign = RestoreDesignCheck.IsChecked == true;

        p.Motherboard = MotherboardCheck.IsChecked == true;
        p.ToTray = ToTrayCheck.IsChecked == true;
        bool wantLight = LightThemeCheck.IsChecked == true;
        if (p.Light != wantLight)
        {
            p.Light = wantLight;
            ThemeManager.ApplyTheme(Application.Current, p.Light);
        }

        host.Runtime.SavePreferences();
        host.Runtime.SavePerformance();
        host.NotifyStateChanged();
    }

    private void OnAutoStartClick(object sender, RoutedEventArgs e)
    {
        if (loading) return;
        bool enable = AutoStartCheck.IsChecked == true;
        host.Runtime.Preferences.AutoStart = enable;
        int rc = Startup.Scheduled(enable);
        StartupStateText.Text = Startup.State();
        host.Runtime.SavePreferences();
        if (rc != 0)
        {
            SafeFiles.Notice("No se pudo modificar la tarea programada (requiere instalación en Program Files o elevación).", TimeSpan.FromSeconds(6));
            host.Shell.RefreshNotice();
        }
    }

    private void OnCreateBackupClick(object sender, RoutedEventArgs e)
    {
        string backupDir = MigrationService.CreateBackup(Store.Root, "manual");
        SafeFiles.Notice("Copia de seguridad creada en " + Path.GetFileName(backupDir), TimeSpan.FromSeconds(5));
        host.Shell.RefreshNotice();
    }

    private void OnOpenDataFolderClick(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo("explorer.exe", Store.Root) { UseShellExecute = true });
    }

    private async void OnCheckUpdatesClick(object sender, RoutedEventArgs e)
    {
        UpdateStatusText.Text = "Consultando GitHub Releases...";
        try
        {
            Version current = typeof(SettingsView).Assembly.GetName().Version ?? new Version(5, 0, 0);
            UpdateReleaseInfo? release = await UpdateService.CheckForUpdatesAsync(current, ReleaseChannel.Stable);
            UpdateStatusText.Text = release == null
                ? $"NOVA Studio {current.Major}.{current.Minor}.{current.Build} está actualizado (canal estable)."
                : $"Nueva versión disponible: {release.TagName} ({release.AssetName ?? "sin instalador adjunto"}).";
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = "No se pudo consultar GitHub Releases (repositorio privado sin token o sin red): " + ex.Message;
        }
    }
}
