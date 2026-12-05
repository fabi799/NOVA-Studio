using System;
using System.Windows;

namespace Nova;

public static class ThemeManager
{
    private static ResourceDictionary? activeTokenDictionary;

    public static void Initialize(Application app, bool light)
    {
        app.Resources.MergedDictionaries.Clear();
        ApplyTheme(app, light);
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/NOVA.Studio;component/Themes/Icons.xaml", UriKind.Absolute)
        });
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/NOVA.Studio;component/Themes/Controls.xaml", UriKind.Absolute)
        });
    }

    public static void ApplyTheme(Application app, bool light)
    {
        Uri source = new(
            light
                ? "pack://application:,,,/NOVA.Studio;component/Themes/TokensLight.xaml"
                : "pack://application:,,,/NOVA.Studio;component/Themes/TokensDark.xaml",
            UriKind.Absolute);

        ResourceDictionary next = new() { Source = source };
        if (activeTokenDictionary != null)
        {
            int idx = app.Resources.MergedDictionaries.IndexOf(activeTokenDictionary);
            if (idx >= 0)
            {
                app.Resources.MergedDictionaries[idx] = next;
                activeTokenDictionary = next;
                return;
            }
        }
        app.Resources.MergedDictionaries.Insert(0, next);
        activeTokenDictionary = next;
    }
}
