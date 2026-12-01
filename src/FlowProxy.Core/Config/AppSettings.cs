using System.Text.Json;
using System.Text.Json.Serialization;

namespace FlowProxy.Core.Config;

/// <summary>
/// Application-wide configuration persisted under %LOCALAPPDATA%\FlowProxy\config.json.
/// </summary>
public sealed class AppSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    /// <summary>Current configuration schema version.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Schema version of the persisted configuration.</summary>
    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>Global maximum concurrent browser workers.</summary>
    public int GlobalConcurrency { get; set; } = 12;

    /// <summary>Maximum concurrent browser workers per target host.</summary>
    public int PerHostConcurrency { get; set; } = 3;

    /// <summary>Minimum proxy score required to enter the Ready state.</summary>
    public int ReadyScoreThreshold { get; set; } = 40;

    /// <summary>Minimum ready proxy count before raising a pool collapse alert.</summary>
    public int PoolCollapseThreshold { get; set; } = 10;

    /// <summary>Proxy revalidation interval in minutes.</summary>
    public int RevalidateIntervalMinutes { get; set; } = 15;

    /// <summary>Cooldown duration in seconds after leasing a proxy.</summary>
    public int ProxyCooldownSeconds { get; set; } = 90;

    /// <summary>Maximum retries for network-class errors using a fresh proxy.</summary>
    public int MaxNetworkRetries { get; set; } = 3;

    /// <summary>Maximum retries for selector-class errors on the same proxy.</summary>
    public int MaxSelectorRetries { get; set; } = 1;

    /// <summary>Number of runs after which a browser instance is recycled.</summary>
    public int BrowserRecycleAfterRuns { get; set; } = 40;

    /// <summary>Per-worker memory ceiling in megabytes before watchdog termination.</summary>
    public int WorkerMemoryCapMb { get; set; } = 1024;

    /// <summary>Whether browsers launch in headless mode.</summary>
    public bool Headless { get; set; } = true;

    /// <summary>Whether to capture screenshots at the end of each stage.</summary>
    public bool CaptureScreenshots { get; set; } = true;

    /// <summary>Behaviour intensity multiplier (0.2 to 2.0).</summary>
    public double BehaviourIntensity { get; set; } = 1.0;

    /// <summary>Whether to minimize to tray instead of exiting when closing or minimizing.</summary>
    public bool MinimizeToTray { get; set; } = true;

    /// <summary>Whether to continue running in tray when minimized.</summary>
    public bool RunInTray { get; set; } = true;

    /// <summary>Whether to launch FlowProxy Studio at Windows login.</summary>
    public bool LaunchAtLogin { get; set; }

    /// <summary>Theme preference: System, Light, or Dark.</summary>
    public string ThemeMode { get; set; } = "System";

    /// <summary>Optional custom GeoLite2-City.mmdb path; defaults to DataDirectory\GeoLite2-City.mmdb.</summary>
    public string? GeoIpDatabasePath { get; set; }

    /// <summary>Optional custom GeoLite2-ASN.mmdb path; defaults to DataDirectory\GeoLite2-ASN.mmdb.</summary>
    public string? GeoIpAsnDatabasePath { get; set; }

    /// <summary>Salt used for deterministic profile seeding.</summary>
    public string ProfileSalt { get; set; } = "FlowProxy-v1-Salt"; //DEFAULT

    /// <summary>Saved main window width.</summary>
    public double WindowWidth { get; set; } = 1360;

    /// <summary>Saved main window height.</summary>
    public double WindowHeight { get; set; } = 860;

    /// <summary>Saved main window left position, or null to center on screen.</summary>
    public double? WindowLeft { get; set; }

    /// <summary>Saved main window top position, or null to center on screen.</summary>
    public double? WindowTop { get; set; }

    /// <summary>Whether the main window was maximized.</summary>
    public bool WindowMaximized { get; set; }

    /// <summary>Gets the root data directory under %LOCALAPPDATA%\FlowProxy.</summary>
    [JsonIgnore]
    public static string DataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FlowProxy");

    /// <summary>Gets the SQLite database file path.</summary>
    [JsonIgnore]
    public static string DatabasePath => Path.Combine(DataDirectory, "flowproxy.db");

    /// <summary>Gets the logs directory path.</summary>
    [JsonIgnore]
    public static string LogsDirectory => Path.Combine(DataDirectory, "logs");

    /// <summary>Gets the browser profiles directory path.</summary>
    [JsonIgnore]
    public static string ProfilesDirectory => Path.Combine(DataDirectory, "profiles");

    /// <summary>Gets the screenshots directory path.</summary>
    [JsonIgnore]
    public static string ScreenshotsDirectory => Path.Combine(DataDirectory, "screenshots");

    /// <summary>Gets the config file path.</summary>
    [JsonIgnore]
    public static string ConfigFilePath => Path.Combine(DataDirectory, "config.json");

    /// <summary>Ensures all required local application directories exist.</summary>
    public static void EnsureDirectories()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(LogsDirectory);
        Directory.CreateDirectory(ProfilesDirectory);
        Directory.CreateDirectory(ScreenshotsDirectory);
    }

    /// <summary>Loads settings from disk or returns defaults if not present.</summary>
    public static AppSettings Load()
    {
        try
        {
            EnsureDirectories();
            if (!File.Exists(ConfigFilePath))
            {
                var created = new AppSettings();
                created.Save();
                return created;
            }

            string json = File.ReadAllText(ConfigFilePath);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            if (settings.SchemaVersion < CurrentSchemaVersion)
            {
                settings.SchemaVersion = CurrentSchemaVersion;
                settings.Save();
            }
            return settings;
        }
        catch
        {
            var fallback = new AppSettings();
            fallback.Save();
            return fallback;
        }
    }

    /// <summary>Persists settings atomically to config.json.</summary>
    public void Save()
    {
        try
        {
            EnsureDirectories();
            string tempPath = ConfigFilePath + ".tmp";
            string json = JsonSerializer.Serialize(this, JsonOptions);
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, ConfigFilePath, overwrite: true);
        }
        catch
        {
            // Ignore transient file lock errors during config save
        }
    }
}
