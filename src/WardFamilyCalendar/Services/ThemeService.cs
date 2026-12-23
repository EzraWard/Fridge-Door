using WardFamilyCalendar.Models;
using Windows.Storage;
using Windows.UI;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Media;

namespace WardFamilyCalendar.Services;

internal static class ThemeService
{
    private const string ThemeKey = "Theme";

    public static ThemePreference Preference { get; private set; } = ThemePreference.Light;

    public static bool IsDark { get; private set; }

    public static ElementTheme CurrentElementTheme => IsDark ? ElementTheme.Dark : ElementTheme.Light;

    public static bool HasSavedPreference()
    {
        try
        {
            return ApplicationData.Current.LocalSettings.Values.ContainsKey(ThemeKey);
        }
        catch
        {
            return false;
        }
    }

    public static ThemePreference ReadSavedPreference()
    {
        try
        {
            if (ApplicationData.Current.LocalSettings.Values.TryGetValue(ThemeKey, out object? value) &&
                value is string text &&
                Enum.TryParse(text, ignoreCase: true, out ThemePreference preference))
            {
                return preference;
            }
        }
        catch
        {
        }

        return ThemePreference.Light;
    }

    public static void SavePreference(ThemePreference preference)
    {
        Preference = preference;
        try
        {
            ApplicationData.Current.LocalSettings.Values[ThemeKey] = preference.ToString();
        }
        catch
        {
        }
    }

    public static ApplicationTheme ResolveStartupTheme()
    {
        Preference = ReadSavedPreference();
        IsDark = ResolveDark(Preference);
        return IsDark ? ApplicationTheme.Dark : ApplicationTheme.Light;
    }

    public static bool ResolveDark(ThemePreference preference) => preference switch
    {
        ThemePreference.Dark => true,
        ThemePreference.Light => false,
        _ => IsWindowsDark()
    };

    public static bool IsWindowsDark()
    {
        try
        {
            Color background = new UISettings().GetColorValue(UIColorType.Background);
            return background.R < 128 && background.G < 128 && background.B < 128;
        }
        catch
        {
            return Application.Current.RequestedTheme == ApplicationTheme.Dark;
        }
    }

    public static bool Apply(ThemePreference preference, FrameworkElement? root)
    {
        Preference = preference;
        bool dark = ResolveDark(preference);
        bool changed = dark != IsDark;
        IsDark = dark;

        ElementTheme elementTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
        if (root != null)
        {
            root.RequestedTheme = elementTheme;
        }

        if (Window.Current?.Content is FrameworkElement windowRoot)
        {
            windowRoot.RequestedTheme = elementTheme;
        }

        ApplyTitleBar(dark);
        return changed;
    }

    public static void ApplyTitleBar(bool dark)
    {
        try
        {
            ApplicationViewTitleBar titleBar = ApplicationView.GetForCurrentView().TitleBar;
            Color background = dark ? Color.FromArgb(255, 32, 32, 32) : Color.FromArgb(255, 244, 241, 234);
            Color foreground = dark ? Colors.White : Color.FromArgb(255, 27, 26, 25);
            Color buttonHover = dark ? Color.FromArgb(255, 55, 55, 55) : Color.FromArgb(255, 227, 221, 210);
            titleBar.BackgroundColor = background;
            titleBar.ForegroundColor = foreground;
            titleBar.ButtonBackgroundColor = background;
            titleBar.ButtonForegroundColor = foreground;
            titleBar.ButtonHoverBackgroundColor = buttonHover;
            titleBar.ButtonHoverForegroundColor = foreground;
            titleBar.ButtonPressedBackgroundColor = buttonHover;
            titleBar.ButtonPressedForegroundColor = foreground;
            titleBar.ButtonInactiveBackgroundColor = background;
            titleBar.ButtonInactiveForegroundColor = dark ? Color.FromArgb(255, 160, 160, 160) : Color.FromArgb(255, 96, 94, 92);
            titleBar.InactiveBackgroundColor = background;
            titleBar.InactiveForegroundColor = titleBar.ButtonInactiveForegroundColor;
        }
        catch
        {
        }
    }

    public static Brush GetBrush(string key)
    {
        string themeKey = IsDark ? "Dark" : "Light";
        if (TryGetThemeBrush(Application.Current.Resources, themeKey, key, out Brush? brush) && brush != null)
        {
            return brush;
        }

        return (Brush)Application.Current.Resources[key];
    }

    private static bool TryGetThemeBrush(ResourceDictionary dictionary, string themeKey, string key, out Brush? brush)
    {
        brush = null;
        if (dictionary.ThemeDictionaries.TryGetValue(themeKey, out object? themeObject) &&
            themeObject is ResourceDictionary themeDictionary &&
            themeDictionary.TryGetValue(key, out object? value) &&
            value is Brush found)
        {
            brush = found;
            return true;
        }

        foreach (ResourceDictionary merged in dictionary.MergedDictionaries)
        {
            if (TryGetThemeBrush(merged, themeKey, key, out brush))
            {
                return true;
            }
        }

        return false;
    }
}
