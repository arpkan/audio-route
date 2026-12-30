using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;

namespace AudioRoute
{
    public static class Program
    {
        private const string MutexName = @"Local\AudioRoute_Net8_SingleInstance_Mutex";
        private const string ShowEventName = @"Local\AudioRoute_Net8_ShowWindow_Event";
        private const string ExitEventName = @"Local\AudioRoute_Net8_Exit_Event";

        [STAThread]
        public static void Main(string[] args)
        {
            if (args.Length > 0 && string.Equals(args[0], "--selftest", StringComparison.OrdinalIgnoreCase))
            {
                Environment.ExitCode = RunSelfTests();
                return;
            }

            using var mutex = new Mutex(true, MutexName, out bool createdNew);
            if (!createdNew)
            {
                try
                {
                    using var ev = EventWaitHandle.OpenExisting(ShowEventName);
                    ev.Set();
                }
                catch { }
                return;
            }

            using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            using var exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);

            var app = new Application
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown
            };

            var window = new MainWindow();

            var watcher = new Thread(() =>
            {
                var handles = new WaitHandle[] { showEvent, exitEvent };
                while (true)
                {
                    int idx = WaitHandle.WaitAny(handles);
                    if (app.Dispatcher.HasShutdownStarted) break;
                    if (idx == 0)
                        app.Dispatcher.BeginInvoke(() => window.BringToFront());
                    else if (idx == 1)
                    {
                        app.Dispatcher.BeginInvoke(() => window.RequestGracefulExit());
                        break;
                    }
                }
            })
            {
                IsBackground = true
            };
            watcher.Start();

            if (window.ShouldStartMinimized)
            {
                window.StartHiddenInTray();
                app.Run();
            }
            else
            {
                window.Show();
                app.Run(window);
            }
        }

        /// <summary>Writes %TEMP%\audioroute-selftest.txt. Uses an empty temporary data folder and never changes an audio device.</summary>
        private static int RunSelfTests()
        {
            var report = new StringBuilder();
            int failures = 0;
            void Check(bool ok, string name)
            {
                report.AppendLine($"{(ok ? "PASS" : "FAIL")} - {name}");
                if (!ok) failures++;
            }

            string dir = Path.Combine(Path.GetTempPath(), "audioroute-selftest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                SettingsManager.OverrideDataDir = dir;

                File.WriteAllText(SettingsManager.ActiveSettingsPath,
                    "{\"PinnedApps\":[{\"ExeName\":\"a.exe\",\"OutputDeviceId\":\"dev\"},{\"ExeName\":\"b.exe\"},{\"ExeName\":\"c.exe\"}]}");
                var old = SettingsManager.Load().PinnedApps;
                Check(old.Count == 3 && old[0].Pinned == true && old[1].Pinned == false && old[2].Pinned == false && old[0].OutputDeviceId == "dev",
                    "Older settings: first app is pinned, the rest become icons, devices are kept");

                var apps = "p1 o1 o2 p2 o3".Split(' ').Select(n => new FocusAppConfig { ExeName = n, Pinned = n[0] == 'p' }).ToList();
                string Order() => string.Join(" ", apps.Select(a => a.ExeName));
                bool moved = MainWindow.MoveWithinGroup(apps, pinned: false, 0, 2);
                Check(moved && Order() == "p1 o2 o3 p2 o1", "Reordering icons leaves the pinned cards alone");
                moved = MainWindow.MoveWithinGroup(apps, pinned: true, 1, 0);
                Check(moved && Order() == "p2 o2 o3 p1 o1", "Reordering cards leaves the icons alone");
                Check(!MainWindow.MoveWithinGroup(apps, pinned: true, 0, 2) && Order() == "p2 o2 o3 p1 o1", "A move outside the group is ignored");

                int At(double x, double y) => MainWindow.TileIndexAt(new Point(x, y), 60, 46, 5, 7);
                Check(At(10, 10) == 0 && At(130, 10) == 2 && At(70, 60) == 6 && At(290, 60) == 6 && At(-20, -20) == 0 && At(999, 10) == 4,
                    "A dragged icon lands on the slot under the pointer, also past the edges");

                MainWindow.RunAppListSelfTest(Check);
            }
            catch (Exception ex)
            {
                Check(false, "Unexpected error: " + ex);
            }
            finally
            {
                SettingsManager.OverrideDataDir = null;
                try { Directory.Delete(dir, recursive: true); } catch { }
            }

            File.WriteAllText(Path.Combine(Path.GetTempPath(), "audioroute-selftest.txt"), report.ToString());
            return failures == 0 ? 0 : 1;
        }
    }
}
