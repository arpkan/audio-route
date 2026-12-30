using System;
using System.Collections.Generic;
using System.Windows.Media;

namespace AudioRoute
{
    public enum EDataFlow
    {
        Render = 0,
        Capture = 1,
        All = 2
    }

    public enum ERole
    {
        Console = 0,
        Multimedia = 1,
        Communications = 2
    }

    public class AudioDeviceInfo
    {
        public string Id { get; set; } = string.Empty;
        public string FriendlyName { get; set; } = string.Empty;
        public string ShortName { get; set; } = string.Empty;
        public EDataFlow Flow { get; set; }
        public bool IsDefault { get; set; }

        public override string ToString() => FriendlyName;
    }

    public class EndpointState
    {
        public string? DeviceId { get; set; }
        public int VolumePercent { get; set; }
        public bool IsMuted { get; set; }
    }

    public class AppPlaybackState
    {
        public bool IsRunning { get; set; }
        public bool HasActiveSession { get; set; }
        public int VolumePercent { get; set; } = 100;
        public bool IsMuted { get; set; }
    }

    public class FocusAppConfig
    {
        public string ExeName { get; set; } = string.Empty;
        public string ExePath { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string? OutputDeviceId { get; set; } // null or "" = Follow System Default
        public string? InputDeviceId { get; set; }  // null or "" = Follow System Default
        public bool Collapsed { get; set; }
        public bool? Pinned { get; set; } // true = full card at the top, false = icon row, null = saved before v2.11
    }

    public class DiscoverableApp
    {
        public string ExeName { get; set; } = string.Empty;
        public string ExePath { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public bool IsRunning { get; set; }
        public ImageSource? Icon { get; set; }
    }

    public class WidgetSettings
    {
        public double Left { get; set; }
        public double Top { get; set; }
        public int LeftPx { get; set; }
        public int TopPx { get; set; }
        public bool HasPixelPosition { get; set; }
        public bool HasPosition { get; set; }
        public double WidthDip { get; set; } = 380.0;
        public double? CustomHeightDip { get; set; }
        public bool AlwaysOnTop { get; set; } = true;
        public bool StartMinimized { get; set; } = false;
        public bool LastWindowVisible { get; set; } = true;
        public bool CompactMode { get; set; } = false;
        public bool HotkeysEnabled { get; set; } = true;
        public string ThemePreference { get; set; } = "Auto";
        public List<string> HiddenOutputIds { get; set; } = new List<string>();
        public List<string> HiddenInputIds { get; set; } = new List<string>();
        public List<string> OutputOrder { get; set; } = new List<string>();
        public List<string> InputOrder { get; set; } = new List<string>();
        public Dictionary<string, string> DeviceAliases { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public List<FocusAppConfig> PinnedApps { get; set; } = new List<FocusAppConfig>();
        public Dictionary<string, int> MonitorScalePercent { get; set; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    }
}
