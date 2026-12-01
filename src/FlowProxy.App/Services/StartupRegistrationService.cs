using Microsoft.Win32;

namespace FlowProxy.App.Services;

/// <summary>
/// Manages per-user Windows Run key startup and .fpflow file association registration.
/// </summary>
public static class StartupRegistrationService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "FlowProxyStudio";

    /// <summary>Enables or disables launching FlowProxy Studio at Windows login.</summary>
    public static void SetLaunchAtLogin(bool enabled)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                                    ?? Registry.CurrentUser.CreateSubKey(RunKeyPath);
            if (key is null)
            {
                return;
            }

            if (enabled)
            {
                string? exePath = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exePath))
                {
                    key.SetValue(AppName, $"\"{exePath}\"");
                }
            }
            else
            {
                key.DeleteValue(AppName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // Ignore registry permission issues
        }
    }

    /// <summary>Registers per-user .fpflow file association if not already registered.</summary>
    public static void EnsureFileAssociation()
    {
        try
        {
            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exePath))
            {
                return;
            }

            using RegistryKey extKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\.fpflow");
            extKey.SetValue(string.Empty, "FlowProxy.FlowFile");

            using RegistryKey progId = Registry.CurrentUser.CreateSubKey(@"Software\Classes\FlowProxy.FlowFile");
            progId.SetValue(string.Empty, "FlowProxy Flow Template");

            using RegistryKey cmdKey = Registry.CurrentUser.CreateSubKey(@"Software\Classes\FlowProxy.FlowFile\shell\open\command");
            cmdKey.SetValue(string.Empty, $"\"{exePath}\" \"%1\"");
        }
        catch
        {
            // Non-fatal
        }
    }
}
