using System;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace AudioRoute
{
    public static class SettingsManager
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppRunName = "AudioRoute";

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        public static string? OverrideDataDir { get; set; }

        private static string PortableDir =>
            !string.IsNullOrWhiteSpace(OverrideDataDir)
                ? OverrideDataDir!
                : (Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory);

        public static string ActiveSettingsPath => Path.Combine(PortableDir, "audioroute-settings.json");

        public static WidgetSettings Load()
        {
            try
            {
                string path = ActiveSettingsPath;
                if (!File.Exists(path)) return new WidgetSettings();
                string json = File.ReadAllText(path);
                var settings = JsonSerializer.Deserialize<WidgetSettings>(json, JsonOptions);
                if (settings == null) return new WidgetSettings();
                settings.ThemePreference = NormalizeThemePreference(settings.ThemePreference);
                settings.WidthDip = (double.IsNaN(settings.WidthDip) || double.IsInfinity(settings.WidthDip) || settings.WidthDip <= 0)
                    ? 380.0
                    : Math.Clamp(settings.WidthDip, 340.0, 760.0);
                if (settings.CustomHeightDip.HasValue)
                {
                    double ch = settings.CustomHeightDip.Value;
                    settings.CustomHeightDip = (double.IsNaN(ch) || double.IsInfinity(ch) || ch <= 0)
                        ? null
                        : Math.Max(220.0, ch);
                }
                settings.HiddenOutputIds ??= new System.Collections.Generic.List<string>();
                settings.HiddenInputIds ??= new System.Collections.Generic.List<string>();
                settings.OutputOrder ??= new System.Collections.Generic.List<string>();
                settings.InputOrder ??= new System.Collections.Generic.List<string>();
                settings.DeviceAliases = settings.DeviceAliases == null
                    ? new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    : new System.Collections.Generic.Dictionary<string, string>(settings.DeviceAliases, StringComparer.OrdinalIgnoreCase);
                settings.PinnedApps ??= new System.Collections.Generic.List<FocusAppConfig>();
                UpgradePinnedFlags(settings.PinnedApps);
                settings.MonitorScalePercent = settings.MonitorScalePercent == null
                    ? new System.Collections.Generic.Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                    : new System.Collections.Generic.Dictionary<string, int>(settings.MonitorScalePercent, StringComparer.OrdinalIgnoreCase);
                return settings;
            }
            catch
            {
                return new WidgetSettings();
            }
        }

        /// <summary>Lists saved before the icon row existed keep their first app as a pinned card; the rest become icons.</summary>
        internal static void UpgradePinnedFlags(System.Collections.Generic.List<FocusAppConfig> apps)
        {
            bool oldList = apps.TrueForAll(a => a.Pinned == null);
            for (int i = 0; i < apps.Count; i++)
                apps[i].Pinned ??= oldList && i == 0;
        }

        public static string NormalizeThemePreference(string? preference)
        {
            if (string.Equals(preference, "Dark", StringComparison.OrdinalIgnoreCase)) return "Dark";
            if (string.Equals(preference, "Light", StringComparison.OrdinalIgnoreCase)) return "Light";
            return "Auto";
        }

        private static readonly object SaveLock = new object();

        public static void Save(WidgetSettings settings)
        {
            try
            {
                lock (SaveLock)
                {
                    string path = ActiveSettingsPath;
                    string? dir = Path.GetDirectoryName(path);
                    if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
                    string json = JsonSerializer.Serialize(settings, JsonOptions);
                    string tmpPath = path + "." + Environment.ProcessId + "." + Guid.NewGuid().ToString("N").Substring(0, 6) + ".tmp";
                    try
                    {
                        File.WriteAllText(tmpPath, json);
                        File.Move(tmpPath, path, overwrite: true);
                    }
                    catch
                    {
                        try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                        throw;
                    }
                }
            }
            catch { }
        }

        public static bool IsStartWithWindowsEnabled()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
                object? val = key?.GetValue(AppRunName);
                return val != null && !string.IsNullOrWhiteSpace(val.ToString());
            }
            catch
            {
                return false;
            }
        }

        public static bool SetStartWithWindows(bool enable)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true);
                if (key == null) return false;
                if (enable)
                {
                    string? exePath = Environment.ProcessPath;
                    if (string.IsNullOrWhiteSpace(exePath)) return false;
                    key.SetValue(AppRunName, $"\"{exePath}\"");
                }
                else
                {
                    key.DeleteValue(AppRunName, false);
                }
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
