using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace DbcWorkbench.App.Services;

public enum AppTheme
{
    Light,
    Dark,
}

public static class ThemeManager
{
    private const string LightUri = "pack://application:,,,/DBCWorkbench;component/Styles/ThemeLight.xaml";
    private const string DarkUri = "pack://application:,,,/DBCWorkbench;component/Styles/ThemeDark.xaml";

    private const int DwmwaUseImmersiveDarkModeBefore20H1 = 19;
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public static AppTheme CurrentTheme { get; private set; } = AppTheme.Light;

    public static event Action<AppTheme>? ThemeChanged;

    public static void ApplyTheme(AppTheme theme, FrameworkElement? fallbackTarget = null)
    {
        Uri nextUri = new(theme == AppTheme.Dark ? DarkUri : LightUri, UriKind.Absolute);
        var nextDict = new ResourceDictionary { Source = nextUri };

        if (Application.Current is not null)
        {
            ReplacePaletteDictionary(Application.Current.Resources.MergedDictionaries, nextDict);
            foreach (Window w in Application.Current.Windows)
            {
                ApplyWindowTitleBarTheme(w, theme);
            }
        }
        else if (fallbackTarget is not null)
        {
            ReplacePaletteDictionary(fallbackTarget.Resources.MergedDictionaries, nextDict);
        }

        if (fallbackTarget is Window targetWindow)
        {
            ApplyWindowTitleBarTheme(targetWindow, theme);
        }

        CurrentTheme = theme;
        ThemeChanged?.Invoke(theme);
    }

    public static void ApplyWindowTitleBarTheme(Window window, AppTheme theme)
    {
        ArgumentNullException.ThrowIfNull(window);
        try
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            int dark = theme == AppTheme.Dark ? 1 : 0;
            if (DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int)) != 0)
            {
                DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeBefore20H1, ref dark, sizeof(int));
            }

            // COLORREF is 0x00BBGGRR: Dark HeaderBrush=#141923 -> 0x00231914; Light HeaderBrush=#FFFFFF -> 0x00FFFFFF
            int captionColor = theme == AppTheme.Dark ? 0x00231914 : 0x00FFFFFF;
            DwmSetWindowAttribute(hwnd, DwmwaCaptionColor, ref captionColor, sizeof(int));

            // Text COLORREF: Dark TextBrush=#F1F5F9 -> 0x00F9F5F1; Light TextBrush=#0F172A -> 0x002A170F
            int textColor = theme == AppTheme.Dark ? 0x00F9F5F1 : 0x002A170F;
            DwmSetWindowAttribute(hwnd, DwmwaTextColor, ref textColor, sizeof(int));
        }
        catch
        {
            // Ignore on older OS builds without DWM caption color support
        }
    }

    private static void ReplacePaletteDictionary(IList<ResourceDictionary> dictionaries, ResourceDictionary nextDict)
    {
        for (int i = dictionaries.Count - 1; i >= 0; i--)
        {
            string? src = dictionaries[i].Source?.OriginalString;
            if (src != null && (src.Contains("ThemeLight.xaml", StringComparison.OrdinalIgnoreCase)
                                || src.Contains("ThemeDark.xaml", StringComparison.OrdinalIgnoreCase)))
            {
                dictionaries.RemoveAt(i);
            }
        }

        dictionaries.Insert(0, nextDict);
    }
}
