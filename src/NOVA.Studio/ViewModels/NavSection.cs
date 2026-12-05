namespace Nova;

public enum NavSection
{
    Home,
    Editor,
    Library,
    Sensors,
    Device,
    Settings,
    Diagnostics
}

public sealed class NavItem : ObservableObject
{
    private bool isSelected;

    public NavSection Section { get; init; }
    public string Title { get; init; } = "";
    public string IconKey { get; init; } = "IconHome";

    public bool IsSelected
    {
        get => isSelected;
        set => SetProperty(ref isSelected, value);
    }
}
