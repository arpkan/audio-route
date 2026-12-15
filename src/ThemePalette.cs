using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace AudioRoute
{
    public sealed class ThemeBrushSet
    {
        public SolidColorBrush CardBg { get; init; } = null!;
        public SolidColorBrush CardBorder { get; init; } = null!;
        public SolidColorBrush SectionBg { get; init; } = null!;
        public SolidColorBrush SystemSectionBg { get; init; } = null!;
        public SolidColorBrush SectionBorder { get; init; } = null!;
        public SolidColorBrush ControlBg { get; init; } = null!;
        public SolidColorBrush ControlBorder { get; init; } = null!;
        public SolidColorBrush PopupBg { get; init; } = null!;
        public SolidColorBrush PopupBorder { get; init; } = null!;
        public SolidColorBrush PopupHighlight { get; init; } = null!;
        public SolidColorBrush TextPrimary { get; init; } = null!;
        public SolidColorBrush TextSecondary { get; init; } = null!;
        public SolidColorBrush Accent { get; init; } = null!;
        public SolidColorBrush AccentFg { get; init; } = null!;
        public SolidColorBrush AccentBg { get; init; } = null!;
        public SolidColorBrush Success { get; init; } = null!;
        public SolidColorBrush SuccessFg { get; init; } = null!;
        public SolidColorBrush SuccessBg { get; init; } = null!;
        public SolidColorBrush Error { get; init; } = null!;
        public SolidColorBrush ErrorBg { get; init; } = null!;
        public SolidColorBrush HoverOverlay { get; init; } = null!;
        public SolidColorBrush PressOverlay { get; init; } = null!;
        public SolidColorBrush ToastBg { get; init; } = null!;
        public SolidColorBrush ToastText { get; init; } = null!;
        public SolidColorBrush SliderTrack { get; init; } = null!;
        public SolidColorBrush SliderThumbBg { get; init; } = null!;
        public SolidColorBrush SliderThumbBorder { get; init; } = null!;
        public SolidColorBrush ScrollThumb { get; init; } = null!;
        public SolidColorBrush ScrollThumbHover { get; init; } = null!;
        public SolidColorBrush ScrollThumbDrag { get; init; } = null!;
        public SolidColorBrush SwitchTrackOff { get; init; } = null!;
        public SolidColorBrush SwitchBorderOff { get; init; } = null!;
        public SolidColorBrush SwitchKnobOff { get; init; } = null!;
        public SolidColorBrush CheckBoxBorder { get; init; } = null!;
        public SolidColorBrush FocusRing { get; init; } = null!;
        public double ShadowOpacity { get; init; }
    }

    public static class ThemePalette
    {
        private const string PersonalizeKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

        public static readonly ThemeBrushSet Dark = new ThemeBrushSet
        {
            CardBg = Freeze(0xF5, 0x19, 0x1C, 0x24),
            CardBorder = Freeze(0x38, 0xFF, 0xFF, 0xFF),
            SectionBg = Freeze(0x14, 0xFF, 0xFF, 0xFF),
            SystemSectionBg = Freeze(0x0C, 0x60, 0xCD, 0xFF),
            SectionBorder = Freeze(0x1E, 0xFF, 0xFF, 0xFF),
            ControlBg = Freeze(0xFF, 0x20, 0x24, 0x2E),
            ControlBorder = Freeze(0xFF, 0x2C, 0x32, 0x42),
            PopupBg = Freeze(0xFF, 0x1C, 0x20, 0x2A),
            PopupBorder = Freeze(0xFF, 0x38, 0x41, 0x54),
            PopupHighlight = Freeze(0xFF, 0x2D, 0x35, 0x46),
            TextPrimary = Freeze(0xFF, 0xEE, 0xF1, 0xF7),
            TextSecondary = Freeze(0xFF, 0x9A, 0xA3, 0xB5),
            Accent = Freeze(0xFF, 0x60, 0xCD, 0xFF),
            AccentFg = Freeze(0xFF, 0x09, 0x13, 0x1C),
            AccentBg = Freeze(0x2A, 0x60, 0xCD, 0xFF),
            Success = Freeze(0xFF, 0x6E, 0xE7, 0xB7),
            SuccessFg = Freeze(0xFF, 0x08, 0x20, 0x18),
            SuccessBg = Freeze(0x24, 0x6E, 0xE7, 0xB7),
            Error = Freeze(0xFF, 0xF8, 0x71, 0x71),
            ErrorBg = Freeze(0x2D, 0xEF, 0x44, 0x44),
            HoverOverlay = Freeze(0x1C, 0xFF, 0xFF, 0xFF),
            PressOverlay = Freeze(0x2B, 0xFF, 0xFF, 0xFF),
            ToastBg = Freeze(0xF5, 0x16, 0x2A, 0x38),
            ToastText = Freeze(0xFF, 0xEE, 0xF1, 0xF7),
            SliderTrack = Freeze(0x2C, 0xFF, 0xFF, 0xFF),
            SliderThumbBg = Freeze(0xFF, 0x2A, 0x2E, 0x38),
            SliderThumbBorder = Freeze(0x48, 0xFF, 0xFF, 0xFF),
            ScrollThumb = Freeze(0x44, 0xFF, 0xFF, 0xFF),
            ScrollThumbHover = Freeze(0x78, 0x60, 0xCD, 0xFF),
            ScrollThumbDrag = Freeze(0xAA, 0x60, 0xCD, 0xFF),
            SwitchTrackOff = Freeze(0xFF, 0x20, 0x24, 0x2E),
            SwitchBorderOff = Freeze(0x48, 0xFF, 0xFF, 0xFF),
            SwitchKnobOff = Freeze(0xFF, 0xB5, 0xBE, 0xCE),
            CheckBoxBorder = Freeze(0x48, 0xFF, 0xFF, 0xFF),
            FocusRing = Freeze(0x99, 0x60, 0xCD, 0xFF),
            ShadowOpacity = 0.58
        };

        public static readonly ThemeBrushSet Light = new ThemeBrushSet
        {
            CardBg = Freeze(0xF7, 0xF9, 0xFA, 0xFD),
            CardBorder = Freeze(0x24, 0x16, 0x1B, 0x26),
            SectionBg = Freeze(0x0A, 0x16, 0x1B, 0x26),
            SystemSectionBg = Freeze(0x0D, 0x00, 0x67, 0xC0),
            SectionBorder = Freeze(0x1A, 0x16, 0x1B, 0x26),
            ControlBg = Freeze(0xFF, 0xFF, 0xFF, 0xFF),
            ControlBorder = Freeze(0xFF, 0xD0, 0xD7, 0xE4),
            PopupBg = Freeze(0xFF, 0xFF, 0xFF, 0xFF),
            PopupBorder = Freeze(0xFF, 0xC8, 0xD0, 0xDE),
            PopupHighlight = Freeze(0xFF, 0xEB, 0xF1, 0xF8),
            TextPrimary = Freeze(0xFF, 0x16, 0x1B, 0x26),
            TextSecondary = Freeze(0xFF, 0x5A, 0x65, 0x7B),
            Accent = Freeze(0xFF, 0x00, 0x67, 0xC0),
            AccentFg = Freeze(0xFF, 0xFF, 0xFF, 0xFF),
            AccentBg = Freeze(0x1C, 0x00, 0x67, 0xC0),
            Success = Freeze(0xFF, 0x0F, 0x7B, 0x4C),
            SuccessFg = Freeze(0xFF, 0xFF, 0xFF, 0xFF),
            SuccessBg = Freeze(0x1C, 0x0F, 0x7B, 0x4C),
            Error = Freeze(0xFF, 0xC4, 0x2B, 0x1C),
            ErrorBg = Freeze(0x1C, 0xC4, 0x2B, 0x1C),
            HoverOverlay = Freeze(0x0D, 0x00, 0x00, 0x00),
            PressOverlay = Freeze(0x1A, 0x00, 0x00, 0x00),
            ToastBg = Freeze(0xF5, 0x18, 0x22, 0x30),
            ToastText = Freeze(0xFF, 0xEE, 0xF1, 0xF7),
            SliderTrack = Freeze(0x26, 0x16, 0x1B, 0x26),
            SliderThumbBg = Freeze(0xFF, 0xFF, 0xFF, 0xFF),
            SliderThumbBorder = Freeze(0x40, 0x16, 0x1B, 0x26),
            ScrollThumb = Freeze(0x44, 0x16, 0x1B, 0x26),
            ScrollThumbHover = Freeze(0x88, 0x00, 0x67, 0xC0),
            ScrollThumbDrag = Freeze(0xBB, 0x00, 0x67, 0xC0),
            SwitchTrackOff = Freeze(0xFF, 0xE2, 0xE7, 0xF0),
            SwitchBorderOff = Freeze(0x66, 0x5A, 0x65, 0x7B),
            SwitchKnobOff = Freeze(0xFF, 0x5A, 0x65, 0x7B),
            CheckBoxBorder = Freeze(0x70, 0x5A, 0x65, 0x7B),
            FocusRing = Freeze(0x99, 0x00, 0x67, 0xC0),
            ShadowOpacity = 0.22
        };

        private static readonly string[] KnownEndpointPrefixes =
        {
            "Speakers",
            "Speakerphone",
            "Echo Cancelling Speakerphone",
            "Headphones",
            "Headset Earphone",
            "Headset Microphone",
            "Headset Mic",
            "Headset",
            "Earphone",
            "Earphones",
            "Microphone Array",
            "Internal Microphone",
            "External Microphone",
            "Desktop Microphone",
            "Built-in Microphone",
            "Webcam Microphone",
            "Webcam Mic",
            "USB Microphone",
            "USB Mic",
            "Microphone",
            "Line In",
            "Line Out",
            "Digital Audio",
            "Digital Output",
            "SPDIF",
            "S/PDIF",
            "Hands-Free",
            "Communications Headphones",
            "Communications Headset",
            "Aux",
            "Stereo Mix"
        };

        public static bool IsSystemLightTheme()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKeyPath, false);
                object? val = key?.GetValue("AppsUseLightTheme");
                if (val is int i) return i == 1;
                if (val != null && int.TryParse(val.ToString(), out int parsed)) return parsed == 1;
            }
            catch { }
            return false;
        }

        public static bool ResolveIsLight(string? preference)
        {
            if (string.Equals(preference, "Light", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(preference, "Dark", StringComparison.OrdinalIgnoreCase)) return false;
            return IsSystemLightTheme();
        }

        public static ThemeBrushSet ApplyToResources(ResourceDictionary resources, bool isLight)
        {
            var p = isLight ? Light : Dark;
            resources["BrushCardBg"] = p.CardBg;
            resources["BrushCardBorder"] = p.CardBorder;
            resources["BrushSectionBg"] = p.SectionBg;
            resources["BrushSystemSectionBg"] = p.SystemSectionBg;
            resources["BrushSectionBorder"] = p.SectionBorder;
            resources["BrushControlBg"] = p.ControlBg;
            resources["BrushControlBorder"] = p.ControlBorder;
            resources["BrushPopupBg"] = p.PopupBg;
            resources["BrushPopupBorder"] = p.PopupBorder;
            resources["BrushPopupHighlight"] = p.PopupHighlight;
            resources["BrushTextPrimary"] = p.TextPrimary;
            resources["BrushTextSecondary"] = p.TextSecondary;
            resources["BrushAccent"] = p.Accent;
            resources["BrushAccentFg"] = p.AccentFg;
            resources["BrushAccentBg"] = p.AccentBg;
            resources["BrushSuccess"] = p.Success;
            resources["BrushSuccessFg"] = p.SuccessFg;
            resources["BrushSuccessBg"] = p.SuccessBg;
            resources["BrushError"] = p.Error;
            resources["BrushErrorBg"] = p.ErrorBg;
            resources["BrushHoverOverlay"] = p.HoverOverlay;
            resources["BrushPressOverlay"] = p.PressOverlay;
            resources["BrushToastBg"] = p.ToastBg;
            resources["BrushToastText"] = p.ToastText;
            resources["BrushSliderTrack"] = p.SliderTrack;
            resources["BrushSliderThumbBg"] = p.SliderThumbBg;
            resources["BrushSliderThumbBorder"] = p.SliderThumbBorder;
            resources["BrushScrollThumb"] = p.ScrollThumb;
            resources["BrushScrollThumbHover"] = p.ScrollThumbHover;
            resources["BrushScrollThumbDrag"] = p.ScrollThumbDrag;
            resources["BrushSwitchTrackOff"] = p.SwitchTrackOff;
            resources["BrushSwitchBorderOff"] = p.SwitchBorderOff;
            resources["BrushSwitchKnobOff"] = p.SwitchKnobOff;
            resources["BrushCheckBoxBorder"] = p.CheckBoxBorder;
            resources["BrushFocusRing"] = p.FocusRing;
            return p;
        }

        /// <summary>
        /// Splits a Windows audio endpoint FriendlyName into a concise bold Primary name and optional muted DeviceType.
        /// Swaps "(Primary)" before generic Windows endpoint prefixes like "Headset Earphone" or "Speakers",
        /// while preserving display/hardware prefixes like "DELL U3425WE (5- Qualcomm...)" as Primary.
        /// </summary>
        public static (string Primary, string? DeviceType) ParseDeviceName(string? friendlyName)
        {
            if (string.IsNullOrWhiteSpace(friendlyName)) return ("Unknown Device", null);
            string s = friendlyName.Trim();
            if (!s.EndsWith(")", StringComparison.Ordinal)) return (s, null);

            int depth = 0;
            int openIdx = -1;
            for (int i = s.Length - 1; i >= 0; i--)
            {
                if (s[i] == ')') depth++;
                else if (s[i] == '(')
                {
                    depth--;
                    if (depth == 0)
                    {
                        openIdx = i;
                        break;
                    }
                }
            }

            if (openIdx <= 0) return (s, null);

            string beforePart = s.Substring(0, openIdx).Trim();
            string insidePart = s.Substring(openIdx + 1, s.Length - openIdx - 2).Trim();
            if (string.IsNullOrWhiteSpace(beforePart) || string.IsNullOrWhiteSpace(insidePart))
                return (s, null);

            if (IsKnownEndpointTypePrefix(beforePart))
            {
                return (insidePart, beforePart);
            }

            // Preserve monitor / custom hardware names (e.g., "DELL U3425WE (5- Qualcomm...)")
            return (beforePart, insidePart);
        }

        private static readonly string[] AliasNoiseTokens =
        {
            "Hands-Free AG Audio",
            "Hands-Free",
            "External Display Audio Device",
            "Audio Adapter Device",
            "High Definition Audio",
            "DisplayPort Audio",
            "USB Audio",
            "Stereo",
            "Audio",
            "USB",
            "(R)",
            "(TM)"
        };

        /// <summary>
        /// Generates a crisp default short alias (&lt;= 10 chars) for 1-tap quick-switch buttons.
        /// Uses prefix-aware ParseDeviceName() so monitor names like "DELL U3425WE (5- Qualcomm...)"
        /// keep "DELL U3425" while "Headset Earphone (Poly BT700)" shortens to "Poly BT700".
        /// </summary>
        public static string GenerateDefaultAlias(string? friendlyName)
        {
            if (string.IsNullOrWhiteSpace(friendlyName)) return "Device";

            string primary = ParseDeviceName(friendlyName).Primary.Trim();
            foreach (string noise in AliasNoiseTokens)
            {
                primary = primary.Replace(noise, string.Empty, StringComparison.OrdinalIgnoreCase);
            }

            // Collapse repeated whitespace and trim stray punctuation
            primary = string.Join(" ", primary.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            primary = primary.Trim('-', ' ', '(', ')', '.');

            if (string.IsNullOrWhiteSpace(primary))
            {
                primary = ParseDeviceName(friendlyName).Primary.Trim();
            }
            if (string.IsNullOrWhiteSpace(primary)) return "Device";

            return primary.Length <= 10 ? primary : primary.Substring(0, 10).TrimEnd();
        }

        private static bool IsKnownEndpointTypePrefix(string prefix)
        {
            foreach (string known in KnownEndpointPrefixes)
            {
                if (string.Equals(prefix, known, StringComparison.OrdinalIgnoreCase))
                    return true;
                if (prefix.StartsWith(known + " ", StringComparison.OrdinalIgnoreCase) ||
                    prefix.StartsWith(known + "(", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static SolidColorBrush Freeze(byte a, byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            brush.Freeze();
            return brush;
        }
    }
}
