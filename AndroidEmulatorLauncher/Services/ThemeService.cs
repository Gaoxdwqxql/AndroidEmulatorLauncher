using System.Windows;

namespace AndroidEmulatorLauncher.Services;

public static class ThemeService
{
    public static bool IsDark { get; private set; } = true;

    public static event Action? ThemeChanged;

    public static void Apply(string theme)
    {
        IsDark = !string.Equals(theme, "Light", StringComparison.OrdinalIgnoreCase);

        var app = Application.Current;
        if (app == null) return;

        try
        {
            var asm = typeof(ThemeService).Assembly.GetName().Name;

            var iconsUri = new Uri(
                $"pack://application:,,,/{asm};component/Themes/Icons.xaml",
                UriKind.Absolute);
            var themeUri = new Uri(
                $"pack://application:,,,/{asm};component/Themes/{(IsDark ? "Dark" : "Light")}.xaml",
                UriKind.Absolute);
            var controlsUri = new Uri(
                $"pack://application:,,,/{asm};component/Themes/Controls.xaml",
                UriKind.Absolute);

            var newResources = new ResourceDictionary();
            newResources.MergedDictionaries.Add(new ResourceDictionary { Source = iconsUri });
            newResources.MergedDictionaries.Add(new ResourceDictionary { Source = themeUri });
            newResources.MergedDictionaries.Add(new ResourceDictionary { Source = controlsUri });

            app.Resources = newResources;

            foreach (Window w in app.Windows)
            {
                w.InvalidateVisual();
                w.UpdateLayout();
            }
        }
        catch
        {
            // 静默失败：保留上次主题，不崩
        }

        ThemeChanged?.Invoke();
    }

    public static void Toggle() => Apply(IsDark ? "Light" : "Dark");
}