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
        private static readonly string[] LegacyAppRunNames = { "SoundSwitcher", "SoundWidget" };

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        private static string PortableDir =>
            Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;

        private static string PortableSettingsPath => Path.Combine(PortableDir, "settings.json");

        private static string FallbackAppDataDir =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AudioRoute");

        private static string FallbackSettingsPath => Path.Combine(FallbackAppDataDir, "settings.json");

        private static string LegacySwitcherSettingsPath =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SoundSwitcher", "settings.json");

        private static string LegacyWidgetSettingsPath =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SoundWidget", "settings.json");

        private static string? _resolvedSettingsPath;

        public static string ActiveSettingsPath => _resolvedSettingsPath ??= ResolveSettingsPath();

        private static string ResolveSettingsPath()
        {
            if (IsDirectoryWritable(PortableDir))
            {
                // One-time migration from legacy %APPDATA% settings if portable file does not exist yet
                try
                {
                    if (!File.Exists(PortableSettingsPath))
                    {
                        if (File.Exists(FallbackSettingsPath))
                            File.Copy(FallbackSettingsPath, PortableSettingsPath, overwrite: false);
                        else if (File.Exists(LegacySwitcherSettingsPath))
                            File.Copy(LegacySwitcherSettingsPath, PortableSettingsPath, overwrite: false);
                        else if (File.Exists(LegacyWidgetSettingsPath))
                            File.Copy(LegacyWidgetSettingsPath, PortableSettingsPath, overwrite: false);
                    }
                }
                catch { }
                return PortableSettingsPath;
            }

            return FallbackSettingsPath;
        }

        private static bool IsDirectoryWritable(string dir)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(dir)) return false;
                Directory.CreateDirectory(dir);
                string probe = Path.Combine(dir, ".sw_write_probe_" + Environment.ProcessId + ".tmp");
                using (File.Create(probe, 1, FileOptions.DeleteOnClose)) { }
                return true;
            }
            catch
            {
                return false;
            }
        }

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

        public static string NormalizeThemePreference(string? preference)
        {
            if (string.Equals(preference, "Dark", StringComparison.OrdinalIgnoreCase)) return "Dark";
            if (string.Equals(preference, "Light", StringComparison.OrdinalIgnoreCase)) return "Light";
            return "Auto";
        }

        public static void Save(WidgetSettings settings)
        {
            try
            {
                string path = ActiveSettingsPath;
                string? dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
                string json = JsonSerializer.Serialize(settings, JsonOptions);
                File.WriteAllText(path, json);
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
                foreach (string legacy in LegacyAppRunNames) key.DeleteValue(legacy, false);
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
