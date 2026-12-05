using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Nova;

public partial class MainWindow : Window
{
    public AppRuntime Runtime { get; }
    public SimulationController Simulation { get; } = new();
    public ShellViewModel Shell { get; } = new();

    private readonly DispatcherTimer tickTimer = new();
    private TrayController? tray;
    private EventWaitHandle? openSignal;
    private RegisteredWaitHandle? openRegistration;
    private bool closing;
    private bool resourcesReleased;
    private DateTime lastPolicyUtc;
    private DateTime lastAutosaveUtc;

    public MainWindow()
    {
        Runtime = new AppRuntime();
        InitializeComponent();

        string iconPath = Path.Combine(AppContext.BaseDirectory, "nova.ico");
        if (File.Exists(iconPath))
        {
            Icon = BitmapFrame.Create(new Uri(iconPath));
        }

        DataContext = Shell;
        SyncShellFromRuntime();

        Shell.SectionChanged += OnSectionChanged;
        OnSectionChanged(Shell.ActiveSection);

        InitSystemIntegration();

        tickTimer.Interval = TimeSpan.FromMilliseconds(250);
        tickTimer.Tick += OnTick;
        tickTimer.Start();
    }

    private void SyncShellFromRuntime()
    {
        Shell.ProjectTitle = Runtime.Project.Name;
        Shell.IsDirty = Runtime.Dirty;
        Shell.ResolutionText = $"{Runtime.Project.Width} × {Runtime.Project.Height}";
        Shell.DeviceStatus = Runtime.Device.Status;
        Shell.ProfileText = Runtime.Options.Profile;
        Shell.IsGaming = RuntimeState.Gaming;
        Shell.IsPaused = Runtime.Options.Paused;
        Shell.IsSimulation = Runtime.Preferences.Simulation;
        Shell.IsLightTheme = Runtime.Preferences.Light;
        Shell.RefreshNotice();
    }

    private void InitSystemIntegration()
    {
        openSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\NOVA-Studio-Open" + RuntimeState.InstanceSuffix);
        openRegistration = ThreadPool.RegisterWaitForSingleObject(
            openSignal,
            (_, _) => Dispatcher.BeginInvoke(RestoreWindow),
            null,
            -1,
            executeOnlyOnce: false);

        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        SourceInitialized += (_, _) =>
        {
            if (PresentationSource.FromVisual(this) is HwndSource source)
            {
                InstanceSignal.Allow(source.Handle);
                source.AddHook((nint h, int msg, nint w, nint l, ref bool handled) =>
                {
                    if (msg == (int)InstanceSignal.Message)
                    {
                        RestoreWindow();
                        handled = true;
                    }
                    else if (msg == 537)
                    {
                        Runtime.Device.Reconnect();
                    }
                    return IntPtr.Zero;
                });
            }
        };

        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized && Runtime.Preferences.ToTray)
            {
                Hide();
                tray?.SetVisible(true);
            }
        };

        Closing += OnWindowClosing;

        tray = new TrayController(
            Dispatcher,
            RestoreWindow,
            path =>
            {
                Runtime.SaveRecovery();
                Runtime.Project = Store.Load(path);
                Runtime.CurrentProjectPath = path;
                Runtime.History.Clear();
                Runtime.Dirty = false;
                SyncShellFromRuntime();
            },
            profile =>
            {
                Runtime.Options.Profile = profile;
                Runtime.SavePerformance();
                SyncShellFromRuntime();
            },
            () =>
            {
                Runtime.Options.ManualGaming = !Runtime.Options.ManualGaming;
                Runtime.SavePerformance();
                SyncShellFromRuntime();
            },
            () =>
            {
                Runtime.Options.Paused = !Runtime.Options.Paused;
                Runtime.SavePerformance();
                SyncShellFromRuntime();
            },
            () =>
            {
                Runtime.Options.ScreenOff = !Runtime.Options.ScreenOff;
                Runtime.SavePerformance();
                SyncShellFromRuntime();
            },
            () => Runtime.Device.Reconnect(),
            () =>
            {
                RestoreWindow();
                Shell.ActiveSection = NavSection.Settings;
            },
            () =>
            {
                closing = true;
                Close();
            },
            SafeExecute);
    }

    private void OnSectionChanged(NavSection section)
    {
        ViewHost.Content = CreatePlaceholderView(section);
    }

    private UIElement CreatePlaceholderView(NavSection section)
    {
        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(new TextBlock
        {
            Text = section.ToString(),
            Style = (Style)Application.Current.FindResource("NovaSectionTitle")
        });
        panel.Children.Add(new TextBlock
        {
            Text = "Vista modular lista para el panel dedicado de Fase 5.",
            Margin = new Thickness(0, 6, 0, 0),
            Foreground = (Brush)Application.Current.FindResource("TextSecondary")
        });
        return panel;
    }

    private void OnTick(object? sender, EventArgs e)
    {
        try
        {
            DateTime now = DateTime.UtcNow;
            RuntimeState.Visible = IsVisible && WindowState != WindowState.Minimized && !RuntimeState.Locked && !RuntimeState.Suspended;

            if ((now - lastPolicyUtc).TotalSeconds >= 2.0)
            {
                if (!RuntimeState.Testing)
                {
                    EnvironmentPolicy.Update();
                }
                lastPolicyUtc = now;
            }

            if (Simulation.UseSimulatedSensors)
            {
                Simulation.TickSensors(Runtime.Sensors, tickTimer.Interval.TotalSeconds);
            }

            if (Runtime.Dirty && !RuntimeState.Gaming && (now - lastAutosaveUtc).TotalSeconds >= 3.0)
            {
                Runtime.SaveRecovery();
                Runtime.Dirty = false;
                lastAutosaveUtc = now;
            }

            SyncShellFromRuntime();
        }
        catch (Exception ex)
        {
            Store.Log(ex);
            SafeFiles.Notice("Error en bucle de actualización: " + ex.Message);
        }
    }

    private void OnTogglePauseClick(object sender, RoutedEventArgs e)
    {
        Runtime.Options.Paused = !Runtime.Options.Paused;
        Runtime.SavePerformance();
        SyncShellFromRuntime();
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        SafeExecute(() =>
        {
            Runtime.SaveRecovery();
            if (!string.IsNullOrEmpty(Runtime.CurrentProjectPath))
            {
                Store.Save(Runtime.Project, Runtime.CurrentProjectPath);
            }
            Runtime.Dirty = false;
            SafeFiles.Notice("Diseño guardado correctamente.", TimeSpan.FromSeconds(4));
            SyncShellFromRuntime();
        });
    }

    private void OnToggleThemeClick(object sender, RoutedEventArgs e)
    {
        Runtime.Preferences.Light = !Runtime.Preferences.Light;
        ThemeManager.ApplyTheme(Application.Current, Runtime.Preferences.Light);
        Runtime.SavePreferences();
        SyncShellFromRuntime();
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock)
        {
            RuntimeState.Locked = true;
        }
        else if (e.Reason == SessionSwitchReason.SessionUnlock)
        {
            RuntimeState.Locked = false;
        }
        Runtime.Device.Notify();
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend)
        {
            RuntimeState.Suspended = true;
        }
        else if (e.Mode == PowerModes.Resume)
        {
            RuntimeState.Suspended = false;
            Dispatcher.BeginInvoke(() =>
            {
                Runtime.Sensors.RefreshIntervals();
                Runtime.Device.Reconnect();
            });
        }
        Runtime.Device.Notify();
    }

    private void RestoreWindow()
    {
        if (closing || resourcesReleased)
        {
            return;
        }
        Opacity = 1.0;
        ShowInTaskbar = true;
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private async void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (resourcesReleased)
        {
            return;
        }
        e.Cancel = true;
        if (!closing && Runtime.Preferences.ToTray)
        {
            Hide();
            return;
        }
        if (!tickTimer.IsEnabled)
        {
            return;
        }

        tickTimer.Stop();
        IsEnabled = false;
        tray?.SetStatusText("NOVA Studio · cerrando");

        // Save BEFORE releasing any resources/events so a cancelled close leaves the app 100% intact.
        try
        {
            Runtime.SaveRecovery();
            Runtime.SavePreferences();
            Runtime.SavePerformance();
        }
        catch (Exception ex)
        {
            Store.Log(ex);
            SafeFiles.Notice("No se pudieron guardar los últimos cambios: " + ex.Message);
            if (MessageBox.Show(
                    this,
                    "No se pudieron guardar todos los cambios: " + ex.Message + "\n¿Cerrar igualmente?",
                    "Error al guardar",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Exclamation) != MessageBoxResult.Yes)
            {
                closing = false;
                IsEnabled = true;
                tray?.SetStatusText("NOVA Studio");
                tickTimer.Start();
                return;
            }
        }

        openRegistration?.Unregister(null);
        openSignal?.Dispose();
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;

        try
        {
            Simulation.Dispose();
            await Runtime.DisposeAsync();
        }
        catch (Exception ex)
        {
            Store.Log(ex);
        }
        finally
        {
            tray?.Dispose();
            resourcesReleased = true;
            Close();
        }
    }

    private void SafeExecute(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Store.Log(ex);
            SafeFiles.Notice(ex.Message);
            SyncShellFromRuntime();
        }
    }
}
