using System;
using System.Threading;
using System.Windows;

namespace AudioRoute
{
    public static class Program
    {
        private const string MutexName = @"Local\AudioRoute_Net8_SingleInstance_Mutex";
        private const string ShowEventName = @"Local\AudioRoute_Net8_ShowWindow_Event";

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

            var app = new Application
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown
            };

            var window = new MainWindow();

            var watcher = new Thread(() =>
            {
                while (true)
                {
                    showEvent.WaitOne();
                    if (app.Dispatcher.HasShutdownStarted) break;
                    app.Dispatcher.BeginInvoke(() => window.BringToFront());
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
