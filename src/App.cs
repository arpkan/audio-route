using System;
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
        public static void Main()
        {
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
    }
}
