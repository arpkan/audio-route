using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AudioRoute
{
    public sealed class TrayIconManager : IDisposable
    {
        private readonly NotifyIcon _notifyIcon;
        private readonly Icon _iconNormal;
        private readonly Icon _iconMicMuted;
        private readonly ContextMenuStrip _menu;
        private readonly Font _boldFont;
        private bool _micMuted;
        private bool _disposed;

        public event Action? ToggleShowRequested;
        public event Action? ToggleOutputMuteRequested;
        public event Action? ToggleInputMuteRequested;
        public event Action? ToggleTopmostRequested;
        public event Action? ToggleCompactRequested;
        public event Action? ToggleStartupRequested;
        public event Action? ToggleStartMinimizedRequested;
        public event Action? ResetPositionRequested;
        public event Action? ExitRequested;
        public event Action<string>? SelectOutputRequested;
        public event Action<string>? SelectInputRequested;

        public Func<List<AudioDeviceInfo>>? GetVisibleOutputs;
        public Func<List<AudioDeviceInfo>>? GetVisibleInputs;
        public Func<bool>? GetOutputMutedState;
        public Func<bool>? GetInputMutedState;
        public Func<bool>? GetTopmostState;
        public Func<bool>? GetCompactState;
        public Func<bool>? GetStartupState;
        public Func<bool>? GetStartMinimizedState;

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool DestroyIcon(IntPtr handle);

        private const string IconNormalResource = "AudioRoute.assets.audioroute.ico";
        private const string IconMicMutedResource = "AudioRoute.assets.audioroute-muted.ico";

        public TrayIconManager()
        {
            _iconNormal = LoadEmbeddedTrayIcon(IconNormalResource, fallbackMicMutedBadge: false);
            _iconMicMuted = LoadEmbeddedTrayIcon(IconMicMutedResource, fallbackMicMutedBadge: true);
            _menu = new ContextMenuStrip();
            _boldFont = new Font(_menu.Font, FontStyle.Bold);
            _menu.Opening += (_, _) => RebuildMenu();

            _notifyIcon = new NotifyIcon
            {
                Icon = _iconNormal,
                Text = "AudioRoute",
                ContextMenuStrip = _menu,
                Visible = true
            };

            _notifyIcon.MouseClick += (_, e) =>
            {
                if (e.Button == MouseButtons.Left)
                {
                    ToggleShowRequested?.Invoke();
                }
            };
        }

        public void SetMicMuted(bool muted)
        {
            if (_disposed) return;
            if (_micMuted == muted) return;
            _micMuted = muted;
            _notifyIcon.Icon = muted ? _iconMicMuted : _iconNormal;
            _notifyIcon.Text = muted ? "AudioRoute — Mic Muted" : "AudioRoute";
        }

        private void RebuildMenu()
        {
            var oldItems = new List<ToolStripItem>(_menu.Items.Count);
            foreach (ToolStripItem item in _menu.Items) oldItems.Add(item);
            _menu.Items.Clear();
            foreach (var old in oldItems) old.Dispose();

            var showItem = new ToolStripMenuItem("Show / Hide Widget") { Font = _boldFont };
            showItem.Click += (_, _) => ToggleShowRequested?.Invoke();
            _menu.Items.Add(showItem);

            _menu.Items.Add(new ToolStripSeparator());

            var muteOutItem = new ToolStripMenuItem("Mute System Output") { Checked = GetOutputMutedState?.Invoke() == true };
            muteOutItem.Click += (_, _) => ToggleOutputMuteRequested?.Invoke();
            _menu.Items.Add(muteOutItem);

            var muteInItem = new ToolStripMenuItem("Mute System Mic") { Checked = GetInputMutedState?.Invoke() == true };
            muteInItem.Click += (_, _) => ToggleInputMuteRequested?.Invoke();
            _menu.Items.Add(muteInItem);

            _menu.Items.Add(new ToolStripSeparator());

            var outMenu = new ToolStripMenuItem("System Output");
            if (GetVisibleOutputs != null)
            {
                foreach (var dev in GetVisibleOutputs())
                {
                    string devId = dev.Id;
                    var item = new ToolStripMenuItem(dev.FriendlyName) { Checked = dev.IsDefault };
                    item.Click += (_, _) => SelectOutputRequested?.Invoke(devId);
                    outMenu.DropDownItems.Add(item);
                }
            }
            if (outMenu.DropDownItems.Count == 0)
                outMenu.DropDownItems.Add(new ToolStripMenuItem("(No outputs)") { Enabled = false });
            _menu.Items.Add(outMenu);

            var inMenu = new ToolStripMenuItem("System Input");
            if (GetVisibleInputs != null)
            {
                foreach (var dev in GetVisibleInputs())
                {
                    string devId = dev.Id;
                    var item = new ToolStripMenuItem(dev.FriendlyName) { Checked = dev.IsDefault };
                    item.Click += (_, _) => SelectInputRequested?.Invoke(devId);
                    inMenu.DropDownItems.Add(item);
                }
            }
            if (inMenu.DropDownItems.Count == 0)
                inMenu.DropDownItems.Add(new ToolStripMenuItem("(No inputs)") { Enabled = false });
            _menu.Items.Add(inMenu);

            _menu.Items.Add(new ToolStripSeparator());

            var topItem = new ToolStripMenuItem("Always on Top") { Checked = GetTopmostState?.Invoke() == true };
            topItem.Click += (_, _) => ToggleTopmostRequested?.Invoke();
            _menu.Items.Add(topItem);

            var compactItem = new ToolStripMenuItem("Compact Mode") { Checked = GetCompactState?.Invoke() == true };
            compactItem.Click += (_, _) => ToggleCompactRequested?.Invoke();
            _menu.Items.Add(compactItem);

            var startItem = new ToolStripMenuItem("Start with Windows") { Checked = GetStartupState?.Invoke() == true };
            startItem.Click += (_, _) => ToggleStartupRequested?.Invoke();
            _menu.Items.Add(startItem);

            var startMinItem = new ToolStripMenuItem("Start Minimized") { Checked = GetStartMinimizedState?.Invoke() == true };
            startMinItem.Click += (_, _) => ToggleStartMinimizedRequested?.Invoke();
            _menu.Items.Add(startMinItem);

            var resetItem = new ToolStripMenuItem("Reset Position & Size");
            resetItem.Click += (_, _) => ResetPositionRequested?.Invoke();
            _menu.Items.Add(resetItem);

            _menu.Items.Add(new ToolStripSeparator());

            var exitItem = new ToolStripMenuItem("Exit");
            exitItem.Click += (_, _) => ExitRequested?.Invoke();
            _menu.Items.Add(exitItem);
        }

        private static Icon LoadEmbeddedTrayIcon(string resourceName, bool fallbackMicMutedBadge)
        {
            try
            {
                using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
                if (stream != null)
                {
                    return new Icon(stream, SystemInformation.SmallIconSize);
                }
            }
            catch { }

            return CreateTrayIcon(fallbackMicMutedBadge);
        }

        private static Icon CreateTrayIcon(bool micMutedBadge)
        {
            using var bmp = new Bitmap(32, 32);
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using (var bg = new SolidBrush(Color.FromArgb(255, 29, 33, 44)))
            using (var ring = new Pen(Color.FromArgb(255, 96, 205, 255), 2f))
            {
                g.FillEllipse(bg, 1, 1, 30, 30);
                g.DrawEllipse(ring, 1, 1, 30, 30);
            }

            using (var coneBrush = new SolidBrush(Color.White))
            {
                g.FillPolygon(coneBrush, new[]
                {
                    new Point(7, 13), new Point(11, 13), new Point(17, 8),
                    new Point(17, 24), new Point(11, 19), new Point(7, 19)
                });
            }

            using (var wavePen = new Pen(Color.FromArgb(255, 96, 205, 255), 2f))
            {
                wavePen.StartCap = LineCap.Round;
                wavePen.EndCap = LineCap.Round;
                g.DrawArc(wavePen, 16, 11, 6, 10, -55, 110);
                g.DrawArc(wavePen, 18, 8, 9, 16, -55, 110);
            }

            if (micMutedBadge)
            {
                using var badgeFill = new SolidBrush(Color.FromArgb(255, 248, 113, 113));
                using var badgeBorder = new Pen(Color.FromArgb(255, 29, 33, 44), 1.5f);
                g.FillEllipse(badgeFill, 21f, 1f, 10f, 10f);
                g.DrawEllipse(badgeBorder, 21f, 1f, 10f, 10f);
            }

            IntPtr hIcon = bmp.GetHicon();
            try
            {
                using var temp = Icon.FromHandle(hIcon);
                return (Icon)temp.Clone();
            }
            finally
            {
                DestroyIcon(hIcon);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _menu.Dispose();
            _boldFont.Dispose();
            _iconNormal.Dispose();
            _iconMicMuted.Dispose();
        }
    }
}
