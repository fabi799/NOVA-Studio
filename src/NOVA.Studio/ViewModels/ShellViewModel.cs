using System;
using System.Collections.ObjectModel;
using System.Windows;

namespace Nova;

public sealed class ShellViewModel : ObservableObject
{
    private NavSection activeSection = NavSection.Home;
    private bool isRailCollapsed;
    private string projectTitle = "Mi pantalla";
    private bool isDirty;
    private string resolutionText = "320 × 480";
    private string deviceStatus = "Simulación";
    private string profileText = "Equilibrado";
    private bool isGaming;
    private bool isPaused;
    private bool isSimulation = true;
    private string activeNotice = "";
    private bool hasActiveNotice;
    private bool isLightTheme;

    public ObservableCollection<NavItem> NavigationItems { get; } =
    [
        new NavItem { Section = NavSection.Home, Title = "Inicio", IconKey = "IconHome", IsSelected = true },
        new NavItem { Section = NavSection.Editor, Title = "Editor", IconKey = "IconEditor" },
        new NavItem { Section = NavSection.Library, Title = "Biblioteca", IconKey = "IconLibrary" },
        new NavItem { Section = NavSection.Sensors, Title = "Sensores", IconKey = "IconSensors" },
        new NavItem { Section = NavSection.Device, Title = "Dispositivo", IconKey = "IconDevice" },
        new NavItem { Section = NavSection.Settings, Title = "Configuración", IconKey = "IconSettings" },
        new NavItem { Section = NavSection.Diagnostics, Title = "Diagnóstico", IconKey = "IconDiagnostics" }
    ];

    public NavSection ActiveSection
    {
        get => activeSection;
        set
        {
            if (SetProperty(ref activeSection, value))
            {
                foreach (NavItem item in NavigationItems)
                {
                    item.IsSelected = item.Section == value;
                }
                SectionChanged?.Invoke(value);
            }
        }
    }

    public bool IsRailCollapsed
    {
        get => isRailCollapsed;
        set
        {
            if (SetProperty(ref isRailCollapsed, value))
            {
                OnPropertyChanged(nameof(RailWidth));
                OnPropertyChanged(nameof(RailLabelVisibility));
            }
        }
    }

    public GridLength RailWidth => new(isRailCollapsed ? 56 : 196);
    public Visibility RailLabelVisibility => isRailCollapsed ? Visibility.Collapsed : Visibility.Visible;

    public string ProjectTitle
    {
        get => projectTitle;
        set => SetProperty(ref projectTitle, value);
    }

    public bool IsDirty
    {
        get => isDirty;
        set
        {
            if (SetProperty(ref isDirty, value))
            {
                OnPropertyChanged(nameof(DirtyVisibility));
            }
        }
    }

    public Visibility DirtyVisibility => isDirty ? Visibility.Visible : Visibility.Collapsed;

    public string ResolutionText
    {
        get => resolutionText;
        set => SetProperty(ref resolutionText, value);
    }

    public string DeviceStatus
    {
        get => deviceStatus;
        set => SetProperty(ref deviceStatus, value);
    }

    public string ProfileText
    {
        get => profileText;
        set => SetProperty(ref profileText, value);
    }

    public bool IsGaming
    {
        get => isGaming;
        set
        {
            if (SetProperty(ref isGaming, value))
            {
                OnPropertyChanged(nameof(GamingBadgeVisibility));
            }
        }
    }

    public Visibility GamingBadgeVisibility => isGaming ? Visibility.Visible : Visibility.Collapsed;

    public bool IsPaused
    {
        get => isPaused;
        set
        {
            if (SetProperty(ref isPaused, value))
            {
                OnPropertyChanged(nameof(PauseButtonLabel));
            }
        }
    }

    public string PauseButtonLabel => isPaused ? "Reanudar" : "Pausar";

    public bool IsSimulation
    {
        get => isSimulation;
        set
        {
            if (SetProperty(ref isSimulation, value))
            {
                OnPropertyChanged(nameof(ModeBadgeText));
            }
        }
    }

    public string ModeBadgeText => isSimulation ? "SIMULACIÓN" : "USB";

    public string ActiveNotice
    {
        get => activeNotice;
        set => SetProperty(ref activeNotice, value);
    }

    public bool HasActiveNotice
    {
        get => hasActiveNotice;
        set
        {
            if (SetProperty(ref hasActiveNotice, value))
            {
                OnPropertyChanged(nameof(NoticeVisibility));
            }
        }
    }

    public Visibility NoticeVisibility => hasActiveNotice ? Visibility.Visible : Visibility.Collapsed;

    public bool IsLightTheme
    {
        get => isLightTheme;
        set
        {
            if (SetProperty(ref isLightTheme, value))
            {
                OnPropertyChanged(nameof(ThemeButtonLabel));
            }
        }
    }

    public string ThemeButtonLabel => isLightTheme ? "Tema oscuro" : "Tema claro";

    public event Action<NavSection>? SectionChanged;

    public RelayCommand ToggleRailCommand { get; }
    public RelayCommand<NavItem> SelectNavCommand { get; }
    public RelayCommand DismissNoticeCommand { get; }

    public ShellViewModel()
    {
        ToggleRailCommand = new RelayCommand(() => IsRailCollapsed = !IsRailCollapsed);
        SelectNavCommand = new RelayCommand<NavItem>(item =>
        {
            if (item != null)
            {
                ActiveSection = item.Section;
            }
        });
        DismissNoticeCommand = new RelayCommand(() =>
        {
            SafeFiles.DismissNotice();
            RefreshNotice();
        });
    }

    public void RefreshNotice()
    {
        if (SafeFiles.ActiveNotice(out string msg))
        {
            ActiveNotice = msg;
            HasActiveNotice = true;
        }
        else
        {
            ActiveNotice = "";
            HasActiveNotice = false;
        }
    }
}
