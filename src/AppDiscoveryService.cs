using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace AudioRoute
{
    public sealed class AppDiscoveryService
    {
        private static readonly HashSet<string> IgnoredExes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "AudioRoute.exe", "SoundSwitcher.exe", "Sound Switcher.exe", "SoundWidget.exe", "explorer.exe", "TextInputHost.exe", "ApplicationFrameHost.exe",
            "ShellExperienceHost.exe", "SearchHost.exe", "StartMenuExperienceHost.exe",
            "SystemSettings.exe", "LockApp.exe", "svchost.exe", "dwm.exe", "conhost.exe",
            "RuntimeBroker.exe", "Widgets.exe", "WidgetService.exe", "Taskmgr.exe", "msiexec.exe"
        };

        private readonly ConcurrentDictionary<string, ImageSource?> _iconCache =
            new ConcurrentDictionary<string, ImageSource?>(StringComparer.OrdinalIgnoreCase);

        private List<DiscoverableApp>? _installedCache;
        private DateTime _installedCacheTimeUtc = DateTime.MinValue;

        public void InvalidateInstalledCache()
        {
            _installedCache = null;
            _installedCacheTimeUtc = DateTime.MinValue;
        }

        public List<DiscoverableApp> GetDiscoverableApps(AudioEngine audio)
        {
            var map = new Dictionary<string, DiscoverableApp>(StringComparer.OrdinalIgnoreCase);
            var activeAudioExes = audio.GetActiveAudioExeNames();

            // 1. Running processes (audio sessions + visible desktop apps)
            foreach (var proc in Process.GetProcesses())
            {
                try
                {
                    string exeName = proc.ProcessName + ".exe";
                    if (IgnoredExes.Contains(exeName)) continue;

                    bool hasAudio = activeAudioExes.Contains(exeName);
                    bool hasWindow = proc.MainWindowHandle != IntPtr.Zero && !string.IsNullOrWhiteSpace(proc.MainWindowTitle);
                    if (!hasAudio && !hasWindow) continue;

                    string? exePath = TryGetProcessPath(proc.Id);
                    if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath)) continue;

                    if (!map.TryGetValue(exeName, out var existing))
                    {
                        map[exeName] = new DiscoverableApp
                        {
                            ExeName = exeName,
                            ExePath = exePath,
                            DisplayName = GetFriendlyAppName(exePath, proc.ProcessName),
                            IsRunning = true,
                            Icon = GetAppIcon(exePath, exeName)
                        };
                    }
                    else
                    {
                        existing.IsRunning = true;
                    }
                }
                catch { }
                finally
                {
                    proc.Dispose();
                }
            }

            // 2. Installed apps (cached Start Menu + App Paths)
            foreach (var inst in GetInstalledAppsCached())
            {
                if (IgnoredExes.Contains(inst.ExeName)) continue;
                if (!map.ContainsKey(inst.ExeName))
                {
                    map[inst.ExeName] = new DiscoverableApp
                    {
                        ExeName = inst.ExeName,
                        ExePath = inst.ExePath,
                        DisplayName = inst.DisplayName,
                        IsRunning = false,
                        Icon = GetAppIcon(inst.ExePath, inst.ExeName)
                    };
                }
            }

            var list = new List<DiscoverableApp>(map.Values);
            list.Sort((a, b) =>
            {
                if (a.IsRunning != b.IsRunning) return a.IsRunning ? -1 : 1;
                return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }

        public ImageSource? GetAppIcon(string? exePath, string? exeName)
        {
            string? resolvedPath = !string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath)
                ? exePath
                : ResolveExePathFromName(exeName);

            string cacheKey = resolvedPath ?? exeName ?? string.Empty;
            if (string.IsNullOrEmpty(cacheKey)) return null;

            return _iconCache.GetOrAdd(cacheKey, _ => ExtractNativeIcon(resolvedPath));
        }

        public string GetFriendlyAppName(string? exePath, string fallbackName)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
                {
                    var info = FileVersionInfo.GetVersionInfo(exePath);
                    if (!string.IsNullOrWhiteSpace(info.FileDescription) && info.FileDescription.Length <= 42)
                        return info.FileDescription.Trim();
                    if (!string.IsNullOrWhiteSpace(info.ProductName) && info.ProductName.Length <= 42)
                        return info.ProductName.Trim();
                }
            }
            catch { }

            string clean = Path.GetFileNameWithoutExtension(fallbackName);
            return string.IsNullOrWhiteSpace(clean) ? fallbackName : clean;
        }

        public string? ResolveExePathFromName(string? exeName)
        {
            if (string.IsNullOrWhiteSpace(exeName)) return null;

            // Check running processes first
            string baseName = Path.GetFileNameWithoutExtension(exeName);
            try
            {
                foreach (var p in Process.GetProcessesByName(baseName))
                {
                    try
                    {
                        string? path = TryGetProcessPath(p.Id);
                        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path)) return path;
                    }
                    finally { p.Dispose(); }
                }
            }
            catch { }

            // Check installed cache
            foreach (var app in GetInstalledAppsCached())
            {
                if (string.Equals(app.ExeName, exeName, StringComparison.OrdinalIgnoreCase) && File.Exists(app.ExePath))
                {
                    return app.ExePath;
                }
            }
            return null;
        }

        private List<DiscoverableApp> GetInstalledAppsCached()
        {
            if (_installedCache != null && (DateTime.UtcNow - _installedCacheTimeUtc) < TimeSpan.FromSeconds(60))
                return _installedCache;

            var found = new Dictionary<string, DiscoverableApp>(StringComparer.OrdinalIgnoreCase);

            // Scan Registry App Paths
            ScanAppPathsRegistry(Registry.LocalMachine, found);
            ScanAppPathsRegistry(Registry.CurrentUser, found);

            // Scan Start Menu shortcuts
            string[] menuDirs =
            {
                Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
                Environment.GetFolderPath(Environment.SpecialFolder.Programs)
            };

            foreach (string dir in menuDirs)
            {
                if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;
                try
                {
                    foreach (string lnk in Directory.EnumerateFiles(dir, "*.lnk", SearchOption.AllDirectories))
                    {
                        string? target = ResolveShortcutTarget(lnk);
                        if (string.IsNullOrWhiteSpace(target) ||
                            !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                            !File.Exists(target))
                            continue;

                        string exeName = Path.GetFileName(target);
                        if (IgnoredExes.Contains(exeName)) continue;
                        if (exeName.Contains("unins", StringComparison.OrdinalIgnoreCase) ||
                            exeName.Contains("setup", StringComparison.OrdinalIgnoreCase) ||
                            exeName.Contains("update", StringComparison.OrdinalIgnoreCase))
                            continue;

                        if (!found.ContainsKey(exeName))
                        {
                            string linkName = Path.GetFileNameWithoutExtension(lnk);
                            found[exeName] = new DiscoverableApp
                            {
                                ExeName = exeName,
                                ExePath = target,
                                DisplayName = string.IsNullOrWhiteSpace(linkName) ? GetFriendlyAppName(target, exeName) : linkName,
                                IsRunning = false
                            };
                        }
                    }
                }
                catch { }
            }

            _installedCache = new List<DiscoverableApp>(found.Values);
            _installedCacheTimeUtc = DateTime.UtcNow;
            return _installedCache;
        }

        private void ScanAppPathsRegistry(RegistryKey root, Dictionary<string, DiscoverableApp> found)
        {
            try
            {
                using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths", false);
                if (key == null) return;
                foreach (string subName in key.GetSubKeyNames())
                {
                    if (!subName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                    using var sub = key.OpenSubKey(subName, false);
                    string? rawPath = sub?.GetValue(null) as string;
                    if (string.IsNullOrWhiteSpace(rawPath)) continue;
                    string path = rawPath.Trim().Trim('"');
                    if (!File.Exists(path)) continue;

                    string exeName = Path.GetFileName(path);
                    if (IgnoredExes.Contains(exeName) || found.ContainsKey(exeName)) continue;

                    found[exeName] = new DiscoverableApp
                    {
                        ExeName = exeName,
                        ExePath = path,
                        DisplayName = GetFriendlyAppName(path, exeName),
                        IsRunning = false
                    };
                }
            }
            catch { }
        }

        private static ImageSource? ExtractNativeIcon(string? exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath)) return null;
            try
            {
                using Icon? icon = Icon.ExtractAssociatedIcon(exePath);
                if (icon == null) return null;

                var src = Imaging.CreateBitmapSourceFromHIcon(
                    icon.Handle,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromWidthAndHeight(24, 24));
                src.Freeze();
                return src;
            }
            catch
            {
                return null;
            }
        }

        private static string? TryGetProcessPath(int pid)
        {
            const uint ProcessQueryLimitedInformation = 0x1000;
            IntPtr handle = OpenProcess(ProcessQueryLimitedInformation, false, pid);
            if (handle == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                return QueryFullProcessImageName(handle, 0, sb, ref size) ? sb.ToString() : null;
            }
            finally
            {
                CloseHandle(handle);
            }
        }

        private static string? ResolveShortcutTarget(string lnkPath)
        {
            IShellLinkW? link = null;
            try
            {
                link = (IShellLinkW)new ShellLinkCom();
                ((IPersistFile)link).Load(lnkPath, 0);
                var sb = new StringBuilder(1024);
                link.GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
                return sb.Length > 0 ? sb.ToString() : null;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (link != null) Marshal.ReleaseComObject(link);
            }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(IntPtr hProcess, int flags, StringBuilder exeName, ref int size);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        private class ShellLinkCom { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        private interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, IntPtr pfd, int fFlags);
            void GetIDList(out IntPtr ppidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
            void GetHotkey(out short pwHotkey);
            void SetHotkey(short wHotkey);
            void GetShowCmd(out int piShowCmd);
            void SetShowCmd(int iShowCmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cchIconPath, out int piIcon);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, int dwReserved);
            void Resolve(IntPtr hwnd, int fFlags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("0000010b-0000-0000-C000-000000000046")]
        private interface IPersistFile
        {
            void GetClassID(out Guid pClassID);
            [PreserveSig] int IsDirty();
            void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
            void Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
            void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
            void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
        }
    }
}
