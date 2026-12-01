using System.IO;
using System.Windows;
using FlowProxy.Core.Config;

namespace FlowProxy.App;

/// <summary>
/// Explicit process entry point wrapping WPF Application initialization and XAML resource loading in a top-level try/catch.
/// </summary>
public static class Program
{
    /// <summary>Main entry point for FlowProxy Studio.</summary>
    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            var app = new App();
            app.InitializeComponent();
            return app.Run();
        }
        catch (Exception ex)
        {
            try
            {
                Directory.CreateDirectory(AppSettings.LogsDirectory);
                string crashFile = Path.Combine(AppSettings.LogsDirectory, "crash.log");
                File.AppendAllText(crashFile, $"[{DateTimeOffset.UtcNow:O}] FATAL MAIN: {ex}{Environment.NewLine}");
            }
            catch
            {
                // Ignore logging errors
            }

            Console.Error.WriteLine(ex.ToString());
            if (!args.Contains("--smoke-test", StringComparer.OrdinalIgnoreCase))
            {
                MessageBox.Show(
                    $"خطا در اجرای اولیه برنامه:\n{ex}",
                    "FlowProxy Studio Fatal Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            return 1;
        }
    }
}
