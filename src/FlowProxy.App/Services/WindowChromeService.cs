using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace FlowProxy.App.Services;

/// <summary>
/// Applies Windows 11 Mica backdrop, rounded corners, and dark/light theme synchronization with graceful fallback.
/// </summary>
public static class WindowChromeService
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaSystemBackdropType = 38;
    private const int DwmwcpRound = 2;
    private const int DwmsbtMainWindow = 2; // Mica

    /// <summary>Returns true if Windows is currently configured to use dark app mode.</summary>
    public static bool IsSystemDarkTheme()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            object? val = key?.GetValue("AppsUseLightTheme");
            return val is int i && i == 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Applies theme dictionary (Light/Dark) and DWM Mica/corner attributes to the window.</summary>
    public static void ApplyThemeAndBackdrop(Window window, string themeMode)
    {
        bool isDark = themeMode.Equals("Dark", StringComparison.OrdinalIgnoreCase) ||
                      (themeMode.Equals("System", StringComparison.OrdinalIgnoreCase) && IsSystemDarkTheme());

        try
        {
            ResourceDictionary appResources = Application.Current.Resources;
            ResourceDictionary? existingTheme = appResources.MergedDictionaries
                .FirstOrDefault(d => d.Source is not null &&
                                     (d.Source.OriginalString.Contains("light.xaml", StringComparison.OrdinalIgnoreCase) ||
                                      d.Source.OriginalString.Contains("dark.xaml", StringComparison.OrdinalIgnoreCase)));

            var newDict = new ResourceDictionary
            {
                Source = new Uri(
                    isDark ? "/FlowProxy.App;component/Themes/dark.xaml" : "/FlowProxy.App;component/Themes/light.xaml",
                    UriKind.Relative)
            };

            if (existingTheme is not null)
            {
                appResources.MergedDictionaries.Remove(existingTheme);
            }
            appResources.MergedDictionaries.Insert(0, newDict);
        }
        catch
        {
            // Keep default theme dictionary if swap fails
        }

        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        try
        {
            int darkVal = isDark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref darkVal, sizeof(int));

            int cornerVal = DwmwcpRound;
            DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref cornerVal, sizeof(int));

            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
            {
                int backdropVal = DwmsbtMainWindow;
                DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref backdropVal, sizeof(int));
            }
        }
        catch
        {
            // Graceful fallback on Windows 10 or older builds
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
}
