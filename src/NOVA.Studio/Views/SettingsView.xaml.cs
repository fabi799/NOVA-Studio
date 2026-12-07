using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Nova.Views;

public partial class SettingsView : UserControl
{
    private readonly MainWindow host;
    private bool loading;
    private UpdateReleaseInfo? pendingRelease;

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

            ProfileCombo.ItemsSource = PerformanceOptions.OfficialProfiles;
            ProfileCombo.SelectedItem = PerformanceOptions.CanonicalProfile(o.Profile);

            PriorityCombo.ItemsSource = new[] { "Idle", "BelowNormal", "Normal", "AboveNormal", "High" };
            PriorityCombo.SelectedItem = o.Priority;

            RenderHzBox.Text = o.RenderHz.ToString();
            SendHzBox.Text = o.SendHz.ToString();
            GamingFpsBox.Text = o.GamingFps.ToString();
            SmoothMsBox.Text = o.SmoothMs.ToString();
            StartupDelayBox.Text = o.StartupDelay.ToString();

            AutoGamingCheck.IsChecked = o.AutoGaming;
            CaptureFpsCheck.IsChecked = o.CaptureFps;
            BandDiffCheck.IsChecked = o.BandDiff;
            SoftwareRenderCheck.IsChecked = o.SoftwareRender;
            MotherboardCheck.IsChecked = p.Motherboard;

            ToTrayCheck.IsChecked = p.ToTray;
            StartHiddenCheck.IsChecked = o.StartHidden;
            RestoreDesignCheck.IsChecked = o.RestoreDesign;
            LightThemeCheck.IsChecked = p.Light;
            AutoStartCheck.IsChecked = p.AutoStart;

            StartupStateText.Text = $"{(Startup.Elevated ? "Sesión elevada (Administrador)" : "Sesión estándar (sin elevación)")} · {Startup.State()}";
            BtnElevate.IsEnabled = !Startup.Elevated;
            StoragePathText.Text = Store.Root;

            UpdateChannelCombo.ItemsSource = new[] { "Estable", "Experimental (RC/Beta)" };
            if (UpdateChannelCombo.SelectedIndex < 0)
            {
                UpdateChannelCombo.SelectedIndex = 0;
            }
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

        if (ReferenceEquals(sender, ProfileCombo) && ProfileCombo.SelectedItem is string prof)
        {
            o.ApplyPreset(prof);
            host.Runtime.SavePerformance();
            LoadFromRuntime();
            host.NotifyStateChanged();
            return;
        }

        if (ProfileCombo.SelectedItem is string selectedProf) o.Profile = selectedProf;
        if (PriorityCombo.SelectedItem is string prio) o.Priority = prio;
        if (int.TryParse(RenderHzBox.Text, out int rhz)) o.RenderHz = Math.Clamp(rhz, PerformanceOptions.MinRenderHz, PerformanceOptions.MaxRenderHz);
        if (int.TryParse(SendHzBox.Text, out int shz)) o.SendHz = Math.Clamp(shz, PerformanceOptions.MinSendHz, PerformanceOptions.MaxSendHz);
        if (int.TryParse(GamingFpsBox.Text, out int gfps)) o.GamingFps = Math.Clamp(gfps, PerformanceOptions.MinGamingFps, PerformanceOptions.MaxGamingFps);
        if (int.TryParse(SmoothMsBox.Text, out int sms)) o.SmoothMs = Math.Clamp(sms, PerformanceOptions.MinSmoothMs, PerformanceOptions.MaxSmoothMs);
        if (int.TryParse(StartupDelayBox.Text, out int sdelay)) o.StartupDelay = Math.Clamp(sdelay, PerformanceOptions.MinStartupDelay, PerformanceOptions.MaxStartupDelay);

        o.AutoGaming = AutoGamingCheck.IsChecked == true;
        o.CaptureFps = CaptureFpsCheck.IsChecked == true;
        o.BandDiff = BandDiffCheck.IsChecked == true;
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
        try
        {
            Startup.RegisterElevated(enable);
            host.Runtime.Preferences.AutoStart = enable;
            host.Runtime.Options.ElevatedStartup = enable;
            host.Runtime.SavePreferences();
            host.Runtime.SavePerformance();
            SafeFiles.Notice(enable ? "Tarea de inicio elevado registrada." : "Inicio automático desactivado.", TimeSpan.FromSeconds(4));
        }
        catch (Exception ex)
        {
            Store.Log(ex);
            AutoStartCheck.IsChecked = !enable;
            SafeFiles.Notice("Inicio elevado: " + ex.Message, TimeSpan.FromSeconds(6));
        }
        StartupStateText.Text = $"{(Startup.Elevated ? "Sesión elevada (Administrador)" : "Sesión estándar")} · {Startup.State()}";
        host.Shell.RefreshNotice();
    }

    private void OnElevateClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Startup.Elevate();
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            SafeFiles.Notice("No se pudo reiniciar con elevación: " + ex.Message, TimeSpan.FromSeconds(5));
            host.Shell.RefreshNotice();
        }
    }

    private void OnInstallPawnIoClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Startup.InstallCpu();
            SafeFiles.Notice("Instalador de PawnIO verificado por SHA-256 iniciado.", TimeSpan.FromSeconds(5));
        }
        catch (Exception ex)
        {
            SafeFiles.Notice("PawnIO: " + ex.Message, TimeSpan.FromSeconds(6));
        }
        host.Shell.RefreshNotice();
    }

    private void OnCreateBackupClick(object sender, RoutedEventArgs e)
    {
        string backupDir = MigrationService.CreateBackup(Store.Root, "manual");
        SafeFiles.Notice("Copia de seguridad creada en " + Path.GetFileName(backupDir), TimeSpan.FromSeconds(5));
        host.Shell.RefreshNotice();
    }

    private void OnRestoreBackupClick(object sender, RoutedEventArgs e)
    {
        IReadOnlyList<string> backups = MigrationService.ListBackups(Store.Root);
        if (backups.Count == 0)
        {
            SafeFiles.Notice("No hay copias de seguridad disponibles todavía.", TimeSpan.FromSeconds(4));
            host.Shell.RefreshNotice();
            return;
        }
        string latest = backups[0];
        if (MessageBox.Show(
                $"¿Restaurar la copia de seguridad '{Path.GetFileName(latest)}'?\nSe conservarán tus archivos de respaldo.",
                "Restaurar copia de seguridad",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            MigrationService.RestoreBackup(Store.Root, latest);
            host.ReloadAfterBackupRestore();
            SafeFiles.Notice("Copia restaurada y recargada: " + Path.GetFileName(latest), TimeSpan.FromSeconds(5));
        }
        catch (Exception ex)
        {
            Store.Log(ex);
            SafeFiles.Notice("No se pudo restaurar la copia: " + ex.Message, TimeSpan.FromSeconds(6));
        }
        host.Shell.RefreshNotice();
    }

    private void OnOpenDataFolderClick(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo("explorer.exe", Store.Root) { UseShellExecute = true });
    }

    private async void OnCheckUpdatesClick(object sender, RoutedEventArgs e)
    {
        pendingRelease = null;
        BtnDownloadUpdate.IsEnabled = false;
        ReleaseChannel channel = UpdateChannelCombo.SelectedIndex == 1 ? ReleaseChannel.Experimental : ReleaseChannel.Stable;
        UpdateStatusText.Text = $"Consultando NOVA-Studio-Releases ({channel})...";
        try
        {
            SemVersion current = UpdateService.GetCurrentAppVersion(typeof(SettingsView).Assembly);
            UpdateReleaseInfo? release = await UpdateService.CheckForUpdatesAsync(current, channel);
            if (release == null)
            {
                UpdateStatusText.Text = $"NOVA Studio {current} está actualizado (canal {channel}).";
                return;
            }
            pendingRelease = release;
            string notesPreview = string.IsNullOrWhiteSpace(release.ReleaseNotes) ? "" : ("\n" + release.ReleaseNotes.Trim()[..Math.Min(160, release.ReleaseNotes.Trim().Length)]);
            UpdateStatusText.Text = $"Disponible: {release.TagName}{(release.IsPrerelease ? " [Experimental]" : " [Estable]")} · {release.AssetName ?? "sin binario"}{notesPreview}";
            BtnDownloadUpdate.IsEnabled = !string.IsNullOrWhiteSpace(release.DownloadUrl) && !string.IsNullOrWhiteSpace(release.ChecksumAssetUrl);
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = "Error consultando actualizaciones: " + ex.Message;
        }
    }

    private async void OnDownloadUpdateClick(object sender, RoutedEventArgs e)
    {
        if (pendingRelease == null) return;
        BtnDownloadUpdate.IsEnabled = false;
        UpdateStatusText.Text = $"Creando respaldo previo y verificando SHA-256 de {pendingRelease.AssetName}...";
        try
        {
            var (downloadedPath, backupDir) = await UpdateService.PrepareAndDownloadUpdateAsync(pendingRelease, Store.Root);
            UpdateStatusText.Text = $"SHA-256 verificado. Respaldo en {Path.GetFileName(backupDir)}. Archivo listo: {Path.GetFileName(downloadedPath)}";
            if (downloadedPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                Process.Start(new ProcessStartInfo(downloadedPath) { UseShellExecute = true });
            }
            else
            {
                Process.Start(new ProcessStartInfo("explorer.exe", Path.GetDirectoryName(downloadedPath)!) { UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            Store.Log(ex);
            UpdateStatusText.Text = "Actualización detenida por seguridad: " + ex.Message;
            BtnDownloadUpdate.IsEnabled = true;
        }
    }
}
