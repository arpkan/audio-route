using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Path = System.Windows.Shapes.Path;

namespace AudioRoute
{
    public sealed class MainWindow : Window
    {
        private readonly AudioEngine _audio;
        private readonly AppDiscoveryService _discovery;
        private readonly WidgetSettings _settings;
        private readonly HotkeyManager _hotkeys;
        private readonly TrayIconManager? _tray;
        private readonly bool _isEmbeddedHost;
        private Grid? _embeddedMainHost;
        private Border? _embeddedSettingsHost;

        public event Action<int, string?, string?, bool>? EmbeddedBadgeChanged;
        public event Action? EmbeddedCloseSettingsRequested;
        public event Action<string, string?, Action?, int>? EmbeddedToastRequested;

        private readonly DispatcherTimer _pollTimer;
        private DispatcherTimer? _toastTimer;
        private DispatcherTimer? _savePosTimer;
        private DispatcherTimer? _aliasSaveTimer;
        private bool _aliasEditDirty;
        private bool _isEditingAlias;
        private bool _pendingSettingsDeviceRebuild;

        private bool _updatingUi;
        private bool _settingsOpen;
        private bool _addPickerOpen;
        private bool _routingHintOpen;
        private bool _allowClose;
        private bool _isLightTheme;
        private bool _sysOutMuted;
        private bool _sysInMuted;
        private double _lockedSubViewHeight = double.NaN;
        private string _searchQuery = string.Empty;

        private (FocusAppConfig App, int OriginalIndex)? _pendingUndo;

        private List<AudioDeviceInfo> _allOutputs = new List<AudioDeviceInfo>();
        private List<AudioDeviceInfo> _allInputs = new List<AudioDeviceInfo>();
        private List<DiscoverableApp> _discoverableCache = new List<DiscoverableApp>();
        private readonly Dictionary<string, bool> _lastRunningState = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        private const double DefaultWidthDip = 380.0;
        private const double MinWidthDip = 340.0;
        private const double MaxWidthDip = 760.0;
        private const double MinHeightDip = 220.0;

        [Flags]
        private enum ResizeEdge
        {
            None = 0,
            Left = 1,
            Right = 2,
            Top = 4,
            Bottom = 8
        }

        private sealed class ResizeDragSession
        {
            public ResizeEdge Edges { get; init; }
            public WinPoint StartCursorPx { get; init; }
            public WinRect StartRectPx { get; init; }
            public WinRect WorkAreaPx { get; init; }
            public double StartWidthDip { get; init; }
            public double StartHeightDip { get; init; }
            public double DpiScaleX { get; init; }
            public double DpiScaleY { get; init; }
            public double UiScale { get; init; }
        }

        private DragReorderSession? _activeDrag;
        private ResizeDragSession? _activeResize;
        private bool _isMovingWindow;
        private bool _isResizing;
        private double _widthDip = DefaultWidthDip;
        private double? _customHeightDip;
        private Path _resizeGripVisual = null!;
        private readonly List<Thumb> _resizeThumbs = new List<Thumb>();

        private sealed class DragReorderSession
        {
            public StackPanel Panel { get; init; } = null!;
            public Border DraggedItem { get; init; } = null!;
            public Border Handle { get; init; } = null!;
            public int StartIndex { get; init; }
            public int TargetIndex { get; set; }
            public double StartY { get; init; }
            public double DraggedHeight { get; init; }
            public double[] SlotMids { get; init; } = Array.Empty<double>();
            public double MinDy { get; init; }
            public double MaxDy { get; init; }
            public TranslateTransform DragTransform { get; } = new TranslateTransform();
            public Action<int, int> OnCommit { get; init; } = null!;
            public Action OnRestoreStyle { get; init; } = null!;
        }
        private HwndSource? _wndSource;
        private IntPtr _hwnd;

        private Border _cardBorder = null!;
        private DropShadowEffect _cardShadow = null!;
        private FrameworkElement _titleDragArea = null!;
        private Ellipse _headerStatusDot = null!;
        private Button _micMutedPill = null!;
        private ScrollViewer _mainScroll = null!;
        private readonly ScaleTransform _uiScale = new ScaleTransform(1.0, 1.0);
        private string _currentMonitorKey = "DEFAULT";
        private int _currentScalePercent = 100;
        private TextBlock _scalePercentText = null!;
        private TextBlock _scaleMonitorTag = null!;
        private TextBlock _themeStatusTag = null!;
        private readonly List<(int Percent, Button Button, TextBlock Label)> _scalePresetButtons = new List<(int, Button, TextBlock)>();
        private readonly List<(string Mode, Button Button, TextBlock Label)> _themeModeButtons = new List<(string, Button, TextBlock)>();
        private readonly Dictionary<string, AppCardUiHandles> _appCardUi = new Dictionary<string, AppCardUiHandles>(StringComparer.OrdinalIgnoreCase);

        private sealed class AppCardUiHandles
        {
            public string DisplayName { get; set; } = string.Empty;
            public FrameworkElement IconElement { get; set; } = null!;
            public Ellipse StatusDot { get; set; } = null!;
            public Border? CustomRouteStripe { get; set; }
            public StackPanel? PlayingVolPanel { get; set; }
            public Border? StateChip { get; set; }
            public TextBlock? StateChipText { get; set; }
            public Slider? Slider { get; set; }
            public TextBlock? VolText { get; set; }
            public Button? MuteBtn { get; set; }
            public Path? MuteIcon { get; set; }
            public Button? CollapsedMuteBtn { get; set; }
            public Path? CollapsedMuteIcon { get; set; }
        }

        // Header buttons (3 actions: Pin, Settings, Hide)
        private Button _pinBtn = null!;
        private Path _pinIcon = null!;
        private Button _settingsBtn = null!;
        private Path _settingsIcon = null!;

        // Settings view
        private Border _settingsView = null!;
        private CheckBox _chkCompact = null!;
        private CheckBox _chkStartup = null!;
        private CheckBox _chkStartMin = null!;
        private CheckBox _chkHotkeys = null!;
        private TextBlock _outputsCountText = null!;
        private TextBlock _inputsCountText = null!;
        private StackPanel _hideOutputsPanel = null!;
        private StackPanel _hideInputsPanel = null!;

        // Main audio view (v2.3: Side-by-side 2-column Out | In System Default card)
        private StackPanel _mainAudioView = null!;
        private Border _sysDefaultCard = null!;
        private Grid _focusAppsHeader = null!;
        private bool _embeddedCompactMode;
        private UniformGrid _sysOutChipsPanel = null!;
        private UniformGrid _sysInChipsPanel = null!;
        private Grid _sysOutSliderRow = null!;
        private Grid _sysInSliderRow = null!;
        private TextBlock _sysOutCompactLabel = null!;
        private TextBlock _sysInCompactLabel = null!;
        private Button _sysOutMuteBtn = null!;
        private Path _sysOutMuteIcon = null!;
        private Slider _sysOutSlider = null!;
        private TextBlock _sysOutVolText = null!;
        private Button _sysInMuteBtn = null!;
        private Path _sysInMuteIcon = null!;
        private Slider _sysInSlider = null!;
        private TextBlock _sysInVolText = null!;
        private Border _routingHintPanel = null!;
        private Button _routingHintBtn = null!;

        // Add app picker
        private Border _addAppPicker = null!;
        private Border _searchBoxFrame = null!;
        private TextBox _searchBox = null!;
        private Button _searchClearBtn = null!;
        private StackPanel _availableAppsPanel = null!;
        private StackPanel _focusAppsPanel = null!;

        // Icon row: every app that is not pinned is one tile, and at most one of them is open below the row
        private const double AppTileMinWidth = 36;
        private const double AppTileGap = 5;
        private readonly Dictionary<string, AppTileUiHandles> _appTileUi = new Dictionary<string, AppTileUiHandles>(StringComparer.OrdinalIgnoreCase);
        private string? _openAppExe;
        private int _appTileColumns = 8;
        private bool _tileDragActive;

        private sealed class AppTileUiHandles
        {
            public FocusAppConfig App { get; init; } = null!;
            public Button Tile { get; init; } = null!;
            public FrameworkElement Icon { get; init; } = null!;
            public Ellipse RouteDot { get; init; } = null!;
            public Ellipse PlayingDot { get; init; } = null!;
        }

        // Floating toast overlay
        private Border _toastBorder = null!;
        private TextBlock _toastText = null!;
        private Button _toastUndoBtn = null!;

        private static readonly Style KeyboardFocusStyle = CreateKeyboardFocusStyle();
        private static readonly FontFamily UiFont = new FontFamily("Segoe UI Variable Text, Segoe UI");

        // Vector icon paths (24x24 viewbox; v2.5.1 smooth 8-tooth Fluent gear matching CamTune & CalQuick)
        private const string GeoPin = "M12,17 L12,22 M9,10.8 C9,11.6 8.5,12.2 7.9,12.5 L6.1,13.4 C5.4,13.8 5,14.5 5,15.2 L5,16 L19,16 L19,15.2 C19,14.5 18.6,13.8 17.9,13.4 L16.1,12.5 C15.5,12.2 15,11.6 15,10.8 L15,6 L16,5 L16,4 L8,4 L8,5 L9,6 Z";
        private const string GeoGear = "M12,8.8 A3.2,3.2 0 1,0 12,15.2 A3.2,3.2 0 1,0 12,8.8 Z M19.4,15 a1.65,1.65 0 0,0 .33,1.82 l.06,.06 a2,2 0 1,1 -2.83,2.83 l-.06,-.06 a1.65,1.65 0 0,0 -1.82,-.33 a1.65,1.65 0 0,0 -1,1.51 V21 a2,2 0 1,1 -4,0 v-.09 A1.65,1.65 0 0,0 9,19.4 a1.65,1.65 0 0,0 -1.82,.33 l-.06,.06 a2,2 0 1,1 -2.83,-2.83 l.06,-.06 a1.65,1.65 0 0,0 .33,-1.82 a1.65,1.65 0 0,0 -1.51,-1 H3 a2,2 0 1,1 0,-4 h.09 A1.65,1.65 0 0,0 4.6,9 a1.65,1.65 0 0,0 -.33,-1.82 l-.06,-.06 a2,2 0 1,1 2.83,-2.83 l.06,.06 a1.65,1.65 0 0,0 1.82,.33 h.01 a1.65,1.65 0 0,0 1,-1.51 V3 a2,2 0 1,1 4,0 v.09 a1.65,1.65 0 0,0 1,1.51 h.01 a1.65,1.65 0 0,0 1.82,-.33 l.06,-.06 a2,2 0 1,1 2.83,2.83 l-.06,.06 a1.65,1.65 0 0,0 -.33,1.82 v.01 a1.65,1.65 0 0,0 1.51,1 H21 a2,2 0 1,1 0,4 h-.09 a1.65,1.65 0 0,0 -1.51,1 Z";
        private const string GeoMinimize = "M6,12 L18,12";
        private const string GeoSpeaker = "M3,9 L7,9 L12,4 L12,20 L7,15 L3,15 Z M15.5,8.5 C16.9,9.9 16.9,14.1 15.5,15.5 M18.2,5.8 C21.1,8.7 21.1,15.3 18.2,18.2";
        private const string GeoSpeakerMuted = "M3,9 L7,9 L12,4 L12,20 L7,15 L3,15 Z M15,9 L21,15 M21,9 L15,15";
        private const string GeoMic = "M12,3 C10.3,3 9,4.3 9,6 L9,12 C9,13.7 10.3,15 12,15 C13.7,15 15,13.7 15,12 L15,6 C15,4.3 13.7,3 12,3 Z M6,11 C6,14.3 8.7,17 12,17 C15.3,17 18,14.3 18,11 M12,17 L12,21 M9,21 L15,21";
        private const string GeoMicMuted = "M12,3 C10.3,3 9,4.3 9,6 L9,12 C9,13.7 10.3,15 12,15 C13.7,15 15,13.7 15,12 L15,6 C15,4.3 13.7,3 12,3 Z M6,11 C6,14.3 8.7,17 12,17 C15.3,17 18,14.3 18,11 M12,17 L12,21 M4,4 L20,20";
        private const string GeoSearch = "M11,4 A7,7 0 1,0 11,18 A7,7 0 1,0 11,4 Z M16.2,16.2 L20,20";
        private const string GeoChevronDown = "M6,9 L12,15 L18,9";
        private const string GeoChevronRight = "M9,6 L15,12 L9,18";
        private const string GeoMonitor = "M3,4 H21 V16 H3 Z M8,20 H16 M12,16 V20";

        public MainWindow() : this(isEmbeddedHost: false) { }

        internal MainWindow(bool isEmbeddedHost)
        {
            _isEmbeddedHost = isEmbeddedHost;
            _settings = SettingsManager.Load();
            _widthDip = Math.Clamp(_settings.WidthDip, MinWidthDip, MaxWidthDip);
            _customHeightDip = _settings.CustomHeightDip;
            _audio = new AudioEngine();
            _discovery = new AppDiscoveryService();
            _hotkeys = new HotkeyManager();
            _tray = isEmbeddedHost ? null : new TrayIconManager();

            _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
            _pollTimer.Tick += (_, _) => PollAppsAndSessions();

            ConfigureWindow();
            ApplyThemeResources();
            ApplyScrollBarResources();
            BuildUi();
            ApplyThemeVisuals();
            WireEvents();
            RefreshDevicesAndUi(reapplyPinnedRoutes: true);

            _pollTimer.Start();
        }

        private void ConfigureWindow()
        {
            Title = "AudioRoute";
            WindowStartupLocation = WindowStartupLocation.Manual;
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = _settings.AlwaysOnTop;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            Icon = LoadEmbeddedWindowIcon();
        }

        private static ImageSource? LoadEmbeddedPngImage(string resourceName)
        {
            try
            {
                using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
                if (stream == null) return null;
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = stream;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch
            {
                return null;
            }
        }

        private static ImageSource? LoadEmbeddedWindowIcon()
        {
            try
            {
                using var stream = Assembly.GetExecutingAssembly()
                    .GetManifestResourceStream("AudioRoute.assets.audioroute.ico");
                if (stream == null) return null;
                var frame = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                frame.Freeze();
                return frame;
            }
            catch
            {
                return null;
            }
        }

        private void ApplyThemeResources()
        {
            _isLightTheme = ThemePalette.ResolveIsLight(_settings.ThemePreference);
            ThemePalette.ApplyToResources(Resources, _isLightTheme);
        }

        private void ApplyThemeVisuals()
        {
            var palette = _isLightTheme ? ThemePalette.Light : ThemePalette.Dark;
            if (_cardShadow != null)
            {
                _cardShadow.Opacity = palette.ShadowOpacity;
            }
            UpdateThemeModeButtonsUi();
        }

        private void SetThemePreference(string mode, bool save, bool toast)
        {
            string normalized = SettingsManager.NormalizeThemePreference(mode);
            _settings.ThemePreference = normalized;
            if (save) SettingsManager.Save(_settings);

            ApplyThemeResources();
            ApplyThemeVisuals();

            if (toast)
            {
                string detail = normalized == "Auto"
                    ? $"Auto ({(_isLightTheme ? "Light" : "Dark")})"
                    : normalized;
                ShowToast("Theme: " + detail);
            }
        }

        private void UpdateThemeModeButtonsUi()
        {
            string pref = SettingsManager.NormalizeThemePreference(_settings.ThemePreference);
            if (_themeStatusTag != null)
            {
                _themeStatusTag.Text = pref == "Auto"
                    ? $"Windows {(_isLightTheme ? "Light" : "Dark")}"
                    : pref;
            }

            foreach (var item in _themeModeButtons)
            {
                bool active = string.Equals(item.Mode, pref, StringComparison.OrdinalIgnoreCase);
                BindRes(item.Button, Control.BackgroundProperty, active ? "BrushAccentBg" : "BrushControlBg");
                BindRes(item.Button, Control.BorderBrushProperty, active ? "BrushAccent" : "BrushSectionBorder");
                BindRes(item.Label, TextBlock.ForegroundProperty, active ? "BrushAccent" : "BrushTextSecondary");
                item.Label.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            }
        }

        private void BuildUi()
        {
            var outer = new Grid { Margin = new Thickness(10) };

            _cardShadow = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 20,
                ShadowDepth = 5,
                Opacity = _isLightTheme ? ThemePalette.Light.ShadowOpacity : ThemePalette.Dark.ShadowOpacity
            };

            // §2.1: Explicit logical dimensions on _cardBorder inside a LayoutTransform host so vector scaling and 2-axis resizing compose cleanly
            var scaleHost = new Grid
            {
                LayoutTransform = _uiScale
            };

            var cardBorder = new Border
            {
                Width = _widthDip,
                Height = _customHeightDip ?? double.NaN,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(12, 10, 12, 11),
                Effect = _cardShadow
            };
            BindRes(cardBorder, Border.BackgroundProperty, "BrushCardBg");
            BindRes(cardBorder, Border.BorderBrushProperty, "BrushCardBorder");
            _cardBorder = cardBorder;

            var rootGrid = new Grid();
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // 1. Header Bar (ONLY _titleDragArea acts as drag handle; _micMutedPill is excluded from HTCAPTION)
            var header = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleDragBorder = new Border
            {
                Background = Brushes.Transparent,
                Padding = new Thickness(2, 4, 6, 4),
                Cursor = Cursors.SizeAll,
                ToolTip = "Drag here to move widget"
            };

            var titleGrid = new Grid { VerticalAlignment = VerticalAlignment.Center };
            titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var headerLogoHost = new Grid
            {
                Width = 22,
                Height = 20,
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center
            };

            var headerLogoSrc = LoadEmbeddedPngImage("AudioRoute.assets.audioroute.png");
            if (headerLogoSrc != null)
            {
                var headerLogoImg = new Image
                {
                    Source = headerLogoSrc,
                    Width = 20,
                    Height = 20,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                    SnapsToDevicePixels = true
                };
                RenderOptions.SetBitmapScalingMode(headerLogoImg, BitmapScalingMode.HighQuality);
                headerLogoHost.Children.Add(headerLogoImg);
            }

            _headerStatusDot = new Ellipse
            {
                Width = 8,
                Height = 8,
                StrokeThickness = 1.5,
                HorizontalAlignment = headerLogoSrc != null ? HorizontalAlignment.Right : HorizontalAlignment.Center,
                VerticalAlignment = headerLogoSrc != null ? VerticalAlignment.Top : VerticalAlignment.Center,
                Margin = headerLogoSrc != null ? new Thickness(0, -1, -1, 0) : new Thickness(0)
            };
            BindRes(_headerStatusDot, Shape.FillProperty, "BrushSuccess");
            BindRes(_headerStatusDot, Shape.StrokeProperty, "BrushCardBg");
            headerLogoHost.Children.Add(_headerStatusDot);
            titleGrid.Children.Add(headerLogoHost);

            var titleText = new TextBlock
            {
                Text = "AudioRoute",
                FontFamily = UiFont,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(titleText, TextBlock.ForegroundProperty, "BrushTextPrimary");
            Grid.SetColumn(titleText, 1);
            titleGrid.Children.Add(titleText);

            var pillLabel = new TextBlock
            {
                Text = "Mic Muted",
                FontFamily = UiFont,
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(pillLabel, TextBlock.ForegroundProperty, "BrushError");
            _micMutedPill = CreateSemanticButton(pillLabel, new Thickness(7, 2, 7, 2), 9);
            BindRes(_micMutedPill, Control.BackgroundProperty, "BrushErrorBg");
            BindRes(_micMutedPill, Control.BorderBrushProperty, "BrushError");
            _micMutedPill.Margin = new Thickness(6, 0, 0, 0);
            _micMutedPill.VerticalAlignment = VerticalAlignment.Center;
            _micMutedPill.ToolTip = "Click to unmute system microphone";
            _micMutedPill.Visibility = Visibility.Collapsed;
            _micMutedPill.Click += (_, _) => ToggleSystemMuteAndSync(EDataFlow.Capture, showToast: true);
            Grid.SetColumn(_micMutedPill, 2);
            titleGrid.Children.Add(_micMutedPill);

            titleDragBorder.Child = titleGrid;
            titleDragBorder.MouseLeftButtonDown += (_, e) =>
            {
                if (_micMutedPill.Visibility == Visibility.Visible && _micMutedPill.IsMouseOver) return;
                if (e.LeftButton == MouseButtonState.Pressed)
                {
                    try { DragMove(); } catch { }
                }
            };
            _titleDragArea = titleDragBorder;
            header.Children.Add(titleDragBorder);

            var headerActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(headerActions, 1);

            var (pinBtn, pinIcon) = CreateHeaderIconButton(GeoPin, "Always on Top", _settings.AlwaysOnTop ? "BrushAccent" : "BrushTextSecondary");
            _pinBtn = pinBtn;
            _pinIcon = pinIcon;
            _pinBtn.Click += (_, _) => ToggleTopmost();

            var (settingsBtn, settingsIcon) = CreateHeaderIconButton(GeoGear, "Settings, Aliases & Compact Mode");
            _settingsBtn = settingsBtn;
            _settingsIcon = settingsIcon;
            _settingsBtn.Click += (_, _) => ToggleSettingsView();

            var (minBtn, _) = CreateHeaderIconButton(GeoMinimize, "Hide to System Tray (Ctrl+Alt+M to restore)");
            minBtn.Click += (_, _) => HideToTray();

            headerActions.Children.Add(_pinBtn);
            headerActions.Children.Add(_settingsBtn);
            headerActions.Children.Add(minBtn);
            header.Children.Add(headerActions);
            Grid.SetRow(header, 0);
            rootGrid.Children.Add(header);

            // 2. Scrollable content region (touch panning enabled; cancelled automatically while dragging a card or device)
            _mainScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                PanningMode = PanningMode.VerticalOnly,
                MaxHeight = 560
            };
            _mainScroll.ManipulationStarting += (_, e) =>
            {
                if (_activeDrag != null)
                {
                    e.Cancel();
                    e.Handled = true;
                }
            };

            var bodyHost = new StackPanel();

            // 2A. Dedicated Settings View
            _settingsView = BuildSettingsView();
            _settingsView.Visibility = Visibility.Collapsed;
            bodyHost.Children.Add(_settingsView);

            // 2B. Dedicated Add App View
            _addAppPicker = BuildAddAppPicker();
            _addAppPicker.Visibility = Visibility.Collapsed;
            bodyHost.Children.Add(_addAppPicker);

            // 2C. Main Audio View
            _mainAudioView = new StackPanel();
            _sysDefaultCard = BuildSystemDefaultCard();
            _mainAudioView.Children.Add(_sysDefaultCard);
            _focusAppsHeader = BuildFocusAppsHeader();
            _mainAudioView.Children.Add(_focusAppsHeader);

            _routingHintPanel = BuildRoutingHintPanel();
            _routingHintPanel.Visibility = Visibility.Collapsed;
            _mainAudioView.Children.Add(_routingHintPanel);

            _focusAppsPanel = new StackPanel();
            _mainAudioView.Children.Add(_focusAppsPanel);

            bodyHost.Children.Add(_mainAudioView);
            _mainScroll.Content = bodyHost;
            Grid.SetRow(_mainScroll, 1);
            rootGrid.Children.Add(_mainScroll);

            // 3. Floating Toast Overlay (non-resizing; click-through for normal toasts, interactive for Undo)
            var toastGrid = new Grid();
            toastGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            toastGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _toastText = new TextBlock
            {
                FontFamily = UiFont,
                FontSize = 11.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(_toastText, TextBlock.ForegroundProperty, "BrushToastText");
            toastGrid.Children.Add(_toastText);

            var undoLabel = new TextBlock
            {
                Text = "Undo",
                FontFamily = UiFont,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold
            };
            BindRes(undoLabel, TextBlock.ForegroundProperty, "BrushAccentFg");
            _toastUndoBtn = CreateAccentButton(undoLabel, new Thickness(9, 3, 9, 3), 6);
            _toastUndoBtn.Margin = new Thickness(8, 0, 0, 0);
            _toastUndoBtn.VerticalAlignment = VerticalAlignment.Center;
            _toastUndoBtn.Visibility = Visibility.Collapsed;
            _toastUndoBtn.Click += (_, _) => UndoLastRemove();
            Grid.SetColumn(_toastUndoBtn, 1);
            toastGrid.Children.Add(_toastUndoBtn);

            _toastBorder = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(4, 0, 4, 2),
                VerticalAlignment = VerticalAlignment.Bottom,
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed,
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 12,
                    ShadowDepth = 2,
                    Opacity = 0.5
                },
                Child = toastGrid
            };
            BindRes(_toastBorder, Border.BackgroundProperty, "BrushToastBg");
            BindRes(_toastBorder, Border.BorderBrushProperty, "BrushAccent");

            var cardGrid = new Grid();
            cardGrid.Children.Add(rootGrid);
            cardGrid.Children.Add(_toastBorder);

            cardBorder.Child = cardGrid;
            scaleHost.Children.Add(cardBorder);

            // Subtle bottom-right diagonal resize grip mark (§2.1)
            _resizeGripVisual = new Path
            {
                Data = Geometry.Parse("M3,9 L9,3 M6.5,9 L9,6.5"),
                Width = 10,
                Height = 10,
                StrokeThickness = 1.4,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 5, 5),
                Opacity = 0.5,
                IsHitTestVisible = false
            };
            BindRes(_resizeGripVisual, Shape.StrokeProperty, "BrushTextSecondary");
            scaleHost.Children.Add(_resizeGripVisual);

            AttachResizeGrips(scaleHost);

            outer.Children.Add(scaleHost);
            Content = outer;

            UpdateHeaderButtonVisuals();
        }

        private Border BuildSettingsView()
        {
            var container = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(11)
            };
            BindRes(container, Border.BackgroundProperty, "BrushSectionBg");
            BindRes(container, Border.BorderBrushProperty, "BrushSectionBorder");

            var stack = new StackPanel();

            // Back + Settings title
            var topBar = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });

            var backLbl = new TextBlock { Text = "← Back", FontSize = 11.5, FontWeight = FontWeights.Medium };
            BindRes(backLbl, TextBlock.ForegroundProperty, "BrushTextPrimary");
            var backBtn = CreateStyledButton(backLbl, new Thickness(8, 4, 8, 4), 6);
            backBtn.Click += (_, _) => ToggleSettingsView();
            topBar.Children.Add(backBtn);

            var title = new TextBlock
            {
                Text = "SETTINGS",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(title, TextBlock.ForegroundProperty, "BrushTextSecondary");
            Grid.SetColumn(title, 1);
            topBar.Children.Add(title);
            stack.Children.Add(topBar);

            // §4.2: Outputs & Aliases + Inputs & Aliases placed at the top of Settings
            var outSection = BuildDeviceVisibilityCard("OUTPUTS & ALIASES", "BrushAccent", out _outputsCountText, out _hideOutputsPanel);
            outSection.Margin = new Thickness(0, 0, 0, 8);
            stack.Children.Add(outSection);

            var inSection = BuildDeviceVisibilityCard("INPUTS & ALIASES", "BrushSuccess", out _inputsCountText, out _hideInputsPanel);
            inSection.Margin = new Thickness(0, 0, 0, 8);
            stack.Children.Add(inSection);

            // General toggles card (Fluent pill toggle switches)
            stack.Children.Add(BuildGeneralTogglesCard());

            if (!_isEmbeddedHost)
            {
                // UI Size (Per-Monitor Scale) card
                stack.Children.Add(BuildUiScaleCard());

                // Appearance (Theme Sync) card
                stack.Children.Add(BuildAppearanceCard());

                // Bottom utility buttons
                var btnRow = new Grid { Margin = new Thickness(0, 2, 0, 0) };
                btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
                btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var resetLbl = new TextBlock { Text = "Reset Position & Size", FontSize = 11.5 };
                BindRes(resetLbl, TextBlock.ForegroundProperty, "BrushTextPrimary");
                var resetBtn = CreateStyledButton(resetLbl, new Thickness(8, 6, 8, 6), 7);
                resetBtn.Click += (_, _) => ResetPositionAndSize(showToast: true);
                btnRow.Children.Add(resetBtn);

                var quitLbl = new TextBlock { Text = "Quit App", FontSize = 11.5, FontWeight = FontWeights.Medium };
                BindRes(quitLbl, TextBlock.ForegroundProperty, "BrushError");
                var quitBtn = CreateStyledButton(quitLbl, new Thickness(8, 6, 8, 6), 7);
                quitBtn.Click += (_, _) => QuitApp();
                Grid.SetColumn(quitBtn, 2);
                btnRow.Children.Add(quitBtn);

                stack.Children.Add(btnRow);
            }
            else
            {
                var hostNote = new TextBlock
                {
                    Text = "Window behavior, appearance, hotkeys, and UI size are managed in PopDeck Settings.",
                    FontSize = 10.5,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(2, 2, 2, 0)
                };
                BindRes(hostNote, TextBlock.ForegroundProperty, "BrushTextSecondary");
                stack.Children.Add(hostNote);
            }

            stack.Children.Add(CreateVersionLine());
            container.Child = stack;
            return container;
        }

        /// <summary>Last line of Settings: the version that is running.</summary>
        private static string VersionText => $"AudioRoute version {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)}";

        private static TextBlock CreateVersionLine()
        {
            var line = new TextBlock
            {
                Text = VersionText,
                FontSize = 10.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 8, 0, 0)
            };
            BindRes(line, TextBlock.ForegroundProperty, "BrushTextSecondary");
            return line;
        }

        private Border BuildUiScaleCard()
        {
            var card = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 8, 10, 9),
                Margin = new Thickness(0, 0, 0, 8)
            };
            BindRes(card, Border.BackgroundProperty, "BrushControlBg");
            BindRes(card, Border.BorderBrushProperty, "BrushSectionBorder");

            var stack = new StackPanel();

            var hdr = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var hdrLbl = new TextBlock
            {
                Text = "UI SIZE (THIS MONITOR)",
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(hdrLbl, TextBlock.ForegroundProperty, "BrushAccent");
            hdr.Children.Add(hdrLbl);

            _scaleMonitorTag = new TextBlock
            {
                Text = "Display 1",
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(_scaleMonitorTag, TextBlock.ForegroundProperty, "BrushTextSecondary");
            Grid.SetColumn(_scaleMonitorTag, 1);
            hdr.Children.Add(_scaleMonitorTag);
            stack.Children.Add(hdr);

            // Stepper row: [ - ]  100%  [ + ]
            var row = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });

            var minusLbl = new TextBlock { Text = "−", FontSize = 16, FontWeight = FontWeights.SemiBold };
            BindRes(minusLbl, TextBlock.ForegroundProperty, "BrushTextPrimary");
            var minusBtn = CreateStyledButton(minusLbl, new Thickness(0), 7);
            minusBtn.Height = 32;
            minusBtn.ToolTip = "Smaller (Ctrl -)";
            minusBtn.Click += (_, _) => AdjustCurrentMonitorScale(-10);
            row.Children.Add(minusBtn);

            _scalePercentText = new TextBlock
            {
                Text = "100%",
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            Typography.SetNumeralAlignment(_scalePercentText, FontNumeralAlignment.Tabular);
            BindRes(_scalePercentText, TextBlock.ForegroundProperty, "BrushTextPrimary");
            var resetScaleBtn = CreateStyledButton(_scalePercentText, new Thickness(6, 4, 6, 4), 7);
            resetScaleBtn.Height = 32;
            resetScaleBtn.Margin = new Thickness(6, 0, 6, 0);
            resetScaleBtn.Background = Brushes.Transparent;
            resetScaleBtn.ToolTip = "Tap to reset to 100% (Ctrl 0)";
            resetScaleBtn.Click += (_, _) => SetCurrentMonitorScale(100, save: true, toast: true);
            Grid.SetColumn(resetScaleBtn, 1);
            row.Children.Add(resetScaleBtn);

            var plusLbl = new TextBlock { Text = "+", FontSize = 16, FontWeight = FontWeights.SemiBold };
            BindRes(plusLbl, TextBlock.ForegroundProperty, "BrushTextPrimary");
            var plusBtn = CreateStyledButton(plusLbl, new Thickness(0), 7);
            plusBtn.Height = 32;
            plusBtn.ToolTip = "Larger (Ctrl +)";
            plusBtn.Click += (_, _) => AdjustCurrentMonitorScale(10);
            Grid.SetColumn(plusBtn, 2);
            row.Children.Add(plusBtn);

            stack.Children.Add(row);

            // Quick touch preset pills: 100%, 125%, 145%
            var presets = new Grid();
            presets.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            presets.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            presets.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            presets.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            presets.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            int[] presetVals = { 100, 125, 145 };
            string[] presetLabels = { "100% Normal", "125% Touch", "145% Large" };
            _scalePresetButtons.Clear();
            for (int i = 0; i < presetVals.Length; i++)
            {
                int target = presetVals[i];
                var lbl = new TextBlock { Text = presetLabels[i], FontSize = 10.5 };
                BindRes(lbl, TextBlock.ForegroundProperty, "BrushTextSecondary");
                var btn = CreateStyledButton(lbl, new Thickness(4, 5, 4, 5), 6);
                btn.Click += (_, _) => SetCurrentMonitorScale(target, save: true, toast: true);
                Grid.SetColumn(btn, i * 2);
                presets.Children.Add(btn);
                _scalePresetButtons.Add((target, btn, lbl));
            }
            stack.Children.Add(presets);

            card.Child = stack;
            return card;
        }

        private Border BuildAppearanceCard()
        {
            var card = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 8, 10, 9),
                Margin = new Thickness(0, 0, 0, 8)
            };
            BindRes(card, Border.BackgroundProperty, "BrushControlBg");
            BindRes(card, Border.BorderBrushProperty, "BrushSectionBorder");

            var stack = new StackPanel();

            var hdr = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var hdrLbl = new TextBlock
            {
                Text = "APPEARANCE",
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(hdrLbl, TextBlock.ForegroundProperty, "BrushAccent");
            hdr.Children.Add(hdrLbl);

            _themeStatusTag = new TextBlock
            {
                Text = "Windows Dark",
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(_themeStatusTag, TextBlock.ForegroundProperty, "BrushTextSecondary");
            Grid.SetColumn(_themeStatusTag, 1);
            hdr.Children.Add(_themeStatusTag);
            stack.Children.Add(hdr);

            var modesGrid = new Grid();
            modesGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            modesGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            modesGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            modesGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            modesGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            string[] modes = { "Auto", "Dark", "Light" };
            _themeModeButtons.Clear();
            for (int i = 0; i < modes.Length; i++)
            {
                string targetMode = modes[i];
                var lbl = new TextBlock { Text = targetMode, FontSize = 11.5 };
                BindRes(lbl, TextBlock.ForegroundProperty, "BrushTextSecondary");
                var btn = CreateStyledButton(lbl, new Thickness(6, 5, 6, 5), 6);
                btn.ToolTip = targetMode == "Auto"
                    ? "Follow Windows 11 Light/Dark app theme live"
                    : $"Always use {targetMode} theme";
                btn.Click += (_, _) => SetThemePreference(targetMode, save: true, toast: true);
                Grid.SetColumn(btn, i * 2);
                modesGrid.Children.Add(btn);
                _themeModeButtons.Add((targetMode, btn, lbl));
            }
            stack.Children.Add(modesGrid);

            card.Child = stack;
            return card;
        }

        private Border BuildGeneralTogglesCard()
        {
            var card = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 0, 0, 8)
            };
            BindRes(card, Border.BackgroundProperty, "BrushControlBg");
            BindRes(card, Border.BorderBrushProperty, "BrushSectionBorder");

            var stack = new StackPanel();

            var compactStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var compactTitle = new TextBlock { Text = "Compact Mode", FontSize = 12 };
            BindRes(compactTitle, TextBlock.ForegroundProperty, "BrushTextPrimary");
            var compactSub = new TextBlock { Text = "Hide volume sliders (keep 1-tap buttons & mute)", FontSize = 10.5, TextWrapping = TextWrapping.Wrap };
            BindRes(compactSub, TextBlock.ForegroundProperty, "BrushTextSecondary");
            compactStack.Children.Add(compactTitle);
            compactStack.Children.Add(compactSub);

            _chkCompact = CreateFluentToggleSwitch(compactStack, _settings.CompactMode, "BrushAccent");
            _chkCompact.Checked += (_, _) => { if (!_updatingUi) SetCompactMode(true, showToast: true); };
            _chkCompact.Unchecked += (_, _) => { if (!_updatingUi) SetCompactMode(false, showToast: true); };
            stack.Children.Add(_chkCompact);

            if (_isEmbeddedHost)
            {
                card.Child = stack;
                return card;
            }

            var compactDivider = new Border { Height = 1, Margin = new Thickness(0, 7, 0, 7) };
            BindRes(compactDivider, Border.BackgroundProperty, "BrushSectionBorder");
            stack.Children.Add(compactDivider);

            var startupTitle = new TextBlock { Text = "Start with Windows", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            BindRes(startupTitle, TextBlock.ForegroundProperty, "BrushTextPrimary");
            _chkStartup = CreateFluentToggleSwitch(startupTitle, SettingsManager.IsStartWithWindowsEnabled(), "BrushAccent");
            _chkStartup.Click += (_, _) =>
            {
                bool enable = _chkStartup.IsChecked == true;
                if (SettingsManager.SetStartWithWindows(enable))
                {
                    ShowToast(enable ? "Auto-start enabled" : "Auto-start disabled");
                }
                else
                {
                    _chkStartup.IsChecked = SettingsManager.IsStartWithWindowsEnabled();
                    ShowToast("Failed to update Windows startup setting");
                }
            };
            stack.Children.Add(_chkStartup);

            var startMinDivider = new Border { Height = 1, Margin = new Thickness(0, 7, 0, 7) };
            BindRes(startMinDivider, Border.BackgroundProperty, "BrushSectionBorder");
            stack.Children.Add(startMinDivider);

            var startMinStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var startMinTitle = new TextBlock { Text = "Start Minimized to Tray", FontSize = 12 };
            BindRes(startMinTitle, TextBlock.ForegroundProperty, "BrushTextPrimary");
            var startMinSub = new TextBlock { Text = "Start hidden in tray; otherwise remember last state", FontSize = 10.5, TextWrapping = TextWrapping.Wrap };
            BindRes(startMinSub, TextBlock.ForegroundProperty, "BrushTextSecondary");
            startMinStack.Children.Add(startMinTitle);
            startMinStack.Children.Add(startMinSub);

            _chkStartMin = CreateFluentToggleSwitch(startMinStack, _settings.StartMinimized, "BrushAccent");
            _chkStartMin.Click += (_, _) =>
            {
                if (_updatingUi) return;
                _settings.StartMinimized = _chkStartMin.IsChecked == true;
                SettingsManager.Save(_settings);
                ShowToast(_settings.StartMinimized ? "Start minimized enabled" : "Start minimized disabled (remembers last state)");
            };
            stack.Children.Add(_chkStartMin);

            var divider = new Border { Height = 1, Margin = new Thickness(0, 7, 0, 7) };
            BindRes(divider, Border.BackgroundProperty, "BrushSectionBorder");
            stack.Children.Add(divider);

            var hkStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var hkTitle = new TextBlock { Text = "Global Hotkey", FontSize = 12 };
            BindRes(hkTitle, TextBlock.ForegroundProperty, "BrushTextPrimary");
            var hkSub = new TextBlock { Text = "Ctrl+Alt+M show/hide", FontSize = 10.5, TextWrapping = TextWrapping.Wrap };
            BindRes(hkSub, TextBlock.ForegroundProperty, "BrushTextSecondary");
            hkStack.Children.Add(hkTitle);
            hkStack.Children.Add(hkSub);

            _chkHotkeys = CreateFluentToggleSwitch(hkStack, _settings.HotkeysEnabled, "BrushAccent");
            _chkHotkeys.Click += (_, _) =>
            {
                _settings.HotkeysEnabled = _chkHotkeys.IsChecked == true;
                SettingsManager.Save(_settings);
                var failed = _hotkeys.SetEnabled(_settings.HotkeysEnabled);
                if (failed.Count > 0)
                {
                    ShowToast("Hotkey in use by another app: " + string.Join(", ", failed));
                }
            };
            stack.Children.Add(_chkHotkeys);

            card.Child = stack;
            return card;
        }

        private Border BuildDeviceVisibilityCard(string headerTitle, string accentResKey, out TextBlock countText, out StackPanel listPanel)
        {
            var card = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 8, 10, 8)
            };
            BindRes(card, Border.BackgroundProperty, "BrushControlBg");
            BindRes(card, Border.BorderBrushProperty, "BrushSectionBorder");

            var stack = new StackPanel();
            var hdrGrid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var hdrLbl = new TextBlock
            {
                Text = headerTitle,
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(hdrLbl, TextBlock.ForegroundProperty, accentResKey);
            hdrGrid.Children.Add(hdrLbl);

            countText = new TextBlock
            {
                Text = "0/0 shown",
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(countText, TextBlock.ForegroundProperty, "BrushTextSecondary");
            Grid.SetColumn(countText, 1);
            hdrGrid.Children.Add(countText);

            var divider = new Border { Height = 1, Margin = new Thickness(0, 0, 0, 6) };
            BindRes(divider, Border.BackgroundProperty, "BrushSectionBorder");

            listPanel = new StackPanel();
            stack.Children.Add(hdrGrid);
            stack.Children.Add(divider);
            stack.Children.Add(listPanel);
            card.Child = stack;
            return card;
        }

        private Border BuildSystemDefaultCard()
        {
            var card = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(8, 7, 8, 7),
                Margin = new Thickness(0, 0, 0, 8)
            };
            BindRes(card, Border.BackgroundProperty, "BrushSystemSectionBg");
            BindRes(card, Border.BorderBrushProperty, "BrushSectionBorder");

            // §3.1: Side-by-side 2-column Out | In split separated by 1 px vertical divider
            var splitGrid = new Grid();
            splitGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            splitGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            splitGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Left Column — Output (Cyan Accent)
            var outCol = new StackPanel { Margin = new Thickness(0, 0, 7, 0) };
            var outTopRow = new Grid { MinHeight = 26 };
            outTopRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            outTopRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _sysOutMuteIcon = CreateIcon(GeoSpeaker, "BrushAccent", 13);
            _sysOutMuteBtn = CreateSemanticButton(_sysOutMuteIcon, new Thickness(0), 6);
            _sysOutMuteBtn.Width = 24;
            _sysOutMuteBtn.Height = 24;
            _sysOutMuteBtn.VerticalAlignment = VerticalAlignment.Center;
            _sysOutMuteBtn.ToolTip = "Mute Output";
            _sysOutMuteBtn.Click += (_, _) => ToggleSystemMuteAndSync(EDataFlow.Render, showToast: false);
            outTopRow.Children.Add(_sysOutMuteBtn);

            _sysOutSliderRow = BuildSlimSliderRow(
                "BrushAccent",
                out _sysOutSlider,
                out _sysOutVolText,
                val =>
                {
                    _audio.SetSystemVolume(EDataFlow.Render, val);
                    _sysOutVolText.Text = val + "%";
                });
            _sysOutSliderRow.Margin = new Thickness(5, -1, 0, -1);
            Grid.SetColumn(_sysOutSliderRow, 1);
            outTopRow.Children.Add(_sysOutSliderRow);

            _sysOutCompactLabel = new TextBlock
            {
                Text = "Output",
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0),
                Visibility = Visibility.Collapsed
            };
            BindRes(_sysOutCompactLabel, TextBlock.ForegroundProperty, "BrushAccent");
            Grid.SetColumn(_sysOutCompactLabel, 1);
            outTopRow.Children.Add(_sysOutCompactLabel);
            outCol.Children.Add(outTopRow);

            _sysOutChipsPanel = new UniformGrid
            {
                Columns = 2,
                Margin = new Thickness(-2, 5, -2, -2)
            };
            outCol.Children.Add(_sysOutChipsPanel);
            Grid.SetColumn(outCol, 0);
            splitGrid.Children.Add(outCol);

            // Vertical 1 px divider
            var vDivider = new Border
            {
                Width = 1,
                Margin = new Thickness(0, 2, 0, 2)
            };
            BindRes(vDivider, Border.BackgroundProperty, "BrushSectionBorder");
            Grid.SetColumn(vDivider, 1);
            splitGrid.Children.Add(vDivider);

            // Right Column — Input / Mic (Green Accent)
            var inCol = new StackPanel { Margin = new Thickness(7, 0, 0, 0) };
            var inTopRow = new Grid { MinHeight = 26 };
            inTopRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            inTopRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _sysInMuteIcon = CreateIcon(GeoMic, "BrushSuccess", 13);
            _sysInMuteBtn = CreateSemanticButton(_sysInMuteIcon, new Thickness(0), 6);
            _sysInMuteBtn.Width = 24;
            _sysInMuteBtn.Height = 24;
            _sysInMuteBtn.VerticalAlignment = VerticalAlignment.Center;
            _sysInMuteBtn.ToolTip = "Mute Microphone";
            _sysInMuteBtn.Click += (_, _) => ToggleSystemMuteAndSync(EDataFlow.Capture, showToast: false);
            inTopRow.Children.Add(_sysInMuteBtn);

            _sysInSliderRow = BuildSlimSliderRow(
                "BrushSuccess",
                out _sysInSlider,
                out _sysInVolText,
                val =>
                {
                    _audio.SetSystemVolume(EDataFlow.Capture, val);
                    _sysInVolText.Text = val + "%";
                });
            _sysInSliderRow.Margin = new Thickness(5, -1, 0, -1);
            Grid.SetColumn(_sysInSliderRow, 1);
            inTopRow.Children.Add(_sysInSliderRow);

            _sysInCompactLabel = new TextBlock
            {
                Text = "Mic",
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0),
                Visibility = Visibility.Collapsed
            };
            BindRes(_sysInCompactLabel, TextBlock.ForegroundProperty, "BrushSuccess");
            Grid.SetColumn(_sysInCompactLabel, 1);
            inTopRow.Children.Add(_sysInCompactLabel);
            inCol.Children.Add(inTopRow);

            _sysInChipsPanel = new UniformGrid
            {
                Columns = 2,
                Margin = new Thickness(-2, 5, -2, -2)
            };
            inCol.Children.Add(_sysInChipsPanel);
            Grid.SetColumn(inCol, 2);
            splitGrid.Children.Add(inCol);

            card.Child = splitGrid;
            return card;
        }

        private Grid BuildFocusAppsHeader()
        {
            var grid = new Grid { Margin = new Thickness(2, 0, 2, 6) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var title = new TextBlock
            {
                Text = "FOCUS APPS",
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(title, TextBlock.ForegroundProperty, "BrushTextSecondary");
            left.Children.Add(title);

            var hintLbl = new TextBlock
            {
                Text = "?",
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(hintLbl, TextBlock.ForegroundProperty, "BrushTextSecondary");

            var hintCircle = new Border
            {
                Width = 20,
                Height = 20,
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = hintLbl
            };
            BindRes(hintCircle, Border.BackgroundProperty, "BrushControlBg");
            BindRes(hintCircle, Border.BorderBrushProperty, "BrushSectionBorder");

            _routingHintBtn = CreateSemanticButton(hintCircle, new Thickness(0), 8);
            _routingHintBtn.Width = 30;
            _routingHintBtn.Height = 30;
            _routingHintBtn.Margin = new Thickness(2, -5, 0, -5);
            _routingHintBtn.Background = Brushes.Transparent;
            _routingHintBtn.BorderBrush = Brushes.Transparent;
            _routingHintBtn.ToolTip = "How per-app routing works with Teams / Zoom";
            _routingHintBtn.Click += (_, _) =>
            {
                _routingHintOpen = !_routingHintOpen;
                _routingHintPanel.Visibility = _routingHintOpen ? Visibility.Visible : Visibility.Collapsed;
                BindRes(hintCircle, Border.BackgroundProperty, _routingHintOpen ? "BrushAccentBg" : "BrushControlBg");
                BindRes(hintCircle, Border.BorderBrushProperty, _routingHintOpen ? "BrushAccent" : "BrushSectionBorder");
                BindRes(hintLbl, TextBlock.ForegroundProperty, _routingHintOpen ? "BrushAccent" : "BrushTextSecondary");
            };
            left.Children.Add(_routingHintBtn);
            grid.Children.Add(left);

            var addLbl = new TextBlock { Text = "+ Add App", FontSize = 11.5, FontWeight = FontWeights.SemiBold };
            BindRes(addLbl, TextBlock.ForegroundProperty, "BrushAccentFg");
            var addBtn = CreateAccentButton(addLbl, new Thickness(10, 4.5, 10, 4.5), 7);
            addBtn.Click += (_, _) => ToggleAddAppPicker();
            Grid.SetColumn(addBtn, 1);
            grid.Children.Add(addBtn);

            return grid;
        }

        private Border BuildRoutingHintPanel()
        {
            var hint = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 7, 10, 8),
                Margin = new Thickness(0, 0, 0, 7)
            };
            BindRes(hint, Border.BackgroundProperty, "BrushSystemSectionBg");
            BindRes(hint, Border.BorderBrushProperty, "BrushAccent");

            var tb = new TextBlock
            {
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 15.5
            };
            var r1 = new Run("Teams & Zoom Tip: ") { FontWeight = FontWeights.SemiBold };
            BindRes(r1, TextElement.ForegroundProperty, "BrushAccent");
            var r2 = new Run("Leave Speaker and Mic set to System Default inside Teams/Zoom so 1-tap routing controls them directly. Picking a specific device inside the meeting app overrides Windows routing until switched back to Default.");
            BindRes(r2, TextElement.ForegroundProperty, "BrushTextSecondary");
            tb.Inlines.Add(r1);
            tb.Inlines.Add(r2);

            hint.Child = tb;
            return hint;
        }

        private Border BuildAddAppPicker()
        {
            var picker = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(10),
                Margin = new Thickness(0, 0, 0, 10)
            };
            BindRes(picker, Border.BackgroundProperty, "BrushSectionBg");
            BindRes(picker, Border.BorderBrushProperty, "BrushAccent");

            var stack = new StackPanel();

            var top = new Grid { Margin = new Thickness(0, 0, 0, 9) };
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });

            var backLbl = new TextBlock { Text = "← Back", FontSize = 11.5, FontWeight = FontWeights.Medium };
            BindRes(backLbl, TextBlock.ForegroundProperty, "BrushTextPrimary");
            var backBtn = CreateStyledButton(backLbl, new Thickness(8, 5, 8, 5), 6);
            backBtn.Click += (_, _) => ToggleAddAppPicker();
            top.Children.Add(backBtn);

            var pickerTitle = new TextBlock
            {
                Text = "ADD APP",
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(pickerTitle, TextBlock.ForegroundProperty, "BrushTextSecondary");
            Grid.SetColumn(pickerTitle, 1);
            top.Children.Add(pickerTitle);
            stack.Children.Add(top);

            // Rounded Fluent SearchBox with leading search icon + borderless TextBox + trailing Clear (✕) button
            _searchBoxFrame = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(9, 0, 5, 0),
                Margin = new Thickness(0, 0, 0, 8)
            };
            BindRes(_searchBoxFrame, Border.BackgroundProperty, "BrushControlBg");
            BindRes(_searchBoxFrame, Border.BorderBrushProperty, "BrushControlBorder");

            var searchGrid = new Grid();
            searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var searchIcon = CreateIcon(GeoSearch, "BrushTextSecondary", 13);
            searchIcon.Margin = new Thickness(0, 0, 7, 0);
            searchGrid.Children.Add(searchIcon);

            var inputHost = new Grid { VerticalAlignment = VerticalAlignment.Center };
            _searchBox = new TextBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0, 7, 0, 7),
                FontSize = 12.5,
                VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = "Search running or installed apps by name or .exe"
            };
            BindRes(_searchBox, Control.ForegroundProperty, "BrushTextPrimary");
            BindRes(_searchBox, TextBoxBase.CaretBrushProperty, "BrushAccent");

            var searchPlaceholder = new TextBlock
            {
                Text = "Search running or installed apps…",
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
                Opacity = 0.72
            };
            BindRes(searchPlaceholder, TextBlock.ForegroundProperty, "BrushTextSecondary");

            _searchBox.GotKeyboardFocus += (_, _) => BindRes(_searchBoxFrame, Border.BorderBrushProperty, "BrushAccent");
            _searchBox.LostKeyboardFocus += (_, _) => BindRes(_searchBoxFrame, Border.BorderBrushProperty, "BrushControlBorder");

            inputHost.Children.Add(_searchBox);
            inputHost.Children.Add(searchPlaceholder);
            Grid.SetColumn(inputHost, 1);
            searchGrid.Children.Add(inputHost);

            var clearLbl = new TextBlock { Text = "✕", FontSize = 11 };
            BindRes(clearLbl, TextBlock.ForegroundProperty, "BrushTextSecondary");
            _searchClearBtn = CreateSemanticButton(clearLbl, new Thickness(0), 6);
            _searchClearBtn.Width = 26;
            _searchClearBtn.Height = 26;
            _searchClearBtn.Background = Brushes.Transparent;
            _searchClearBtn.BorderBrush = Brushes.Transparent;
            _searchClearBtn.ToolTip = "Clear search";
            _searchClearBtn.Visibility = Visibility.Collapsed;
            _searchClearBtn.Click += (_, _) =>
            {
                _searchBox.Text = string.Empty;
                _searchBox.Focus();
            };
            Grid.SetColumn(_searchClearBtn, 2);
            searchGrid.Children.Add(_searchClearBtn);

            _searchBox.TextChanged += (_, _) =>
            {
                _searchQuery = _searchBox.Text ?? string.Empty;
                bool empty = string.IsNullOrEmpty(_searchQuery);
                searchPlaceholder.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
                _searchClearBtn.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
                RenderAvailableAppsList();
            };

            _searchBoxFrame.Child = searchGrid;
            stack.Children.Add(_searchBoxFrame);

            _availableAppsPanel = new StackPanel();
            stack.Children.Add(_availableAppsPanel);

            var footer = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var footerTxt = new TextBlock
            {
                Text = "Don't see your app?",
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(footerTxt, TextBlock.ForegroundProperty, "BrushTextSecondary");
            footer.Children.Add(footerTxt);

            var browseLbl = new TextBlock { Text = "Browse .exe…", FontSize = 11.5 };
            BindRes(browseLbl, TextBlock.ForegroundProperty, "BrushTextPrimary");
            var browseBtn = CreateStyledButton(browseLbl, new Thickness(10, 6, 10, 6), 7);
            browseBtn.Click += (_, _) => BrowseForCustomExe();
            Grid.SetColumn(browseBtn, 1);
            footer.Children.Add(browseBtn);
            stack.Children.Add(footer);

            picker.Child = stack;
            return picker;
        }

        private Grid BuildSlimSliderRow(
            string accentResKey,
            out Slider slider,
            out TextBlock volText,
            Action<int> onVolChanged)
        {
            var grid = new Grid { Height = 28 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });

            slider = CreateSlimSlider(accentResKey, height: 28, thumbVisualSize: 16);
            Slider localSlider = slider;
            slider.ValueChanged += (_, _) =>
            {
                if (_updatingUi) return;
                onVolChanged((int)Math.Round(localSlider.Value));
            };
            slider.PreviewMouseWheel += (_, e) =>
            {
                if (!localSlider.IsEnabled) return;
                int delta = e.Delta > 0 ? 5 : -5;
                int next = Math.Clamp((int)Math.Round(localSlider.Value) + delta, 0, 100);
                localSlider.Value = next;
                e.Handled = true;
            };
            grid.Children.Add(slider);

            volText = new TextBlock
            {
                Text = "100%",
                FontSize = 10.5,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            Typography.SetNumeralAlignment(volText, FontNumeralAlignment.Tabular);
            BindRes(volText, TextBlock.ForegroundProperty, "BrushTextSecondary");
            Grid.SetColumn(volText, 1);
            grid.Children.Add(volText);

            return grid;
        }

        public bool ShouldStartMinimized => _settings.StartMinimized || !_settings.LastWindowVisible;

        public void StartHiddenInTray()
        {
            // Ensure Win32 HWND is created so SourceInitialized attaches WndProc and registers global hotkey
            // immediately with zero visual flash.
            new WindowInteropHelper(this).EnsureHandle();
        }

        private void WireEvents()
        {
            SourceInitialized += (_, _) =>
            {
                _hwnd = new WindowInteropHelper(this).EnsureHandle();
                _wndSource = HwndSource.FromHwnd(_hwnd);
                _wndSource?.AddHook(WindowWndProc);
                _hotkeys.Attach(this);
                var failedHotkeys = _hotkeys.SetEnabled(_settings.HotkeysEnabled);
                if (failedHotkeys.Count > 0)
                {
                    ShowToast("Hotkey already in use: " + string.Join(", ", failedHotkeys));
                }
                RestorePosition();
            };

            ContentRendered += (_, _) =>
            {
                if (_settings.HasPixelPosition && _hwnd != IntPtr.Zero)
                {
                    RestorePosition();
                }
            };

            if (Application.Current != null)
            {
                Application.Current.SessionEnding += (_, _) =>
                {
                    _allowClose = true;
                    _pollTimer.Stop();
                    SavePositionNow();
                    SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
                    SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
                    _tray?.Dispose();
                    _hotkeys.Dispose();
                    _audio.Dispose();
                };
            }

            _hotkeys.HotkeyPressed += id => Dispatcher.BeginInvoke(() => HandleHotkey(id));
            _audio.DevicesChanged += () => Dispatcher.BeginInvoke(() => RefreshDevicesAndUi(reapplyPinnedRoutes: false));
            _audio.SystemVolumeChanged += (flow, pct, muted) => Dispatcher.BeginInvoke(() => UpdateSystemVolumeUi(flow, pct, muted));

            if (_tray != null)
            {
                _tray.GetVisibleOutputs = GetVisibleOutputs;
                _tray.GetVisibleInputs = GetVisibleInputs;
                _tray.GetOutputMutedState = () => _sysOutMuted;
                _tray.GetInputMutedState = () => _sysInMuted;
                _tray.GetTopmostState = () => _settings.AlwaysOnTop;
                _tray.GetCompactState = () => _settings.CompactMode;
                _tray.GetStartupState = SettingsManager.IsStartWithWindowsEnabled;
                _tray.GetStartMinimizedState = () => _settings.StartMinimized;

                _tray.ToggleShowRequested += () => Dispatcher.BeginInvoke(ToggleVisibility);
                _tray.ToggleOutputMuteRequested += () => Dispatcher.BeginInvoke(() => ToggleSystemMuteAndSync(EDataFlow.Render, showToast: true));
                _tray.ToggleInputMuteRequested += () => Dispatcher.BeginInvoke(() => ToggleSystemMuteAndSync(EDataFlow.Capture, showToast: true));
                _tray.ToggleTopmostRequested += () => Dispatcher.BeginInvoke(ToggleTopmost);
                _tray.ToggleCompactRequested += () => Dispatcher.BeginInvoke(ToggleCompactMode);
                _tray.ToggleStartupRequested += () => Dispatcher.BeginInvoke(() =>
                {
                    bool next = !SettingsManager.IsStartWithWindowsEnabled();
                    if (!SettingsManager.SetStartWithWindows(next))
                    {
                        ShowToast("Failed to update Windows startup setting");
                    }
                    _chkStartup.IsChecked = SettingsManager.IsStartWithWindowsEnabled();
                });
                _tray.ToggleStartMinimizedRequested += () => Dispatcher.BeginInvoke(() =>
                {
                    _settings.StartMinimized = !_settings.StartMinimized;
                    SettingsManager.Save(_settings);
                    if (_chkStartMin != null)
                    {
                        _updatingUi = true;
                        try { _chkStartMin.IsChecked = _settings.StartMinimized; }
                        finally { _updatingUi = false; }
                    }
                });
                _tray.ResetPositionRequested += () => Dispatcher.BeginInvoke(() => ResetPositionAndSize(showToast: true));
                _tray.SelectOutputRequested += id => Dispatcher.BeginInvoke(() =>
                {
                    try
                    {
                        _audio.SetSystemDefault(id);
                        RefreshDevicesAndUi(reapplyPinnedRoutes: false);
                    }
                    catch (Exception ex)
                    {
                        ShowToast("Output switch failed: " + ex.Message);
                    }
                });
                _tray.SelectInputRequested += id => Dispatcher.BeginInvoke(() =>
                {
                    try
                    {
                        _audio.SetSystemDefault(id);
                        RefreshDevicesAndUi(reapplyPinnedRoutes: false);
                    }
                    catch (Exception ex)
                    {
                        ShowToast("Input switch failed: " + ex.Message);
                    }
                });
                _tray.ExitRequested += () => Dispatcher.BeginInvoke(QuitApp);
            }

            LocationChanged += (_, _) =>
            {
                if (!IsVisible || _isMovingWindow || _isResizing) return;
                SchedulePositionSave();
            };
            SizeChanged += (_, _) =>
            {
                if (!IsVisible || _isMovingWindow || _isResizing) return;
                ClampToCurrentMonitorWorkArea();
            };
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

            PreviewKeyDown += (_, e) =>
            {
                // not with Alt: Ctrl+Alt is AltGr, which types characters such as } and ~
                if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == ModifierKeys.Control)
                {
                    if (e.Key == Key.OemPlus || e.Key == Key.Add)
                    {
                        AdjustCurrentMonitorScale(10);
                        e.Handled = true;
                        return;
                    }
                    if (e.Key == Key.OemMinus || e.Key == Key.Subtract)
                    {
                        AdjustCurrentMonitorScale(-10);
                        e.Handled = true;
                        return;
                    }
                    if (e.Key == Key.D0 || e.Key == Key.NumPad0)
                    {
                        SetCurrentMonitorScale(100, save: true, toast: true);
                        e.Handled = true;
                        return;
                    }
                }

                if (e.Key == Key.Escape)
                {
                    if (_addPickerOpen)
                    {
                        ToggleAddAppPicker();
                        e.Handled = true;
                    }
                    else if (_settingsOpen)
                    {
                        ToggleSettingsView();
                        e.Handled = true;
                    }
                }
            };

            Closing += (_, e) =>
            {
                if (!_allowClose)
                {
                    e.Cancel = true;
                    HideToTray();
                }
            };
        }

        private void OnDisplaySettingsChanged(object? sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(() =>
            {
                SyncScaleForCurrentMonitor(force: true);
                ClampToCurrentMonitorWorkArea();
            });
        }

        private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category != UserPreferenceCategory.General && e.Category != UserPreferenceCategory.Color) return;
            if (!string.Equals(_settings.ThemePreference, "Auto", StringComparison.OrdinalIgnoreCase)) return;

            Dispatcher.BeginInvoke(() =>
            {
                bool nextLight = ThemePalette.IsSystemLightTheme();
                if (nextLight != _isLightTheme)
                {
                    ApplyThemeResources();
                    ApplyThemeVisuals();
                }
            });
        }

        private void ToggleSystemMuteAndSync(EDataFlow flow, bool showToast)
        {
            bool muted = _audio.ToggleSystemMute(flow);
            var st = _audio.GetSystemEndpointState(flow);
            UpdateSystemVolumeUi(flow, st.VolumePercent, muted);
            if (showToast)
            {
                string target = flow == EDataFlow.Capture ? "System mic" : "System output";
                ShowToast(muted ? $"{target} muted" : $"{target} unmuted");
            }
        }

        private void HandleHotkey(int id)
        {
            if (id == HotkeyManager.HotkeyToggleShow)
            {
                ToggleVisibility();
            }
        }

        public void BringToFront()
        {
            if (!_settings.LastWindowVisible)
            {
                _settings.LastWindowVisible = true;
                SettingsManager.Save(_settings);
            }
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            ClampToCurrentMonitorWorkArea();
            Activate();
        }

        private void ToggleVisibility()
        {
            if (IsVisible) HideToTray();
            else BringToFront();
        }

        private void HideToTray()
        {
            SavePositionNow();
            if (_settings.LastWindowVisible)
            {
                _settings.LastWindowVisible = false;
                SettingsManager.Save(_settings);
            }
            FlushPendingAliasSave(renderMainChips: false);
            _isEditingAlias = false;
            _pendingSettingsDeviceRebuild = false;
            ClearPendingUndoAndToast();
            _addPickerOpen = false;
            _settingsOpen = false;
            _addAppPicker.Visibility = Visibility.Collapsed;
            _settingsView.Visibility = Visibility.Collapsed;
            _mainAudioView.Visibility = Visibility.Visible;
            ReleaseSubViewHeightLock();
            UpdateHeaderButtonVisuals();
            Hide();
        }

        private void ToggleCompactMode()
        {
            SetCompactMode(!_settings.CompactMode, showToast: true);
        }

        private void SetCompactMode(bool enable, bool showToast)
        {
            _settings.CompactMode = enable;
            SettingsManager.Save(_settings);
            if (_chkCompact != null)
            {
                bool prev = _updatingUi;
                _updatingUi = true;
                try { _chkCompact.IsChecked = enable; }
                finally { _updatingUi = prev; }
            }
            ApplyCompactVisibility();
            if (showToast)
            {
                ShowToast(enable ? "Compact Mode enabled" : "Standard view restored");
            }
        }

        private void ToggleTopmost()
        {
            _settings.AlwaysOnTop = !_settings.AlwaysOnTop;
            Topmost = _settings.AlwaysOnTop;
            SettingsManager.Save(_settings);
            UpdateHeaderButtonVisuals();
            ShowToast(_settings.AlwaysOnTop ? "Pinned Always on Top" : "Unpinned");
        }

        private void LockHeightToMainView()
        {
            if (_customHeightDip.HasValue)
            {
                // Custom Fixed Height mode: _mainScroll fills Row 1 (*) at exact user-chosen height
                _lockedSubViewHeight = double.NaN;
                _mainScroll.Height = double.NaN;
                _mainScroll.ScrollToTop();
                return;
            }

            if (double.IsNaN(_lockedSubViewHeight))
            {
                double currentMain = _mainAudioView.ActualHeight > 0 ? _mainAudioView.ActualHeight : _mainScroll.ActualHeight;
                double maxAllowed = (double.IsNaN(_mainScroll.MaxHeight) || double.IsInfinity(_mainScroll.MaxHeight)) ? 560 : _mainScroll.MaxHeight;
                _lockedSubViewHeight = Math.Clamp(currentMain, MinHeightDip, Math.Max(MinHeightDip, maxAllowed));
            }
            _mainScroll.Height = _lockedSubViewHeight;
            _mainScroll.ScrollToTop();
        }

        private void ReleaseSubViewHeightLock()
        {
            _lockedSubViewHeight = double.NaN;
            _mainScroll.Height = double.NaN;
        }

        private void ToggleSettingsView()
        {
            if (_isEmbeddedHost)
            {
                FlushPendingAliasSave(renderMainChips: false);
                _isEditingAlias = false;
                _pendingSettingsDeviceRebuild = false;
                EmbeddedCloseSettingsRequested?.Invoke();
                return;
            }
            _settingsOpen = !_settingsOpen;
            if (_settingsOpen)
            {
                LockHeightToMainView();
                _addPickerOpen = false;
                _addAppPicker.Visibility = Visibility.Collapsed;
                bool prevUpdating = _updatingUi;
                _updatingUi = true;
                try { _chkCompact.IsChecked = _settings.CompactMode; }
                finally { _updatingUi = prevUpdating; }
                _chkStartup.IsChecked = SettingsManager.IsStartWithWindowsEnabled();
                UpdateThemeModeButtonsUi();
                RenderSettingsDeviceLists();
                _settingsView.Visibility = Visibility.Visible;
                _mainAudioView.Visibility = Visibility.Collapsed;
            }
            else
            {
                FlushPendingAliasSave(renderMainChips: false);
                _isEditingAlias = false;
                _pendingSettingsDeviceRebuild = false;
                _settingsView.Visibility = Visibility.Collapsed;
                _mainAudioView.Visibility = Visibility.Visible;
                ReleaseSubViewHeightLock();
                RenderSystemDefaultChips();
                RenderFocusApps();
            }
            UpdateHeaderButtonVisuals();
        }

        private void ToggleAddAppPicker()
        {
            _addPickerOpen = !_addPickerOpen;
            if (_addPickerOpen)
            {
                LockHeightToMainView();
                _settingsOpen = false;
                _settingsView.Visibility = Visibility.Collapsed;
                _mainAudioView.Visibility = Visibility.Collapsed;
                _searchQuery = string.Empty;
                _searchBox.Text = string.Empty;
                _discoverableCache = _discovery.GetDiscoverableApps(_audio);
                RenderAvailableAppsList();
                _addAppPicker.Visibility = Visibility.Visible;
                _searchBox.Focus();
            }
            else
            {
                _addAppPicker.Visibility = Visibility.Collapsed;
                _mainAudioView.Visibility = _settingsOpen ? Visibility.Collapsed : Visibility.Visible;
                if (!_settingsOpen) ReleaseSubViewHeightLock();
            }
            UpdateHeaderButtonVisuals();
        }

        private void UpdateHeaderButtonVisuals()
        {
            BindRes(_pinIcon, Shape.StrokeProperty, _settings.AlwaysOnTop ? "BrushAccent" : "BrushTextSecondary");
            SetOptionalRes(_pinBtn, Control.BackgroundProperty, _settings.AlwaysOnTop ? "BrushAccentBg" : null, Brushes.Transparent);
            SetOptionalRes(_pinBtn, Control.BorderBrushProperty, _settings.AlwaysOnTop ? "BrushAccent" : null, Brushes.Transparent);

            BindRes(_settingsIcon, Shape.StrokeProperty, _settingsOpen ? "BrushAccent" : "BrushTextSecondary");
            SetOptionalRes(_settingsBtn, Control.BackgroundProperty, _settingsOpen ? "BrushAccentBg" : null, Brushes.Transparent);
            SetOptionalRes(_settingsBtn, Control.BorderBrushProperty, _settingsOpen ? "BrushAccent" : null, Brushes.Transparent);
        }

        private void ApplyCompactVisibility()
        {
            Visibility sliderVis = _settings.CompactMode ? Visibility.Collapsed : Visibility.Visible;
            Visibility compactLblVis = _settings.CompactMode ? Visibility.Visible : Visibility.Collapsed;
            _sysOutSliderRow.Visibility = sliderVis;
            _sysInSliderRow.Visibility = sliderVis;
            _sysOutCompactLabel.Visibility = compactLblVis;
            _sysInCompactLabel.Visibility = compactLblVis;
            RenderFocusApps();
        }

        private string GetDeviceAlias(AudioDeviceInfo device)
        {
            if (_settings.DeviceAliases.TryGetValue(device.Id, out string? custom) && !string.IsNullOrWhiteSpace(custom))
            {
                string trimmed = custom.Trim();
                return trimmed.Length <= 12 ? trimmed : trimmed.Substring(0, 12);
            }
            return ThemePalette.GenerateDefaultAlias(device.FriendlyName);
        }

        private string ResolveAliasLabel(string? deviceId, List<AudioDeviceInfo> allDevices)
        {
            if (string.IsNullOrWhiteSpace(deviceId) || deviceId == "default") return "Default";
            var dev = allDevices.FirstOrDefault(d => string.Equals(d.Id, deviceId, StringComparison.OrdinalIgnoreCase));
            return dev != null ? GetDeviceAlias(dev) : "Offline";
        }

        private List<AudioDeviceInfo> GetVisibleOutputs()
        {
            var hidden = new HashSet<string>(_settings.HiddenOutputIds, StringComparer.OrdinalIgnoreCase);
            var list = _allOutputs.Where(d => !hidden.Contains(d.Id)).ToList();
            return list.Count > 0 ? list : _allOutputs;
        }

        private List<AudioDeviceInfo> GetVisibleInputs()
        {
            var hidden = new HashSet<string>(_settings.HiddenInputIds, StringComparer.OrdinalIgnoreCase);
            var list = _allInputs.Where(d => !hidden.Contains(d.Id)).ToList();
            return list.Count > 0 ? list : _allInputs;
        }

        private static List<AudioDeviceInfo> ApplyCustomDeviceOrder(List<AudioDeviceInfo> devices, List<string> savedOrder)
        {
            if (savedOrder == null || savedOrder.Count == 0 || devices.Count <= 1) return devices;

            var rank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < savedOrder.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(savedOrder[i]) && !rank.ContainsKey(savedOrder[i]))
                {
                    rank[savedOrder[i]] = i;
                }
            }

            return devices
                .Select((dev, origIdx) => (dev, origIdx, orderRank: rank.TryGetValue(dev.Id, out int r) ? r : int.MaxValue))
                .OrderBy(x => x.orderRank)
                .ThenBy(x => x.origIdx)
                .Select(x => x.dev)
                .ToList();
        }

        private void RefreshDevicesAndUi(bool reapplyPinnedRoutes)
        {
            _allOutputs = ApplyCustomDeviceOrder(_audio.GetDevices(EDataFlow.Render), _settings.OutputOrder);
            _allInputs = ApplyCustomDeviceOrder(_audio.GetDevices(EDataFlow.Capture), _settings.InputOrder);

            RenderSystemDefaultChips();

            var outSt = _audio.GetSystemEndpointState(EDataFlow.Render);
            UpdateSystemVolumeUi(EDataFlow.Render, outSt.VolumePercent, outSt.IsMuted);

            var inSt = _audio.GetSystemEndpointState(EDataFlow.Capture);
            UpdateSystemVolumeUi(EDataFlow.Capture, inSt.VolumePercent, inSt.IsMuted);

            if (reapplyPinnedRoutes)
            {
                foreach (var app in _settings.PinnedApps)
                {
                    bool running = AudioEngine.GetMatchingProcessIds(app.ExeName).Count > 0;
                    _lastRunningState[app.ExeName] = running;
                    if (running && (!string.IsNullOrEmpty(app.OutputDeviceId) || !string.IsNullOrEmpty(app.InputDeviceId)))
                    {
                        _audio.ApplyAppRoute(app.ExeName, app.OutputDeviceId, app.InputDeviceId);
                    }
                }
            }

            if (_settingsOpen)
            {
                if (_isEditingAlias) _pendingSettingsDeviceRebuild = true;
                else RenderSettingsDeviceLists();
            }
            ApplyCompactVisibility();
        }

        private void RenderSystemDefaultChips()
        {
            var visOut = GetVisibleOutputs();
            var defOut = _allOutputs.FirstOrDefault(d => d.IsDefault);
            PopulateSystemSplitGrid(
                _sysOutChipsPanel,
                EDataFlow.Render,
                visOut,
                _allOutputs,
                defOut?.Id,
                onSelectDevice: devId =>
                {
                    try
                    {
                        _audio.SetSystemDefault(devId);
                        foreach (var d in _allOutputs) d.IsDefault = string.Equals(d.Id, devId, StringComparison.OrdinalIgnoreCase);
                        RenderSystemDefaultChips();
                        RenderFocusApps();
                        var outSt = _audio.GetSystemEndpointState(EDataFlow.Render);
                        UpdateSystemVolumeUi(EDataFlow.Render, outSt.VolumePercent, outSt.IsMuted);
                        var dev = _allOutputs.FirstOrDefault(d => string.Equals(d.Id, devId, StringComparison.OrdinalIgnoreCase));
                        ShowToast("System Output → " + (dev != null ? GetDeviceAlias(dev) : "Updated"));
                    }
                    catch (Exception ex)
                    {
                        ShowToast("Output switch failed: " + ex.Message);
                    }
                });

            var visIn = GetVisibleInputs();
            var defIn = _allInputs.FirstOrDefault(d => d.IsDefault);
            PopulateSystemSplitGrid(
                _sysInChipsPanel,
                EDataFlow.Capture,
                visIn,
                _allInputs,
                defIn?.Id,
                onSelectDevice: devId =>
                {
                    try
                    {
                        _audio.SetSystemDefault(devId);
                        foreach (var d in _allInputs) d.IsDefault = string.Equals(d.Id, devId, StringComparison.OrdinalIgnoreCase);
                        RenderSystemDefaultChips();
                        RenderFocusApps();
                        var inSt = _audio.GetSystemEndpointState(EDataFlow.Capture);
                        UpdateSystemVolumeUi(EDataFlow.Capture, inSt.VolumePercent, inSt.IsMuted);
                        var dev = _allInputs.FirstOrDefault(d => string.Equals(d.Id, devId, StringComparison.OrdinalIgnoreCase));
                        ShowToast("System Input → " + (dev != null ? GetDeviceAlias(dev) : "Updated"));
                    }
                    catch (Exception ex)
                    {
                        ShowToast("Input switch failed: " + ex.Message);
                    }
                });
        }

        private void PopulateSystemSplitGrid(
            UniformGrid grid,
            EDataFlow flow,
            List<AudioDeviceInfo> visibleDevices,
            List<AudioDeviceInfo> allDevices,
            string? selectedId,
            Action<string> onSelectDevice)
        {
            grid.Children.Clear();
            bool isOut = flow == EDataFlow.Render;
            string accentKey = isOut ? "BrushAccent" : "BrushSuccess";
            string accentFgKey = isOut ? "BrushAccentFg" : "BrushSuccessFg";
            string accentBgKey = isOut ? "BrushAccentBg" : "BrushSuccessBg";

            foreach (var dev in visibleDevices)
            {
                string devId = dev.Id;
                bool active = !string.IsNullOrWhiteSpace(selectedId) &&
                              string.Equals(dev.Id, selectedId, StringComparison.OrdinalIgnoreCase);
                var chip = CreateAliasChipButton(
                    label: GetDeviceAlias(dev),
                    tooltip: dev.FriendlyName,
                    active: active,
                    isFollowingSysDashed: false,
                    isDashedHidden: false,
                    accentKey: accentKey,
                    accentFgKey: accentFgKey,
                    accentBgKey: accentBgKey,
                    gridCellMode: true);
                chip.Click += (_, _) => onSelectDevice(devId);
                grid.Children.Add(chip);
            }

            // Preserve hidden selected device as dashed fallback chip
            if (!string.IsNullOrWhiteSpace(selectedId) &&
                !visibleDevices.Any(d => string.Equals(d.Id, selectedId, StringComparison.OrdinalIgnoreCase)))
            {
                var hiddenDev = allDevices.FirstOrDefault(d => string.Equals(d.Id, selectedId, StringComparison.OrdinalIgnoreCase));
                string fallbackLabel = hiddenDev != null ? GetDeviceAlias(hiddenDev) + "*" : "Unplugged*";
                string fallbackTip = hiddenDev != null
                    ? hiddenDev.FriendlyName + " (hidden in Settings)"
                    : "Disconnected device (saved route)";
                string savedId = selectedId;

                var hiddenChip = CreateAliasChipButton(
                    label: fallbackLabel,
                    tooltip: fallbackTip,
                    active: true,
                    isFollowingSysDashed: false,
                    isDashedHidden: true,
                    accentKey: accentKey,
                    accentFgKey: accentFgKey,
                    accentBgKey: accentBgKey,
                    gridCellMode: true);
                hiddenChip.Click += (_, _) => onSelectDevice(savedId);
                grid.Children.Add(hiddenChip);
            }

            UpdateResponsiveSystemChipColumns();
        }

        private void UpdateResponsiveSystemChipColumns()
        {
            if (_sysOutChipsPanel == null || _sysInChipsPanel == null) return;

            double effectiveWidth = (_cardBorder != null && !double.IsNaN(_cardBorder.Width))
                ? _cardBorder.Width
                : _widthDip;
            // Each half-column width after card padding (24), card border (2), sys card padding (16), divider (1), col margins (14)
            double estimatedColWidth = Math.Max(120.0, (effectiveWidth - 60.0) / 2.0);
            int maxCols = Math.Max(2, (int)(estimatedColWidth / 62.0));

            int outCount = _sysOutChipsPanel.Children.Count;
            _sysOutChipsPanel.Columns = outCount > 0 ? Math.Min(outCount, maxCols) : 2;

            int inCount = _sysInChipsPanel.Children.Count;
            _sysInChipsPanel.Columns = inCount > 0 ? Math.Min(inCount, maxCols) : 2;
        }

        private void AttachResizeGrips(Grid host)
        {
            _resizeThumbs.Clear();

            // 4 Edges (7 DIP thick, inset 12 DIP from corners)
            AddResizeThumb(host, ResizeEdge.Left, Cursors.SizeWE, width: 7, height: double.NaN,
                HorizontalAlignment.Left, VerticalAlignment.Stretch, new Thickness(0, 12, 0, 12));
            AddResizeThumb(host, ResizeEdge.Right, Cursors.SizeWE, width: 7, height: double.NaN,
                HorizontalAlignment.Right, VerticalAlignment.Stretch, new Thickness(0, 12, 0, 12));
            AddResizeThumb(host, ResizeEdge.Top, Cursors.SizeNS, width: double.NaN, height: 7,
                HorizontalAlignment.Stretch, VerticalAlignment.Top, new Thickness(12, 0, 12, 0));
            AddResizeThumb(host, ResizeEdge.Bottom, Cursors.SizeNS, width: double.NaN, height: 7,
                HorizontalAlignment.Stretch, VerticalAlignment.Bottom, new Thickness(12, 0, 12, 0),
                allowDoubleClickAutoFit: true);

            // 4 Corners (12x12 DIP)
            AddResizeThumb(host, ResizeEdge.Left | ResizeEdge.Top, Cursors.SizeNWSE, width: 12, height: 12,
                HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(0));
            AddResizeThumb(host, ResizeEdge.Right | ResizeEdge.Top, Cursors.SizeNESW, width: 12, height: 12,
                HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0));
            AddResizeThumb(host, ResizeEdge.Left | ResizeEdge.Bottom, Cursors.SizeNESW, width: 12, height: 12,
                HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(0));
            AddResizeThumb(host, ResizeEdge.Right | ResizeEdge.Bottom, Cursors.SizeNWSE, width: 12, height: 12,
                HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(0),
                allowDoubleClickAutoFit: true, highlightCornerVisual: true);
        }

        private void AddResizeThumb(
            Grid host,
            ResizeEdge edges,
            Cursor cursor,
            double width,
            double height,
            HorizontalAlignment hAlign,
            VerticalAlignment vAlign,
            Thickness margin,
            bool allowDoubleClickAutoFit = false,
            bool highlightCornerVisual = false)
        {
            const string thumbXaml =
                "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Thumb'>" +
                "  <Border Background='Transparent'/>" +
                "</ControlTemplate>";

            var thumb = new Thumb
            {
                Cursor = cursor,
                HorizontalAlignment = hAlign,
                VerticalAlignment = vAlign,
                Margin = margin,
                Focusable = false,
                Template = (ControlTemplate)XamlReader.Parse(thumbXaml)
            };
            if (!double.IsNaN(width)) thumb.Width = width;
            if (!double.IsNaN(height)) thumb.Height = height;

            if (allowDoubleClickAutoFit)
            {
                thumb.ToolTip = "Drag to resize · Double-click to reset height to Auto-fit";
            }

            DisableTouchGestures(thumb);

            if (highlightCornerVisual)
            {
                thumb.MouseEnter += (_, _) =>
                {
                    if (!_isResizing && _resizeGripVisual != null)
                    {
                        _resizeGripVisual.Opacity = 1.0;
                        BindRes(_resizeGripVisual, Shape.StrokeProperty, "BrushAccent");
                    }
                };
                thumb.MouseLeave += (_, _) =>
                {
                    if (!_isResizing && _resizeGripVisual != null)
                    {
                        _resizeGripVisual.Opacity = 0.5;
                        BindRes(_resizeGripVisual, Shape.StrokeProperty, "BrushTextSecondary");
                    }
                };
            }

            if (allowDoubleClickAutoFit)
            {
                thumb.PreviewMouseLeftButtonDown += (_, e) =>
                {
                    if (e.ClickCount == 2)
                    {
                        ResetHeightToAutoFit(showToast: true);
                        e.Handled = true;
                    }
                };
            }

            thumb.DragStarted += (_, _) => OnResizeDragStarted(edges);
            thumb.DragDelta += (_, _) => OnResizeDragDelta();
            thumb.DragCompleted += (_, _) => OnResizeDragCompleted();

            Panel.SetZIndex(thumb, 30);
            host.Children.Add(thumb);
            _resizeThumbs.Add(thumb);
        }

        private void OnResizeDragStarted(ResizeEdge edges)
        {
            if (_hwnd == IntPtr.Zero) return;
            if (!GetCursorPos(out WinPoint cursorPx)) return;
            if (!GetWindowRect(_hwnd, out WinRect startRect)) return;

            WinRect workRect;
            if (TryGetCurrentMonitorInfo(out MonitorInfoEx mi))
            {
                workRect = mi.rcWork;
            }
            else
            {
                var dpiFallback = VisualTreeHelper.GetDpi(this);
                Rect wa = SystemParameters.WorkArea;
                workRect = new WinRect
                {
                    Left = (int)Math.Round(wa.Left * dpiFallback.DpiScaleX),
                    Top = (int)Math.Round(wa.Top * dpiFallback.DpiScaleY),
                    Right = (int)Math.Round(wa.Right * dpiFallback.DpiScaleX),
                    Bottom = (int)Math.Round(wa.Bottom * dpiFallback.DpiScaleY)
                };
            }

            var dpi = VisualTreeHelper.GetDpi(this);
            double dpiX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
            double dpiY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
            double uiScale = Math.Max(0.85, _currentScalePercent / 100.0);

            double startW = _cardBorder.ActualWidth > 0 ? _cardBorder.ActualWidth : _widthDip;
            double startH = _cardBorder.ActualHeight > 0 ? _cardBorder.ActualHeight : (_customHeightDip ?? 400.0);

            _activeResize = new ResizeDragSession
            {
                Edges = edges,
                StartCursorPx = cursorPx,
                StartRectPx = startRect,
                WorkAreaPx = workRect,
                StartWidthDip = startW,
                StartHeightDip = startH,
                DpiScaleX = dpiX,
                DpiScaleY = dpiY,
                UiScale = uiScale
            };

            _isResizing = true;
            BindRes(_cardBorder, Border.BorderBrushProperty, "BrushAccent");
            if (_resizeGripVisual != null)
            {
                _resizeGripVisual.Opacity = 1.0;
                BindRes(_resizeGripVisual, Shape.StrokeProperty, "BrushAccent");
            }
        }

        private void OnResizeDragDelta()
        {
            var s = _activeResize;
            if (s == null || _hwnd == IntPtr.Zero) return;
            if (!GetCursorPos(out WinPoint curPx)) return;

            double dxLogical = (curPx.X - s.StartCursorPx.X) / (s.DpiScaleX * s.UiScale);
            double dyLogical = (curPx.Y - s.StartCursorPx.Y) / (s.DpiScaleY * s.UiScale);

            double workWidthDips = (s.WorkAreaPx.Right - s.WorkAreaPx.Left) / s.DpiScaleX;
            double workHeightDips = (s.WorkAreaPx.Bottom - s.WorkAreaPx.Top) / s.DpiScaleY;
            double maxWorkW = Math.Clamp((workWidthDips - 24.0) / s.UiScale, MinWidthDip, MaxWidthDip);
            double maxWorkH = Math.Max(MinHeightDip, (workHeightDips - 24.0) / s.UiScale);

            bool adjustW = (s.Edges & (ResizeEdge.Left | ResizeEdge.Right)) != 0;
            bool adjustH = (s.Edges & (ResizeEdge.Top | ResizeEdge.Bottom)) != 0;

            if (adjustW)
            {
                bool isLeft = (s.Edges & ResizeEdge.Left) != 0;
                double availPx = isLeft
                    ? (s.StartRectPx.Right - s.WorkAreaPx.Left)
                    : (s.WorkAreaPx.Right - s.StartRectPx.Left);
                double maxFromAnchor = Math.Max(MinWidthDip, ((availPx / s.DpiScaleX) - 20.0) / s.UiScale);
                double maxW = Math.Min(maxWorkW, maxFromAnchor);

                double rawW = isLeft ? (s.StartWidthDip - dxLogical) : (s.StartWidthDip + dxLogical);
                double nextW = Math.Round(Math.Clamp(rawW, MinWidthDip, maxW));

                _widthDip = nextW;
                _cardBorder.Width = nextW;
                UpdateResponsiveSystemChipColumns();
            }

            if (adjustH)
            {
                bool isTop = (s.Edges & ResizeEdge.Top) != 0;
                double availPx = isTop
                    ? (s.StartRectPx.Bottom - s.WorkAreaPx.Top)
                    : (s.WorkAreaPx.Bottom - s.StartRectPx.Top);
                double maxFromAnchor = Math.Max(MinHeightDip, ((availPx / s.DpiScaleY) - 20.0) / s.UiScale);
                double maxH = Math.Min(maxWorkH, maxFromAnchor);

                double rawH = isTop ? (s.StartHeightDip - dyLogical) : (s.StartHeightDip + dyLogical);
                double nextH = Math.Round(Math.Clamp(rawH, MinHeightDip, maxH));

                _customHeightDip = nextH;
                _lockedSubViewHeight = double.NaN;
                _mainScroll.Height = double.NaN;
                _mainScroll.MaxHeight = double.PositiveInfinity;
                _cardBorder.Height = nextH;
            }

            // Anchor opposite edges in exact physical pixels when resizing from Left or Top
            if ((s.Edges & (ResizeEdge.Left | ResizeEdge.Top)) != 0)
            {
                UpdateLayout();
                if (GetWindowRect(_hwnd, out WinRect curRect))
                {
                    int curW = curRect.Right - curRect.Left;
                    int curH = curRect.Bottom - curRect.Top;
                    int targetLeft = (s.Edges & ResizeEdge.Left) != 0
                        ? Math.Max(s.WorkAreaPx.Left, s.StartRectPx.Right - curW)
                        : curRect.Left;
                    int targetTop = (s.Edges & ResizeEdge.Top) != 0
                        ? Math.Max(s.WorkAreaPx.Top, s.StartRectPx.Bottom - curH)
                        : curRect.Top;

                    if (targetLeft != curRect.Left || targetTop != curRect.Top)
                    {
                        SetWindowPos(_hwnd, IntPtr.Zero, targetLeft, targetTop, 0, 0,
                            SwpNoSize | SwpNoZOrder | SwpNoActivate);
                    }
                }
            }
        }

        private void OnResizeDragCompleted()
        {
            if (!_isResizing && _activeResize == null) return;
            _activeResize = null;
            _isResizing = false;

            BindRes(_cardBorder, Border.BorderBrushProperty, "BrushCardBorder");
            if (_resizeGripVisual != null)
            {
                _resizeGripVisual.Opacity = 0.5;
                BindRes(_resizeGripVisual, Shape.StrokeProperty, "BrushTextSecondary");
            }

            _settings.WidthDip = Math.Round(_widthDip, 1);
            _settings.CustomHeightDip = _customHeightDip.HasValue ? Math.Round(_customHeightDip.Value, 1) : null;
            ClampToCurrentMonitorWorkArea();
            SavePositionNow();
        }

        private void ResetHeightToAutoFit(bool showToast)
        {
            _customHeightDip = null;
            _settings.CustomHeightDip = null;
            ApplyMonitorConstraintsAndDimensions(_currentScalePercent / 100.0);
            if (_settingsOpen || _addPickerOpen)
            {
                _lockedSubViewHeight = double.NaN;
                LockHeightToMainView();
            }
            else
            {
                ReleaseSubViewHeightLock();
            }
            UpdateLayout();
            ClampToCurrentMonitorWorkArea();
            SavePositionNow();
            if (showToast) ShowToast("Height reset to Auto-fit");
        }

        private void PopulateQuickChipPanel(
            WrapPanel panel,
            EDataFlow flow,
            List<AudioDeviceInfo> visibleDevices,
            List<AudioDeviceInfo> allDevices,
            string? selectedId,
            string? systemDefaultId,
            bool includeMonitorDefault,
            Action<string> onSelectDevice)
        {
            panel.Children.Clear();
            bool isOut = flow == EDataFlow.Render;
            string accentKey = isOut ? "BrushAccent" : "BrushSuccess";
            string accentFgKey = isOut ? "BrushAccentFg" : "BrushSuccessFg";
            string accentBgKey = isOut ? "BrushAccentBg" : "BrushSuccessBg";
            bool followingDefault = string.IsNullOrWhiteSpace(selectedId) || string.Equals(selectedId, "default", StringComparison.OrdinalIgnoreCase);

            if (includeMonitorDefault)
            {
                var sysDev = !string.IsNullOrWhiteSpace(systemDefaultId)
                    ? allDevices.FirstOrDefault(d => string.Equals(d.Id, systemDefaultId, StringComparison.OrdinalIgnoreCase))
                    : null;
                string sysAlias = sysDev != null ? GetDeviceAlias(sysDev) : "System";

                var monitorIcon = CreateIcon(GeoMonitor, followingDefault ? accentKey : "BrushTextSecondary", 13);
                var monitorBtn = CreateSemanticButton(monitorIcon, new Thickness(0), 6);
                monitorBtn.Width = 26;
                monitorBtn.Height = 24;
                monitorBtn.Margin = new Thickness(0, 0, 4, 3);
                monitorBtn.ToolTip = $"Follow System Default ({sysAlias})";

                if (followingDefault)
                {
                    BindRes(monitorBtn, Control.BackgroundProperty, accentBgKey);
                    BindRes(monitorBtn, Control.BorderBrushProperty, accentKey);
                }
                else
                {
                    BindRes(monitorBtn, Control.BackgroundProperty, "BrushControlBg");
                    BindRes(monitorBtn, Control.BorderBrushProperty, "BrushControlBorder");
                }

                monitorBtn.Click += (_, _) => onSelectDevice("default");
                panel.Children.Add(monitorBtn);
            }

            foreach (var dev in visibleDevices)
            {
                string devId = dev.Id;
                bool active = !followingDefault &&
                              string.Equals(dev.Id, selectedId, StringComparison.OrdinalIgnoreCase);
                bool followingSysHere = includeMonitorDefault && followingDefault &&
                                        !string.IsNullOrWhiteSpace(systemDefaultId) &&
                                        string.Equals(dev.Id, systemDefaultId, StringComparison.OrdinalIgnoreCase);
                string tip = followingSysHere
                    ? $"Following System Default: {dev.FriendlyName} (click to pin)"
                    : dev.FriendlyName;

                var chip = CreateAliasChipButton(
                    label: GetDeviceAlias(dev),
                    tooltip: tip,
                    active: active,
                    isFollowingSysDashed: followingSysHere,
                    isDashedHidden: false,
                    accentKey: accentKey,
                    accentFgKey: accentFgKey,
                    accentBgKey: accentBgKey,
                    gridCellMode: false);
                chip.Click += (_, _) => onSelectDevice(devId);
                panel.Children.Add(chip);
            }

            // Preserve hidden or disconnected selected device as a dashed fallback chip so OS state never diverges
            if (!followingDefault &&
                !visibleDevices.Any(d => string.Equals(d.Id, selectedId, StringComparison.OrdinalIgnoreCase)))
            {
                var hiddenDev = allDevices.FirstOrDefault(d => string.Equals(d.Id, selectedId, StringComparison.OrdinalIgnoreCase));
                string fallbackLabel = hiddenDev != null ? GetDeviceAlias(hiddenDev) + "*" : "Unplugged*";
                string fallbackTip = hiddenDev != null
                    ? hiddenDev.FriendlyName + " (hidden in Settings)"
                    : "Disconnected device (saved route)";
                string savedId = selectedId!;

                var hiddenChip = CreateAliasChipButton(
                    label: fallbackLabel,
                    tooltip: fallbackTip,
                    active: true,
                    isFollowingSysDashed: false,
                    isDashedHidden: true,
                    accentKey: accentKey,
                    accentFgKey: accentFgKey,
                    accentBgKey: accentBgKey,
                    gridCellMode: false);
                hiddenChip.Click += (_, _) => onSelectDevice(savedId);
                panel.Children.Add(hiddenChip);
            }
        }

        private static Button CreateAliasChipButton(
            string label,
            string tooltip,
            bool active,
            bool isFollowingSysDashed,
            bool isDashedHidden,
            string accentKey,
            string accentFgKey,
            string accentBgKey,
            bool gridCellMode)
        {
            var tb = new TextBlock
            {
                Text = label,
                FontSize = 11.2,
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Medium,
                TextTrimming = TextTrimming.CharacterEllipsis,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            if (!gridCellMode) tb.MaxWidth = 88;

            if (isFollowingSysDashed || (active && isDashedHidden))
                BindRes(tb, TextBlock.ForegroundProperty, accentKey);
            else if (active)
                BindRes(tb, TextBlock.ForegroundProperty, accentFgKey);
            else
                BindRes(tb, TextBlock.ForegroundProperty, "BrushTextPrimary");

            bool useDashed = isDashedHidden || isFollowingSysDashed;
            var btn = CreateSemanticButton(tb, new Thickness(gridCellMode ? 5 : 7, 0, gridCellMode ? 5 : 7, 0), 6, dashedBorder: useDashed);
            btn.Height = 24;
            if (gridCellMode)
            {
                btn.HorizontalAlignment = HorizontalAlignment.Stretch;
                btn.Margin = new Thickness(2);
            }
            else
            {
                btn.MaxWidth = 104;
                btn.Margin = new Thickness(0, 0, 4, 3);
            }
            btn.ToolTip = tooltip;

            if (isFollowingSysDashed)
            {
                btn.Background = Brushes.Transparent;
                BindRes(btn, Control.BorderBrushProperty, accentKey);
            }
            else if (active && isDashedHidden)
            {
                BindRes(btn, Control.BackgroundProperty, accentBgKey);
                BindRes(btn, Control.BorderBrushProperty, accentKey);
            }
            else if (active)
            {
                BindRes(btn, Control.BackgroundProperty, accentKey);
                BindRes(btn, Control.BorderBrushProperty, accentKey);
            }
            else
            {
                BindRes(btn, Control.BackgroundProperty, "BrushControlBg");
                BindRes(btn, Control.BorderBrushProperty, "BrushControlBorder");
            }

            return btn;
        }

        private void UpdateSystemVolumeUi(EDataFlow flow, int percent, bool muted)
        {
            _updatingUi = true;
            try
            {
                if (flow == EDataFlow.Render)
                {
                    _sysOutMuted = muted;
                    if (!IsSliderDragging(_sysOutSlider))
                    {
                        _sysOutSlider.Value = percent;
                        _sysOutVolText.Text = percent + "%";
                    }
                    ApplyMuteButtonStyle(_sysOutMuteBtn, _sysOutMuteIcon, GeoSpeaker, GeoSpeakerMuted, muted, muted ? "Unmute Output" : "Mute Output", "BrushAccent");
                }
                else
                {
                    _sysInMuted = muted;
                    if (!IsSliderDragging(_sysInSlider))
                    {
                        _sysInSlider.Value = percent;
                        _sysInVolText.Text = percent + "%";
                    }
                    ApplyMuteButtonStyle(_sysInMuteBtn, _sysInMuteIcon, GeoMic, GeoMicMuted, muted, muted ? "Unmute Microphone" : "Mute Microphone", "BrushSuccess");

                    // Live Header Status Dot + Mic Muted Pill + Tray Badge sync
                    BindRes(_headerStatusDot, Shape.FillProperty, muted ? "BrushError" : "BrushSuccess");
                    _micMutedPill.Visibility = muted ? Visibility.Visible : Visibility.Collapsed;
                    _tray?.SetMicMuted(muted);
                    if (_isEmbeddedHost)
                    {
                        EmbeddedBadgeChanged?.Invoke(
                            muted ? 3 : 1,
                            muted ? "Mic Muted" : null,
                            muted ? "Microphone is muted (click pill to unmute)" : "Audio active",
                            muted);
                    }
                }
            }
            finally
            {
                _updatingUi = false;
            }
        }

        private static bool IsSliderDragging(Slider? slider)
        {
            return slider != null && (slider.IsMouseCaptureWithin || slider.AreAnyTouchesCapturedWithin);
        }

        private static void ApplyMuteButtonStyle(Button btn, Path icon, string normalGeo, string mutedGeo, bool muted, string tooltip, string normalIconResKey = "BrushTextPrimary")
        {
            icon.Data = Geometry.Parse(muted ? mutedGeo : normalGeo);
            BindRes(icon, Shape.StrokeProperty, muted ? "BrushError" : normalIconResKey);
            BindRes(btn, Control.BackgroundProperty, muted ? "BrushErrorBg" : "BrushControlBg");
            BindRes(btn, Control.BorderBrushProperty, muted ? "BrushError" : "BrushSectionBorder");
            btn.ToolTip = tooltip;
        }

        private void PollAppsAndSessions()
        {
            if (_settings.PinnedApps.Count == 0) return;

            bool needsRebuild = false;
            foreach (var app in _settings.PinnedApps)
            {
                var playback = _audio.GetAppPlaybackState(app.ExeName);
                bool runningNow = playback.IsRunning;
                _lastRunningState.TryGetValue(app.ExeName, out bool wasRunning);

                if (runningNow != wasRunning)
                {
                    _lastRunningState[app.ExeName] = runningNow;
                    needsRebuild = true;

                    if (runningNow && (!string.IsNullOrEmpty(app.OutputDeviceId) || !string.IsNullOrEmpty(app.InputDeviceId)))
                    {
                        _audio.ApplyAppRoute(app.ExeName, app.OutputDeviceId, app.InputDeviceId);
                        ShowToast($"{app.DisplayName} launched — route applied");
                    }
                }
                else if (!_settingsOpen && !_addPickerOpen && _activeDrag == null)
                {
                    if (_appTileUi.TryGetValue(app.ExeName, out var tile)) UpdateAppTileUi(tile, playback);
                    if (_appCardUi.TryGetValue(app.ExeName, out var ui)) UpdateAppCardUiInPlace(ui, playback);
                }
            }

            if (needsRebuild && !_settingsOpen && !_addPickerOpen && _activeDrag == null && !_tileDragActive)
            {
                RenderFocusApps();
            }
        }

        private void UpdateAppCardUiInPlace(AppCardUiHandles ui, AppPlaybackState playback)
        {
            _updatingUi = true;
            try
            {
                bool playing = playback.IsRunning && playback.HasActiveSession;
                bool running = playback.IsRunning;

                // Icon opacity (offline dims icon only; card controls stay 100% contrast)
                ui.IconElement.Opacity = running ? 1.0 : 0.55;

                // 8 px live status dot (green = Playing, solid muted = Running/Idle, hollow ring = Offline)
                if (playing)
                {
                    BindRes(ui.StatusDot, Shape.FillProperty, "BrushSuccess");
                    ui.StatusDot.Stroke = null;
                    ui.StatusDot.StrokeThickness = 0;
                    ui.StatusDot.Opacity = 1.0;
                    ui.StatusDot.ToolTip = "Playing audio";
                }
                else if (running)
                {
                    BindRes(ui.StatusDot, Shape.FillProperty, "BrushTextSecondary");
                    ui.StatusDot.Stroke = null;
                    ui.StatusDot.StrokeThickness = 0;
                    ui.StatusDot.Opacity = 0.65;
                    ui.StatusDot.ToolTip = "Running (Idle)";
                }
                else
                {
                    ui.StatusDot.Fill = Brushes.Transparent;
                    BindRes(ui.StatusDot, Shape.StrokeProperty, "BrushTextSecondary");
                    ui.StatusDot.StrokeThickness = 1.5;
                    ui.StatusDot.Opacity = 0.65;
                    ui.StatusDot.ToolTip = "Offline";
                }

                // 1-line collapsed card inline 24x24 mute button (visible whenever Playing)
                if (ui.CollapsedMuteBtn != null && ui.CollapsedMuteIcon != null)
                {
                    ui.CollapsedMuteBtn.Visibility = playing ? Visibility.Visible : Visibility.Collapsed;
                    ApplyMuteButtonStyle(
                        ui.CollapsedMuteBtn,
                        ui.CollapsedMuteIcon,
                        GeoSpeaker,
                        GeoSpeakerMuted,
                        playing && playback.IsMuted,
                        playing && playback.IsMuted ? $"Unmute {ui.DisplayName}" : $"Mute {ui.DisplayName}");
                }

                // Expanded card inline header playback volume / mute vs Idle/Offline chip
                if (ui.PlayingVolPanel != null && ui.StateChip != null && ui.StateChipText != null)
                {
                    if (playing)
                    {
                        ui.PlayingVolPanel.Visibility = Visibility.Visible;
                        ui.StateChip.Visibility = Visibility.Collapsed;

                        if (!IsSliderDragging(ui.Slider))
                        {
                            if (ui.Slider != null) ui.Slider.Value = playback.VolumePercent;
                            if (ui.VolText != null) ui.VolText.Text = playback.VolumePercent + "%";
                        }
                        if (ui.MuteBtn != null && ui.MuteIcon != null)
                        {
                            ApplyMuteButtonStyle(
                                ui.MuteBtn,
                                ui.MuteIcon,
                                GeoSpeaker,
                                GeoSpeakerMuted,
                                playback.IsMuted,
                                playback.IsMuted ? $"Unmute {ui.DisplayName}" : $"Mute {ui.DisplayName}");
                        }
                    }
                    else
                    {
                        ui.PlayingVolPanel.Visibility = Visibility.Collapsed;
                        ui.StateChip.Visibility = Visibility.Visible;
                        ui.StateChipText.Text = running ? "Idle" : "Offline";
                        ui.StateChip.ToolTip = running
                            ? "Play audio in this app to adjust volume"
                            : "Volume available when app launches";
                    }
                }
            }
            finally
            {
                _updatingUi = false;
            }
        }

        private void RenderSettingsDeviceLists()
        {
            var hiddenOut = new HashSet<string>(_settings.HiddenOutputIds, StringComparer.OrdinalIgnoreCase);
            int shownOut = _allOutputs.Count(d => !hiddenOut.Contains(d.Id));
            _outputsCountText.Text = $"{shownOut}/{_allOutputs.Count} shown";
            _hideOutputsPanel.Children.Clear();
            foreach (var dev in _allOutputs)
            {
                bool isVisible = !hiddenOut.Contains(dev.Id);
                _hideOutputsPanel.Children.Add(BuildDeviceAliasRow(dev, isVisible, EDataFlow.Render, "BrushAccent"));
            }

            var hiddenIn = new HashSet<string>(_settings.HiddenInputIds, StringComparer.OrdinalIgnoreCase);
            int shownIn = _allInputs.Count(d => !hiddenIn.Contains(d.Id));
            _inputsCountText.Text = $"{shownIn}/{_allInputs.Count} shown";
            _hideInputsPanel.Children.Clear();
            foreach (var dev in _allInputs)
            {
                bool isVisible = !hiddenIn.Contains(dev.Id);
                _hideInputsPanel.Children.Add(BuildDeviceAliasRow(dev, isVisible, EDataFlow.Capture, "BrushSuccess"));
            }
        }

        private Border BuildDeviceAliasRow(AudioDeviceInfo dev, bool isVisible, EDataFlow flow, string accentResKey)
        {
            var hostPanel = flow == EDataFlow.Render ? _hideOutputsPanel : _hideInputsPanel;

            var rowBorder = new Border
            {
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(1, 2, 2, 2),
                Margin = new Thickness(0, 1, 0, 1)
            };

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(74) });

            var dragDots = new TextBlock
            {
                Text = "⋮⋮",
                FontSize = 12.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(dragDots, TextBlock.ForegroundProperty, "BrushTextSecondary");

            var dragHandle = new Border
            {
                Background = Brushes.Transparent,
                CornerRadius = new CornerRadius(5),
                Width = 28,
                Height = 30,
                Margin = new Thickness(-2, 0, 2, 0),
                Cursor = Cursors.SizeAll,
                ToolTip = "Drag with mouse or finger to reorder device button",
                Tag = "DeviceDragHandle",
                Child = dragDots
            };
            WireDragReorderHandle(
                dragHandle,
                hostPanel,
                rowBorder,
                accentResKey,
                onCommit: (fromIdx, toIdx) => CommitDeviceReorder(flow, fromIdx, toIdx),
                onRestoreStyle: () =>
                {
                    rowBorder.BorderBrush = Brushes.Transparent;
                    rowBorder.Background = Brushes.Transparent;
                },
                highlightBg: true);
            row.Children.Add(dragHandle);

            string devId = dev.Id;
            var nameTb = new TextBlock
            {
                Text = dev.FriendlyName,
                FontSize = 11.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(nameTb, TextBlock.ForegroundProperty, isVisible ? "BrushTextPrimary" : "BrushTextSecondary");
            if (!isVisible)
            {
                nameTb.TextDecorations = TextDecorations.Strikethrough;
                nameTb.Opacity = 0.72;
            }

            var cb = new CheckBox
            {
                Content = nameTb,
                IsChecked = isVisible,
                ToolTip = dev.FriendlyName,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                FocusVisualStyle = KeyboardFocusStyle,
                Template = CreateFluentCheckBoxTemplate(accentResKey)
            };
            cb.Click += (_, _) => ToggleDeviceHidden(flow, devId);
            Grid.SetColumn(cb, 1);
            row.Children.Add(cb);

            // Compact editable 74 px Alias input (MaxLength = 12, pre-filled with saved or default alias)
            string currentAlias = GetDeviceAlias(dev);
            string defaultAlias = ThemePalette.GenerateDefaultAlias(dev.FriendlyName);

            var aliasBorder = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(4, 2, 4, 2),
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(aliasBorder, Border.BackgroundProperty, "BrushSectionBg");
            BindRes(aliasBorder, Border.BorderBrushProperty, "BrushControlBorder");

            var aliasBox = new TextBox
            {
                Text = currentAlias,
                MaxLength = 12,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                FontSize = 11,
                FontWeight = FontWeights.Medium,
                TextAlignment = TextAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = $"Short button alias (max 12 chars). Default: {defaultAlias}"
            };
            BindRes(aliasBox, Control.ForegroundProperty, "BrushTextPrimary");
            BindRes(aliasBox, TextBoxBase.CaretBrushProperty, accentResKey);

            bool suppressTextChanged = false;
            aliasBox.GotKeyboardFocus += (_, _) =>
            {
                _isEditingAlias = true;
                BindRes(aliasBorder, Border.BorderBrushProperty, accentResKey);
            };
            aliasBox.LostKeyboardFocus += (_, _) =>
            {
                BindRes(aliasBorder, Border.BorderBrushProperty, "BrushControlBorder");
                if (string.IsNullOrWhiteSpace(aliasBox.Text))
                {
                    _settings.DeviceAliases.Remove(devId);
                    suppressTextChanged = true;
                    try { aliasBox.Text = defaultAlias; }
                    finally { suppressTextChanged = false; }
                    _aliasEditDirty = true;
                }
                FlushPendingAliasSave();
                _isEditingAlias = false;
                if (_pendingSettingsDeviceRebuild)
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (_pendingSettingsDeviceRebuild && !_isEditingAlias && _settingsOpen)
                        {
                            _pendingSettingsDeviceRebuild = false;
                            RenderSettingsDeviceLists();
                        }
                    });
                }
            };
            aliasBox.TextChanged += (_, _) =>
            {
                if (suppressTextChanged) return;
                string val = (aliasBox.Text ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(val) || string.Equals(val, defaultAlias, StringComparison.Ordinal))
                {
                    _settings.DeviceAliases.Remove(devId);
                }
                else
                {
                    _settings.DeviceAliases[devId] = val;
                }
                ScheduleAliasSave();
            };

            aliasBorder.Child = aliasBox;
            Grid.SetColumn(aliasBorder, 2);
            row.Children.Add(aliasBorder);

            rowBorder.Child = row;
            return rowBorder;
        }

        private void CommitDeviceReorder(EDataFlow flow, int fromIdx, int toIdx)
        {
            var activeList = flow == EDataFlow.Render ? _allOutputs : _allInputs;
            if (fromIdx < 0 || fromIdx >= activeList.Count || toIdx < 0 || toIdx >= activeList.Count || fromIdx == toIdx)
                return;

            var moved = activeList[fromIdx];
            activeList.RemoveAt(fromIdx);
            activeList.Insert(toIdx, moved);

            var existingOrder = flow == EDataFlow.Render ? _settings.OutputOrder : _settings.InputOrder;
            var activeSet = new HashSet<string>(activeList.Select(d => d.Id), StringComparer.OrdinalIgnoreCase);

            var updatedOrder = new List<string>(activeList.Select(d => d.Id));
            foreach (string oldId in existingOrder)
            {
                if (!string.IsNullOrWhiteSpace(oldId) && !activeSet.Contains(oldId))
                {
                    updatedOrder.Add(oldId);
                }
            }

            if (flow == EDataFlow.Render) _settings.OutputOrder = updatedOrder;
            else _settings.InputOrder = updatedOrder;

            SettingsManager.Save(_settings);
            RenderSettingsDeviceLists();
            RenderSystemDefaultChips();
            RenderFocusApps();
            ShowToast(flow == EDataFlow.Render ? "Output button order saved" : "Input button order saved");
        }

        private void ToggleDeviceHidden(EDataFlow flow, string deviceId)
        {
            var hiddenList = flow == EDataFlow.Render ? _settings.HiddenOutputIds : _settings.HiddenInputIds;
            var allList = flow == EDataFlow.Render ? _allOutputs : _allInputs;

            int idx = hiddenList.FindIndex(x => string.Equals(x, deviceId, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                hiddenList.RemoveAt(idx);
            }
            else
            {
                var hiddenSet = new HashSet<string>(hiddenList, StringComparer.OrdinalIgnoreCase);
                int currentlyVisible = allList.Count(d => !hiddenSet.Contains(d.Id));
                if (currentlyVisible - 1 < 1)
                {
                    ShowToast("At least one device must stay visible");
                    RenderSettingsDeviceLists();
                    return;
                }
                hiddenList.Add(deviceId);
            }

            SettingsManager.Save(_settings);
            RefreshDevicesAndUi(reapplyPinnedRoutes: false);
        }

        private void RenderAvailableAppsList()
        {
            _availableAppsPanel.Children.Clear();
            var pinnedSet = new HashSet<string>(_settings.PinnedApps.Select(p => p.ExeName), StringComparer.OrdinalIgnoreCase);
            string q = _searchQuery.Trim();

            var filtered = _discoverableCache
                .Where(a => !pinnedSet.Contains(a.ExeName))
                .Where(a => string.IsNullOrEmpty(q)
                    || a.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || a.ExeName.Contains(q, StringComparison.OrdinalIgnoreCase))
                .ToList();

            var running = filtered.Where(a => a.IsRunning).ToList();
            var installed = filtered.Where(a => !a.IsRunning).Take(40).ToList();

            if (running.Count == 0 && installed.Count == 0)
            {
                var emptyTxt = new TextBlock
                {
                    Text = "No matching apps found. Try Browse .exe… below.",
                    FontSize = 11.5,
                    Margin = new Thickness(4, 8, 4, 8)
                };
                BindRes(emptyTxt, TextBlock.ForegroundProperty, "BrushTextSecondary");
                _availableAppsPanel.Children.Add(emptyTxt);
                return;
            }

            if (running.Count > 0)
            {
                var runHdr = new TextBlock
                {
                    Text = "Running Now",
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(2, 0, 0, 4)
                };
                BindRes(runHdr, TextBlock.ForegroundProperty, "BrushSuccess");
                _availableAppsPanel.Children.Add(runHdr);
                foreach (var app in running) _availableAppsPanel.Children.Add(BuildPickerRow(app));
            }

            if (installed.Count > 0)
            {
                var instHdr = new TextBlock
                {
                    Text = "Installed (Not Running)",
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(2, running.Count > 0 ? 8 : 0, 0, 4)
                };
                BindRes(instHdr, TextBlock.ForegroundProperty, "BrushTextSecondary");
                _availableAppsPanel.Children.Add(instHdr);
                foreach (var app in installed) _availableAppsPanel.Children.Add(BuildPickerRow(app));
            }
        }

        private Button BuildPickerRow(DiscoverableApp app)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var iconEl = BuildNativeAppIconElement(app.Icon ?? _discovery.GetAppIcon(app.ExePath, app.ExeName));
            iconEl.Margin = new Thickness(0, 0, 9, 0);
            grid.Children.Add(iconEl);

            var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var nameTb = new TextBlock
            {
                Text = app.DisplayName,
                FontSize = 12,
                FontWeight = FontWeights.Medium,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            BindRes(nameTb, TextBlock.ForegroundProperty, "BrushTextPrimary");
            textStack.Children.Add(nameTb);

            var exeTb = new TextBlock
            {
                Text = app.ExeName,
                FontSize = 10.5,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            BindRes(exeTb, TextBlock.ForegroundProperty, "BrushTextSecondary");
            textStack.Children.Add(exeTb);
            Grid.SetColumn(textStack, 1);
            grid.Children.Add(textStack);

            var addText = new TextBlock { Text = "+ Add", FontSize = 11.5, FontWeight = FontWeights.SemiBold };
            BindRes(addText, TextBlock.ForegroundProperty, "BrushAccentFg");
            var addBadge = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(9, 4, 9, 4),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = addText
            };
            BindRes(addBadge, Border.BackgroundProperty, "BrushAccent");
            Grid.SetColumn(addBadge, 2);
            grid.Children.Add(addBadge);

            var rowBtn = CreateStyledButton(grid, new Thickness(9, 7, 9, 7), 8);
            rowBtn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            rowBtn.Margin = new Thickness(0, 0, 0, 5);
            rowBtn.Click += (_, _) => AddFocusApp(app);
            return rowBtn;
        }

        private void BrowseForCustomExe()
        {
            bool wasTopmost = Topmost;
            Topmost = false;
            try
            {
                var dlg = new OpenFileDialog
                {
                    Title = "Select an application (.exe)",
                    Filter = "Applications (*.exe)|*.exe",
                    CheckFileExists = true
                };
                if (dlg.ShowDialog(this) == true && File.Exists(dlg.FileName))
                {
                    string exeName = System.IO.Path.GetFileName(dlg.FileName);
                    var app = new DiscoverableApp
                    {
                        ExeName = exeName,
                        ExePath = dlg.FileName,
                        DisplayName = _discovery.GetFriendlyAppName(dlg.FileName, exeName),
                        IsRunning = AudioEngine.GetMatchingProcessIds(exeName).Count > 0,
                        Icon = _discovery.GetAppIcon(dlg.FileName, exeName)
                    };
                    AddFocusApp(app);
                }
            }
            finally
            {
                Topmost = wasTopmost;
            }
        }

        private void AddFocusApp(DiscoverableApp app)
        {
            if (_settings.PinnedApps.Any(p => string.Equals(p.ExeName, app.ExeName, StringComparison.OrdinalIgnoreCase)))
            {
                ShowToast($"{app.DisplayName} is already pinned");
                return;
            }

            var (persistedOut, persistedIn) = _audio.GetPersistedAppRoute(app.ExeName);
            _settings.PinnedApps.Add(new FocusAppConfig
            {
                ExeName = app.ExeName,
                ExePath = app.ExePath,
                DisplayName = app.DisplayName,
                OutputDeviceId = persistedOut,
                InputDeviceId = persistedIn,
                Collapsed = false,
                Pinned = _settings.PinnedApps.Count == 0
            });
            _openAppExe = app.ExeName;
            _lastRunningState[app.ExeName] = AudioEngine.GetMatchingProcessIds(app.ExeName).Count > 0;

            SettingsManager.Save(_settings);
            _addPickerOpen = false;
            _addAppPicker.Visibility = Visibility.Collapsed;
            _mainAudioView.Visibility = Visibility.Visible;
            ReleaseSubViewHeightLock();
            RenderFocusApps();
            ShowToast($"Added {app.DisplayName} to Focus Apps");
        }

        private void RemoveFocusApp(FocusAppConfig app)
        {
            int originalIndex = _settings.PinnedApps.IndexOf(app);
            if (originalIndex < 0) return;

            _audio.ClearAppRoute(app.ExeName);
            _settings.PinnedApps.RemoveAt(originalIndex);
            _lastRunningState.Remove(app.ExeName);
            if (IsOpenApp(app)) _openAppExe = null;
            SettingsManager.Save(_settings);
            RenderFocusApps();
            ShowUndoToast($"Removed {app.DisplayName} (route reset)", app, originalIndex);
        }

        private void UndoLastRemove()
        {
            if (_pendingUndo == null) return;
            var (app, originalIndex) = _pendingUndo.Value;
            ClearPendingUndoAndToast();

            if (!_settings.PinnedApps.Any(p => string.Equals(p.ExeName, app.ExeName, StringComparison.OrdinalIgnoreCase)))
            {
                int insertAt = Math.Clamp(originalIndex, 0, _settings.PinnedApps.Count);
                _settings.PinnedApps.Insert(insertAt, app);
                bool running = AudioEngine.GetMatchingProcessIds(app.ExeName).Count > 0;
                _lastRunningState[app.ExeName] = running;
                if (running && (!string.IsNullOrEmpty(app.OutputDeviceId) || !string.IsNullOrEmpty(app.InputDeviceId)))
                {
                    _audio.ApplyAppRoute(app.ExeName, app.OutputDeviceId, app.InputDeviceId);
                }
                SettingsManager.Save(_settings);
                RenderFocusApps();
            }

            ShowToast($"Restored {app.DisplayName}");
        }

        private void RenderFocusApps()
        {
            _focusAppsPanel.Children.Clear();
            _appCardUi.Clear();
            _appTileUi.Clear();

            if (_settings.PinnedApps.Count == 0)
            {
                var emptyMsg = new TextBlock
                {
                    Text = "No Focus Apps yet. Click + Add App above to isolate apps like Firefox or Teams with 1-tap buttons.",
                    FontSize = 11.5,
                    TextWrapping = TextWrapping.Wrap
                };
                BindRes(emptyMsg, TextBlock.ForegroundProperty, "BrushTextSecondary");

                var emptyCard = new Border
                {
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(12, 9, 12, 9),
                    Child = emptyMsg
                };
                BindRes(emptyCard, Border.BackgroundProperty, "BrushSectionBg");
                BindRes(emptyCard, Border.BorderBrushProperty, "BrushSectionBorder");
                _focusAppsPanel.Children.Add(emptyCard);
                return;
            }

            var visibleOut = GetVisibleOutputs();
            var visibleIn = GetVisibleInputs();

            // 1. Pinned apps: full cards at the top
            var pinnedPanel = new StackPanel();
            foreach (var app in _settings.PinnedApps.Where(a => a.Pinned == true))
                pinnedPanel.Children.Add(BuildFocusAppCard(app, pinnedPanel, visibleOut, visibleIn));
            if (pinnedPanel.Children.Count > 0) _focusAppsPanel.Children.Add(pinnedPanel);

            // 2. All other apps: one icon each
            var others = _settings.PinnedApps.Where(a => a.Pinned != true).ToList();
            if (others.Count == 0) return;

            var tileGrid = new UniformGrid
            {
                Columns = _appTileColumns,
                Margin = new Thickness(0, 0, -AppTileGap, 0)
            };
            tileGrid.SizeChanged += (_, e) =>
            {
                _appTileColumns = Math.Max(3, (int)((e.NewSize.Width + 0.5) / (AppTileMinWidth + AppTileGap)));
                tileGrid.Columns = _appTileColumns;
            };
            foreach (var app in others)
                tileGrid.Children.Add(BuildAppTile(app, tileGrid));
            _focusAppsPanel.Children.Add(tileGrid);

            // 3. The one open app, below the row so the icons never move
            var open = others.FirstOrDefault(IsOpenApp);
            if (open != null) _focusAppsPanel.Children.Add(BuildFocusAppCard(open, null, visibleOut, visibleIn));
        }

        private bool IsOpenApp(FocusAppConfig app) =>
            string.Equals(app.ExeName, _openAppExe, StringComparison.OrdinalIgnoreCase);

        private void ToggleOpenApp(FocusAppConfig app)
        {
            bool hadKeyboardFocus = _appTileUi.TryGetValue(app.ExeName, out var before) && before.Tile.IsKeyboardFocused;
            _openAppExe = IsOpenApp(app) ? null : app.ExeName;
            RenderFocusApps();
            if (hadKeyboardFocus && _appTileUi.TryGetValue(app.ExeName, out var after)) after.Tile.Focus();
        }

        private void TogglePinned(FocusAppConfig app)
        {
            app.Pinned = app.Pinned != true;
            app.Collapsed = true;
            if (IsOpenApp(app)) _openAppExe = null;
            SettingsManager.Save(_settings);
            RenderFocusApps();
            ShowToast(app.Pinned == true ? $"{app.DisplayName} pinned to the top" : $"{app.DisplayName} moved to the icon row");
        }

        /// <summary>Moves an app inside its own group (pinned cards or icon row) and leaves the other group's order alone.</summary>
        internal static bool MoveWithinGroup(List<FocusAppConfig> apps, bool pinned, int from, int to)
        {
            var slots = Enumerable.Range(0, apps.Count).Where(i => (apps[i].Pinned == true) == pinned).ToList();
            if (from == to || from < 0 || to < 0 || from >= slots.Count || to >= slots.Count) return false;
            var group = slots.Select(i => apps[i]).ToList();
            var moved = group[from];
            group.RemoveAt(from);
            group.Insert(to, moved);
            for (int i = 0; i < slots.Count; i++) apps[slots[i]] = group[i];
            return true;
        }

        private void CommitAppMove(bool pinned, int from, int to)
        {
            if (!MoveWithinGroup(_settings.PinnedApps, pinned, from, to)) return;
            SettingsManager.Save(_settings);
            RenderFocusApps();
        }

        private Button BuildAppTile(FocusAppConfig app, UniformGrid host)
        {
            var playback = _audio.GetAppPlaybackState(app.ExeName);
            _lastRunningState[app.ExeName] = playback.IsRunning;

            var icon = BuildNativeAppIconElement(_discovery.GetAppIcon(app.ExePath, app.ExeName));
            icon.Width = icon.Height = 20;
            icon.HorizontalAlignment = HorizontalAlignment.Center;

            static Ellipse Dot(string brush, HorizontalAlignment side)
            {
                var dot = new Ellipse
                {
                    Width = 6,
                    Height = 6,
                    Margin = new Thickness(3),
                    HorizontalAlignment = side,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    IsHitTestVisible = false
                };
                BindRes(dot, Shape.FillProperty, brush);
                return dot;
            }

            var routeDot = Dot("BrushAccent", HorizontalAlignment.Left);
            var playingDot = Dot("BrushSuccess", HorizontalAlignment.Right);
            var content = new Grid();
            content.Children.Add(icon);
            content.Children.Add(routeDot);
            content.Children.Add(playingDot);

            bool open = IsOpenApp(app);
            var tile = CreateSemanticButton(content, new Thickness(0), 8);
            tile.Height = 32;
            tile.Margin = new Thickness(0, 0, AppTileGap, AppTileGap);
            tile.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            tile.VerticalContentAlignment = VerticalAlignment.Stretch;
            BindRes(tile, Control.BackgroundProperty, open ? "BrushAccentBg" : "BrushSectionBg");
            BindRes(tile, Control.BorderBrushProperty, open ? "BrushAccent" : "BrushSectionBorder");
            tile.Click += (_, _) => ToggleOpenApp(app);
            WireTileDrag(tile, host);

            var handles = new AppTileUiHandles { App = app, Tile = tile, Icon = icon, RouteDot = routeDot, PlayingDot = playingDot };
            _appTileUi[app.ExeName] = handles;
            UpdateAppTileUi(handles, playback);
            return tile;
        }

        private void RefreshAppTile(FocusAppConfig app)
        {
            if (_appTileUi.TryGetValue(app.ExeName, out var tile))
                UpdateAppTileUi(tile, _audio.GetAppPlaybackState(app.ExeName));
        }

        private void UpdateAppTileUi(AppTileUiHandles ui, AppPlaybackState playback)
        {
            bool playing = playback.IsRunning && playback.HasActiveSession;
            string Device(string? id, List<AudioDeviceInfo> all) =>
                string.IsNullOrWhiteSpace(id) ? "Default"
                : all.Any(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase)) ? ResolveAliasLabel(id, all)
                : "Unplugged";

            // The icon is the only label here, so offline apps are dimmed less than on cards
            ui.Icon.Opacity = playback.IsRunning ? 1.0 : 0.8;
            ui.PlayingDot.Visibility = playing ? Visibility.Visible : Visibility.Collapsed;
            ui.RouteDot.Visibility = string.IsNullOrWhiteSpace(ui.App.OutputDeviceId) && string.IsNullOrWhiteSpace(ui.App.InputDeviceId)
                ? Visibility.Collapsed
                : Visibility.Visible;

            string status = playing ? "Playing" : playback.IsRunning ? "Idle" : "Offline";
            string tip = $"{ui.App.DisplayName} · {status}\nSpeaker: {Device(ui.App.OutputDeviceId, _allOutputs)}\nMic: {Device(ui.App.InputDeviceId, _allInputs)}";
            if (!Equals(ui.Tile.ToolTip, tip))
            {
                ui.Tile.ToolTip = tip;
                System.Windows.Automation.AutomationProperties.SetName(ui.Tile, tip.Replace("\n", ", "));
            }
        }

        internal static int TileIndexAt(Point pos, double cellWidth, double cellHeight, int columns, int count)
        {
            int col = Math.Clamp((int)(pos.X / cellWidth), 0, columns - 1);
            int row = Math.Max(0, (int)(pos.Y / cellHeight));
            return Math.Clamp(row * columns + col, 0, count - 1);
        }

        /// <summary>A click opens the tile; moving more than 6 px while pressed reorders the row instead.</summary>
        private void WireTileDrag(Button tile, UniformGrid host)
        {
            Point start = default;
            bool pressed = false, dragging = false;
            int from = -1, to = -1;

            void Shift(int index, int newIndex)
            {
                double cellW = host.ActualWidth / host.Columns;
                double cellH = tile.ActualHeight + AppTileGap;
                host.Children[index].RenderTransform = new TranslateTransform(
                    (newIndex % host.Columns - index % host.Columns) * cellW,
                    (newIndex / host.Columns - index / host.Columns) * cellH);
            }

            void Finish(bool commit)
            {
                dragging = false;
                _tileDragActive = false;
                foreach (UIElement child in host.Children) child.RenderTransform = null;
                Panel.SetZIndex(tile, 0);
                if (tile.IsMouseCaptured) tile.ReleaseMouseCapture();
                if (commit) CommitAppMove(pinned: false, from, to);
            }

            tile.PreviewMouseLeftButtonDown += (_, e) =>
            {
                start = e.GetPosition(host);
                pressed = true;
            };
            tile.PreviewMouseMove += (_, e) =>
            {
                if (!pressed || e.LeftButton != MouseButtonState.Pressed) return;
                Point pos = e.GetPosition(host);
                Vector moved = pos - start;
                if (!dragging)
                {
                    if (moved.Length <= 6 || host.Children.Count < 2) return;
                    from = to = host.Children.IndexOf(tile);
                    if (from < 0 || !tile.CaptureMouse()) return;
                    dragging = _tileDragActive = true;
                    Panel.SetZIndex(tile, 10);
                }

                tile.RenderTransform = new TranslateTransform(moved.X, moved.Y);
                to = TileIndexAt(pos, host.ActualWidth / host.Columns, tile.ActualHeight + AppTileGap, host.Columns, host.Children.Count);
                for (int i = 0; i < host.Children.Count; i++)
                {
                    if (i == from) continue;
                    Shift(i, i > from && i <= to ? i - 1 : i < from && i >= to ? i + 1 : i);
                }
                e.Handled = true;
            };
            tile.PreviewMouseLeftButtonUp += (_, e) =>
            {
                pressed = false;
                if (!dragging) return;
                e.Handled = true;
                Finish(commit: true);
            };
            tile.LostMouseCapture += (_, _) =>
            {
                pressed = false;
                if (dragging) Finish(commit: false);
            };
        }

        /// <param name="pinnedPanel">The panel of pinned cards, or null for the app opened from the icon row.</param>
        private Border BuildFocusAppCard(FocusAppConfig app, StackPanel? pinnedPanel, List<AudioDeviceInfo> visibleOutputs, List<AudioDeviceInfo> visibleInputs)
        {
            bool fromRow = pinnedPanel == null;
            bool collapsed = !fromRow && app.Collapsed;
            var playback = _audio.GetAppPlaybackState(app.ExeName);
            _lastRunningState[app.ExeName] = playback.IsRunning;
            bool hasCustomRoute = !string.IsNullOrWhiteSpace(app.OutputDeviceId) || !string.IsNullOrWhiteSpace(app.InputDeviceId);

            // Offline cards keep 100% control opacity; only icon dims
            var card = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Margin = new Thickness(0, 0, 0, 6),
                Opacity = 1.0
            };
            BindRes(card, Border.BackgroundProperty, "BrushSectionBg");
            BindRes(card, Border.BorderBrushProperty, "BrushSectionBorder");

            var cardHost = new Grid();
            cardHost.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            cardHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // 3 px Custom-Route Left Accent Stripe
            var customStripe = new Border
            {
                Width = 3,
                CornerRadius = new CornerRadius(1.5),
                Margin = new Thickness(2, 5, 0, 5),
                Visibility = hasCustomRoute ? Visibility.Visible : Visibility.Collapsed
            };
            BindRes(customStripe, Border.BackgroundProperty, "BrushAccent");
            cardHost.Children.Add(customStripe);

            var stack = new StackPanel { Margin = new Thickness(6, 5, 8, 6) };
            Grid.SetColumn(stack, 1);

            // Row 1 (30 px): [⋮⋮] [Icon Name ● ▸/▾] [Inline Volume/Mute OR Idle/Offline OR Collapsed Route+Mute] [Pin] [✕]
            var hdrGrid = new Grid { MinHeight = 26 };
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hdrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var dragDots = new TextBlock
            {
                Text = "⋮⋮",
                FontSize = 13,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(dragDots, TextBlock.ForegroundProperty, "BrushTextSecondary");

            var dragHandle = new Border
            {
                Background = Brushes.Transparent,
                CornerRadius = new CornerRadius(5),
                Width = 28,
                Height = 30,
                Margin = new Thickness(-2, -2, 2, -2),
                Cursor = Cursors.SizeAll,
                ToolTip = "Drag with mouse or finger to reorder",
                Tag = "DragHandle",
                Child = dragDots
            };
            if (pinnedPanel != null)
            {
                WireDragReorderHandle(
                    dragHandle,
                    pinnedPanel,
                    card,
                    "BrushAccent",
                    onCommit: (fromIdx, toIdx) => CommitAppMove(pinned: true, fromIdx, toIdx),
                    onRestoreStyle: () => BindRes(card, Border.BorderBrushProperty, "BrushSectionBorder"),
                    highlightBg: false);
                hdrGrid.Children.Add(dragHandle);
            }

            // Clickable header: [Icon] [Name (CharacterEllipsis)] [8px Status Dot + Chevron]
            var headerContent = new Grid { VerticalAlignment = VerticalAlignment.Center };
            headerContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headerContent.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var iconSrc = _discovery.GetAppIcon(app.ExePath, app.ExeName);
            var iconEl = BuildNativeAppIconElement(iconSrc);
            iconEl.Margin = new Thickness(0, 0, 6, 0);
            iconEl.Opacity = playback.IsRunning ? 1.0 : 0.55;
            headerContent.Children.Add(iconEl);

            var appNameTb = new TextBlock
            {
                Text = app.DisplayName,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(appNameTb, TextBlock.ForegroundProperty, "BrushTextPrimary");
            Grid.SetColumn(appNameTb, 1);
            headerContent.Children.Add(appNameTb);

            var dotAndChevron = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(5, 0, 0, 0)
            };

            var statusDot = new Ellipse
            {
                Width = 8,
                Height = 8,
                VerticalAlignment = VerticalAlignment.Center
            };
            dotAndChevron.Children.Add(statusDot);

            var chevronIcon = CreateIcon(collapsed ? GeoChevronRight : GeoChevronDown, "BrushTextSecondary", 10);
            chevronIcon.Margin = new Thickness(4, 0, 0, 0);
            chevronIcon.Opacity = 0.85;
            dotAndChevron.Children.Add(chevronIcon);

            Grid.SetColumn(dotAndChevron, 2);
            headerContent.Children.Add(dotAndChevron);

            var headerToggleBtn = CreateSemanticButton(headerContent, new Thickness(4, 3, 4, 3), 7);
            headerToggleBtn.Background = Brushes.Transparent;
            headerToggleBtn.BorderBrush = Brushes.Transparent;
            headerToggleBtn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            headerToggleBtn.ToolTip = fromRow ? "Tap to close" : collapsed ? "Tap to expand quick buttons" : "Tap to collapse to 1 line";
            headerToggleBtn.Click += (_, _) =>
            {
                if (fromRow)
                {
                    ToggleOpenApp(app);
                    return;
                }
                app.Collapsed = !app.Collapsed;
                SettingsManager.Save(_settings);
                RenderFocusApps();
            };
            Grid.SetColumn(headerToggleBtn, 1);
            hdrGrid.Children.Add(headerToggleBtn);

            var handles = new AppCardUiHandles
            {
                DisplayName = app.DisplayName,
                IconElement = iconEl,
                StatusDot = statusDot,
                CustomRouteStripe = customStripe
            };

            // Col 2: Inline right controls
            if (collapsed)
            {
                var collapsedRight = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(4, 0, 3, 0)
                };

                string outAlias = ResolveAliasLabel(app.OutputDeviceId, _allOutputs);
                string inAlias = ResolveAliasLabel(app.InputDeviceId, _allInputs);
                bool hasCustomOut = !string.IsNullOrWhiteSpace(app.OutputDeviceId);
                bool hasCustomIn = !string.IsNullOrWhiteSpace(app.InputDeviceId);
                bool allDefault = !hasCustomOut && !hasCustomIn;

                static Border BuildCollapsedBadge(string iconGeo, string text, string fgRes, string bgRes, string borderRes, string tip, bool dashed = false)
                {
                    var rowPanel = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    var badgeIcon = CreateIcon(iconGeo, fgRes, 10.5);
                    badgeIcon.Margin = new Thickness(0, 0, 3.5, 0);
                    rowPanel.Children.Add(badgeIcon);

                    var badgeText = new TextBlock
                    {
                        Text = text,
                        FontSize = 10.2,
                        FontWeight = dashed ? FontWeights.Normal : FontWeights.SemiBold,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        MaxWidth = 64,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    BindRes(badgeText, TextBlock.ForegroundProperty, fgRes);
                    rowPanel.Children.Add(badgeText);

                    if (dashed)
                    {
                        var dashHost = new Grid();
                        var rect = new Rectangle
                        {
                            StrokeThickness = 1.1,
                            StrokeDashArray = new DoubleCollection { 3, 2 },
                            RadiusX = 5,
                            RadiusY = 5,
                            IsHitTestVisible = false
                        };
                        BindRes(rect, Shape.StrokeProperty, borderRes);
                        dashHost.Children.Add(rect);
                        rowPanel.Margin = new Thickness(6, 2, 6, 2);
                        dashHost.Children.Add(rowPanel);

                        var dashBorder = new Border
                        {
                            CornerRadius = new CornerRadius(5),
                            VerticalAlignment = VerticalAlignment.Center,
                            ToolTip = tip,
                            Child = dashHost
                        };
                        BindRes(dashBorder, Border.BackgroundProperty, bgRes);
                        return dashBorder;
                    }

                    var solidBorder = new Border
                    {
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(5),
                        Padding = new Thickness(5.5, 2, 5.5, 2),
                        VerticalAlignment = VerticalAlignment.Center,
                        ToolTip = tip,
                        Child = rowPanel
                    };
                    BindRes(solidBorder, Border.BackgroundProperty, bgRes);
                    BindRes(solidBorder, Border.BorderBrushProperty, borderRes);
                    return solidBorder;
                }

                if (allDefault)
                {
                    collapsedRight.Children.Add(BuildCollapsedBadge(
                        GeoMonitor, "Default", "BrushTextSecondary", "BrushControlBg", "BrushControlBorder",
                        "Following System Default", dashed: true));
                }
                else
                {
                    if (hasCustomOut)
                    {
                        collapsedRight.Children.Add(BuildCollapsedBadge(
                            GeoSpeaker, outAlias, "BrushAccent", "BrushAccentBg", "BrushAccent",
                            $"Output: {outAlias}"));
                    }
                    if (hasCustomIn)
                    {
                        var inBadge = BuildCollapsedBadge(
                            GeoMic, inAlias, "BrushSuccess", "BrushSuccessBg", "BrushSuccess",
                            $"Input: {inAlias}");
                        if (hasCustomOut) inBadge.Margin = new Thickness(4, 0, 0, 0);
                        collapsedRight.Children.Add(inBadge);
                    }
                }

                var collapsedMuteIcon = CreateIcon(playback.IsMuted ? GeoSpeakerMuted : GeoSpeaker, "BrushTextPrimary", 12.5);
                var collapsedMuteBtn = CreateSemanticButton(collapsedMuteIcon, new Thickness(0), 6);
                collapsedMuteBtn.Width = 24;
                collapsedMuteBtn.Height = 24;
                collapsedMuteBtn.Margin = new Thickness(4, 0, 0, 0);
                collapsedMuteBtn.VerticalAlignment = VerticalAlignment.Center;
                collapsedMuteBtn.Click += (_, _) =>
                {
                    bool muted = _audio.ToggleAppPlaybackMute(app.ExeName);
                    var nextState = _audio.GetAppPlaybackState(app.ExeName);
                    nextState.IsMuted = muted;
                    UpdateAppCardUiInPlace(handles, nextState);
                };
                collapsedRight.Children.Add(collapsedMuteBtn);

                handles.CollapsedMuteBtn = collapsedMuteBtn;
                handles.CollapsedMuteIcon = collapsedMuteIcon;

                Grid.SetColumn(collapsedRight, 2);
                hdrGrid.Children.Add(collapsedRight);
            }
            else
            {
                var rightHost = new Grid
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(4, 0, 3, 0)
                };

                // Playing inline panel: [24x24 Mute] + (Standard mode: [76px Slider] [30px %])
                var playingVolPanel = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center
                };

                var appMuteIcon = CreateIcon(playback.IsMuted ? GeoSpeakerMuted : GeoSpeaker, "BrushTextPrimary", 12.5);
                var appMuteBtn = CreateSemanticButton(appMuteIcon, new Thickness(0), 6);
                appMuteBtn.Width = 24;
                appMuteBtn.Height = 24;
                appMuteBtn.VerticalAlignment = VerticalAlignment.Center;
                appMuteBtn.Click += (_, _) =>
                {
                    bool muted = _audio.ToggleAppPlaybackMute(app.ExeName);
                    var nextState = _audio.GetAppPlaybackState(app.ExeName);
                    nextState.IsMuted = muted;
                    UpdateAppCardUiInPlace(handles, nextState);
                };
                playingVolPanel.Children.Add(appMuteBtn);
                handles.MuteBtn = appMuteBtn;
                handles.MuteIcon = appMuteIcon;

                if (!_settings.CompactMode)
                {
                    TextBlock appVolText = null!;
                    var appSlider = CreateSlimSlider("BrushAccent", height: 28, thumbVisualSize: 16);
                    appSlider.Width = 72;
                    appSlider.Margin = new Thickness(5, -2, 4, -2);
                    appSlider.ToolTip = $"{app.DisplayName} playback volume (scroll wheel ±5%)";
                    appSlider.ValueChanged += (_, _) =>
                    {
                        if (_updatingUi) return;
                        int val = (int)Math.Round(appSlider.Value);
                        _audio.SetAppPlaybackVolume(app.ExeName, val);
                        appVolText.Text = val + "%";
                    };
                    appSlider.PreviewMouseWheel += (_, e) =>
                    {
                        if (!appSlider.IsEnabled) return;
                        int delta = e.Delta > 0 ? 5 : -5;
                        appSlider.Value = Math.Clamp((int)Math.Round(appSlider.Value) + delta, 0, 100);
                        e.Handled = true;
                    };

                    appVolText = new TextBlock
                    {
                        Text = playback.VolumePercent + "%",
                        FontSize = 10.5,
                        Width = 30,
                        TextAlignment = TextAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    Typography.SetNumeralAlignment(appVolText, FontNumeralAlignment.Tabular);
                    BindRes(appVolText, TextBlock.ForegroundProperty, "BrushTextSecondary");

                    playingVolPanel.Children.Add(appSlider);
                    playingVolPanel.Children.Add(appVolText);
                    handles.Slider = appSlider;
                    handles.VolText = appVolText;
                }

                // Idle / Offline compact pill (replaces dead slider)
                var stateChipText = new TextBlock
                {
                    Text = "Offline",
                    FontSize = 10.5,
                    VerticalAlignment = VerticalAlignment.Center
                };
                BindRes(stateChipText, TextBlock.ForegroundProperty, "BrushTextSecondary");

                var stateChip = new Border
                {
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(6, 2, 6, 2),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = stateChipText
                };
                BindRes(stateChip, Border.BackgroundProperty, "BrushControlBg");
                BindRes(stateChip, Border.BorderBrushProperty, "BrushSectionBorder");

                rightHost.Children.Add(playingVolPanel);
                rightHost.Children.Add(stateChip);
                handles.PlayingVolPanel = playingVolPanel;
                handles.StateChip = stateChip;
                handles.StateChipText = stateChipText;

                Grid.SetColumn(rightHost, 2);
                hdrGrid.Children.Add(rightHost);
            }

            // Col 3: Pin / unpin button
            var pinBtn = CreateSemanticButton(CreateIcon(GeoPin, fromRow ? "BrushTextSecondary" : "BrushAccent", 13), new Thickness(0), 6);
            pinBtn.Width = 24;
            pinBtn.Height = 26;
            pinBtn.Background = Brushes.Transparent;
            pinBtn.BorderBrush = Brushes.Transparent;
            pinBtn.ToolTip = fromRow ? $"Pin {app.DisplayName} to the top" : $"Unpin {app.DisplayName} (move to the icon row)";
            pinBtn.Click += (_, _) => TogglePinned(app);
            Grid.SetColumn(pinBtn, 3);
            hdrGrid.Children.Add(pinBtn);

            // Col 4: ✕ Remove button
            var removeLbl = new TextBlock { Text = "✕", FontSize = 11.5 };
            BindRes(removeLbl, TextBlock.ForegroundProperty, "BrushTextSecondary");
            var removeBtn = CreateSemanticButton(removeLbl, new Thickness(0), 6);
            removeBtn.Width = 26;
            removeBtn.Height = 26;
            removeBtn.Background = Brushes.Transparent;
            removeBtn.BorderBrush = Brushes.Transparent;
            removeBtn.ToolTip = $"Remove {app.DisplayName} from Focus Apps";
            removeBtn.Click += (_, _) => RemoveFocusApp(app);
            Grid.SetColumn(removeBtn, 4);
            hdrGrid.Children.Add(removeBtn);

            stack.Children.Add(hdrGrid);

            // Rows 2 & 3 (only when expanded): 1-tap Output & Input alias quick buttons
            if (!collapsed)
            {
                // Output quick buttons row (cyan Speaker icon + Monitor default button + alias chips)
                var outRow = new Grid { Margin = new Thickness(0, 5, 0, 2) };
                outRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
                outRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var outRowIcon = CreateIcon(GeoSpeaker, "BrushAccent", 13.5);
                outRowIcon.HorizontalAlignment = HorizontalAlignment.Left;
                outRowIcon.VerticalAlignment = VerticalAlignment.Top;
                outRowIcon.Margin = new Thickness(1, 5, 0, 0);
                outRowIcon.ToolTip = "App Output device";
                outRow.Children.Add(outRowIcon);

                var outChipsPanel = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
                void PopulateAppOutChips()
                {
                    string? sysOutId = _allOutputs.FirstOrDefault(d => d.IsDefault)?.Id;
                    PopulateQuickChipPanel(
                        outChipsPanel,
                        EDataFlow.Render,
                        visibleOutputs,
                        _allOutputs,
                        app.OutputDeviceId,
                        sysOutId,
                        includeMonitorDefault: true,
                        onSelectDevice: devId =>
                        {
                            app.OutputDeviceId = devId == "default" ? null : devId;
                            customStripe.Visibility = (!string.IsNullOrWhiteSpace(app.OutputDeviceId) || !string.IsNullOrWhiteSpace(app.InputDeviceId))
                                ? Visibility.Visible
                                : Visibility.Collapsed;
                            SettingsManager.Save(_settings);
                            bool applied = _audio.ApplyAppRoute(app.ExeName, app.OutputDeviceId, app.InputDeviceId);
                            PopulateAppOutChips();
                            RefreshAppTile(app);
                            string label = ResolveAliasLabel(app.OutputDeviceId, _allOutputs);
                            ShowToast(applied
                                ? $"{app.DisplayName} Out → {label}"
                                : $"{app.DisplayName} Out saved ({label})");
                        });
                }
                PopulateAppOutChips();
                Grid.SetColumn(outChipsPanel, 1);
                outRow.Children.Add(outChipsPanel);
                stack.Children.Add(outRow);

                // Input quick buttons row (green Mic icon + Monitor default button + alias chips)
                var inRow = new Grid { Margin = new Thickness(0, 1, 0, 0) };
                inRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
                inRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var inRowIcon = CreateIcon(GeoMic, "BrushSuccess", 13.5);
                inRowIcon.HorizontalAlignment = HorizontalAlignment.Left;
                inRowIcon.VerticalAlignment = VerticalAlignment.Top;
                inRowIcon.Margin = new Thickness(1, 5, 0, 0);
                inRowIcon.ToolTip = "App Input (Mic) device";
                inRow.Children.Add(inRowIcon);

                var inChipsPanel = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
                void PopulateAppInChips()
                {
                    string? sysInId = _allInputs.FirstOrDefault(d => d.IsDefault)?.Id;
                    PopulateQuickChipPanel(
                        inChipsPanel,
                        EDataFlow.Capture,
                        visibleInputs,
                        _allInputs,
                        app.InputDeviceId,
                        sysInId,
                        includeMonitorDefault: true,
                        onSelectDevice: devId =>
                        {
                            app.InputDeviceId = devId == "default" ? null : devId;
                            customStripe.Visibility = (!string.IsNullOrWhiteSpace(app.OutputDeviceId) || !string.IsNullOrWhiteSpace(app.InputDeviceId))
                                ? Visibility.Visible
                                : Visibility.Collapsed;
                            SettingsManager.Save(_settings);
                            bool applied = _audio.ApplyAppRoute(app.ExeName, app.OutputDeviceId, app.InputDeviceId);
                            PopulateAppInChips();
                            RefreshAppTile(app);
                            string label = ResolveAliasLabel(app.InputDeviceId, _allInputs);
                            ShowToast(applied
                                ? $"{app.DisplayName} In → {label}"
                                : $"{app.DisplayName} In saved ({label})");
                        });
                }
                PopulateAppInChips();
                Grid.SetColumn(inChipsPanel, 1);
                inRow.Children.Add(inChipsPanel);
                stack.Children.Add(inRow);
            }

            _appCardUi[app.ExeName] = handles;
            UpdateAppCardUiInPlace(handles, playback);

            cardHost.Children.Add(stack);
            card.Child = cardHost;
            return card;
        }

        private void EnsureToastTimer()
        {
            if (_toastTimer != null) return;
            _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.3) };
            _toastTimer.Tick += (_, _) => ClearPendingUndoAndToast();
        }

        private void ClearPendingUndoAndToast()
        {
            _pendingUndo = null;
            _toastTimer?.Stop();
            _toastUndoBtn.Visibility = Visibility.Collapsed;
            _toastBorder.IsHitTestVisible = false;
            _toastBorder.Visibility = Visibility.Collapsed;
        }

        private void ShowToast(string message)
        {
            if (_isEmbeddedHost && EmbeddedToastRequested != null)
            {
                _pendingUndo = null;
                EmbeddedToastRequested.Invoke(message, null, null, 2300);
                return;
            }
            EnsureToastTimer();
            _pendingUndo = null;
            _toastUndoBtn.Visibility = Visibility.Collapsed;
            _toastBorder.IsHitTestVisible = false;
            _toastText.HorizontalAlignment = HorizontalAlignment.Center;
            _toastText.Text = message;
            _toastBorder.Visibility = Visibility.Visible;
            _toastTimer!.Stop();
            _toastTimer.Interval = TimeSpan.FromSeconds(2.3);
            _toastTimer.Start();
        }

        private void ShowUndoToast(string message, FocusAppConfig removedApp, int originalIndex)
        {
            EnsureToastTimer();
            _pendingUndo = (removedApp, originalIndex);
            _toastText.HorizontalAlignment = HorizontalAlignment.Left;
            _toastText.Text = message;
            _toastUndoBtn.Visibility = Visibility.Visible;
            _toastBorder.IsHitTestVisible = true;
            _toastBorder.Visibility = Visibility.Visible;
            _toastTimer!.Stop();
            _toastTimer.Interval = TimeSpan.FromSeconds(4.5);
            _toastTimer.Start();
        }

        private static void DisableTouchGestures(DependencyObject el)
        {
            Stylus.SetIsPressAndHoldEnabled(el, false);
            Stylus.SetIsFlicksEnabled(el, false);
            Stylus.SetIsTapFeedbackEnabled(el, false);
        }

        private void WireDragReorderHandle(
            Border dragHandle,
            StackPanel hostPanel,
            Border itemContainer,
            string accentResKey,
            Action<int, int> onCommit,
            Action onRestoreStyle,
            bool highlightBg)
        {
            DisableTouchGestures(dragHandle);

            void BeginDrag(double startY, TouchDevice? touchDevice)
            {
                int startIdx = hostPanel.Children.IndexOf(itemContainer);
                if (startIdx < 0 || hostPanel.Children.Count <= 1) return;

                // Disable ScrollViewer vertical touch panning while dragging so finger drag is never hijacked
                _mainScroll.PanningMode = PanningMode.None;

                int count = hostPanel.Children.Count;
                var mids = new double[count];
                double yAccum = 0;
                double draggedH = itemContainer.ActualHeight + itemContainer.Margin.Top + itemContainer.Margin.Bottom;
                double itemTop = 0;
                for (int i = 0; i < count; i++)
                {
                    if (hostPanel.Children[i] is FrameworkElement child)
                    {
                        double h = child.ActualHeight + child.Margin.Top + child.Margin.Bottom;
                        if (i == startIdx) itemTop = yAccum;
                        mids[i] = yAccum + (h / 2.0);
                        yAccum += h;
                    }
                }

                var session = new DragReorderSession
                {
                    Panel = hostPanel,
                    DraggedItem = itemContainer,
                    Handle = dragHandle,
                    StartIndex = startIdx,
                    TargetIndex = startIdx,
                    StartY = startY,
                    DraggedHeight = draggedH,
                    SlotMids = mids,
                    MinDy = -itemTop - 6,
                    MaxDy = Math.Max(6, (yAccum - (itemTop + draggedH)) + 6),
                    OnCommit = onCommit,
                    OnRestoreStyle = onRestoreStyle
                };

                _activeDrag = session;
                BindRes(itemContainer, Border.BorderBrushProperty, accentResKey);
                if (highlightBg) BindRes(itemContainer, Border.BackgroundProperty, "BrushSectionBg");
                Panel.SetZIndex(itemContainer, 100);
                itemContainer.RenderTransform = session.DragTransform;

                // Capture on the handle without ever detaching itemContainer from the visual tree!
                if (touchDevice != null) dragHandle.CaptureTouch(touchDevice);
                else dragHandle.CaptureMouse();
            }

            dragHandle.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if (e.StylusDevice != null) return;
                BeginDrag(e.GetPosition(hostPanel).Y, touchDevice: null);
                e.Handled = true;
            };
            dragHandle.PreviewMouseMove += (_, e) =>
            {
                if (_activeDrag?.DraggedItem == itemContainer && dragHandle.IsMouseCaptured)
                {
                    UpdateDragSession(e.GetPosition(hostPanel).Y);
                    e.Handled = true;
                }
            };
            dragHandle.PreviewMouseLeftButtonUp += (_, e) =>
            {
                if (_activeDrag?.DraggedItem == itemContainer)
                {
                    FinishDragSession();
                    e.Handled = true;
                }
            };
            dragHandle.LostMouseCapture += (_, _) =>
            {
                if (_activeDrag?.DraggedItem == itemContainer) FinishDragSession();
            };

            dragHandle.PreviewTouchDown += (_, e) =>
            {
                BeginDrag(e.GetTouchPoint(hostPanel).Position.Y, e.TouchDevice);
                e.Handled = true;
            };
            dragHandle.PreviewTouchMove += (_, e) =>
            {
                if (_activeDrag?.DraggedItem == itemContainer)
                {
                    UpdateDragSession(e.GetTouchPoint(hostPanel).Position.Y);
                    e.Handled = true;
                }
            };
            dragHandle.PreviewTouchUp += (_, e) =>
            {
                if (_activeDrag?.DraggedItem == itemContainer)
                {
                    dragHandle.ReleaseTouchCapture(e.TouchDevice);
                    FinishDragSession();
                    e.Handled = true;
                }
            };
            dragHandle.LostTouchCapture += (_, _) =>
            {
                if (_activeDrag?.DraggedItem == itemContainer) FinishDragSession();
            };
        }

        private void UpdateDragSession(double currentYInPanel)
        {
            var s = _activeDrag;
            if (s == null) return;

            double dy = Math.Clamp(currentYInPanel - s.StartY, s.MinDy, s.MaxDy);
            s.DragTransform.Y = dy;

            double draggedMid = s.SlotMids[s.StartIndex] + dy;
            int target = s.StartIndex;
            if (dy > 0)
            {
                for (int i = s.StartIndex + 1; i < s.SlotMids.Length; i++)
                {
                    if (draggedMid > s.SlotMids[i]) target = i;
                }
            }
            else if (dy < 0)
            {
                for (int i = s.StartIndex - 1; i >= 0; i--)
                {
                    if (draggedMid < s.SlotMids[i]) target = i;
                }
            }

            if (target != s.TargetIndex)
            {
                s.TargetIndex = target;
                for (int i = 0; i < s.Panel.Children.Count; i++)
                {
                    if (i == s.StartIndex) continue;
                    if (s.Panel.Children[i] is UIElement sibling)
                    {
                        double shift = 0;
                        if (target > s.StartIndex && i > s.StartIndex && i <= target)
                            shift = -s.DraggedHeight;
                        else if (target < s.StartIndex && i >= target && i < s.StartIndex)
                            shift = s.DraggedHeight;

                        if (sibling.RenderTransform is TranslateTransform tt) tt.Y = shift;
                        else sibling.RenderTransform = new TranslateTransform(0, shift);
                    }
                }
            }
        }

        private void FinishDragSession()
        {
            var s = _activeDrag;
            if (s == null) return;
            _activeDrag = null;

            _mainScroll.PanningMode = PanningMode.VerticalOnly;

            for (int i = 0; i < s.Panel.Children.Count; i++)
            {
                if (s.Panel.Children[i] is UIElement child)
                {
                    child.RenderTransform = null;
                    Panel.SetZIndex(child, 0);
                }
            }

            s.OnRestoreStyle();
            if (s.Handle.IsMouseCaptured) s.Handle.ReleaseMouseCapture();

            if (s.TargetIndex != s.StartIndex)
            {
                s.OnCommit(s.StartIndex, s.TargetIndex);
            }
        }

        private void RestorePosition()
        {
            if (_hwnd == IntPtr.Zero) return;

            if (_settings.HasPixelPosition)
            {
                SetWindowPos(_hwnd, IntPtr.Zero, _settings.LeftPx, _settings.TopPx, 0, 0,
                    SwpNoSize | SwpNoZOrder | SwpNoActivate);
                SyncScaleForCurrentMonitor(force: true);
                ClampToCurrentMonitorWorkArea();
            }
            else if (_settings.HasPosition)
            {
                Left = _settings.Left;
                Top = _settings.Top;
                SyncScaleForCurrentMonitor(force: true);
                ClampToCurrentMonitorWorkArea();
            }
            else
            {
                SyncScaleForCurrentMonitor(force: true);
                ResetPositionAndSize(showToast: false);
            }
        }

        private void ResetPositionAndSize(bool showToast)
        {
            _widthDip = DefaultWidthDip;
            _customHeightDip = null;
            _settings.WidthDip = DefaultWidthDip;
            _settings.CustomHeightDip = null;

            ApplyMonitorConstraintsAndDimensions(_currentScalePercent / 100.0);
            if (_settingsOpen || _addPickerOpen)
            {
                _lockedSubViewHeight = double.NaN;
                LockHeightToMainView();
            }
            else
            {
                ReleaseSubViewHeightLock();
            }
            UpdateLayout();

            if (_hwnd != IntPtr.Zero)
            {
                if (TryGetCurrentMonitorInfo(out MonitorInfoEx mi) && GetWindowRect(_hwnd, out WinRect wr))
                {
                    int w = Math.Max(1, wr.Right - wr.Left);
                    int h = Math.Max(1, wr.Bottom - wr.Top);
                    int x = Math.Max(mi.rcWork.Left, mi.rcWork.Right - w - 16);
                    int y = Math.Max(mi.rcWork.Top + 16, mi.rcWork.Bottom - h - 16);
                    SetWindowPos(_hwnd, IntPtr.Zero, x, y, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
                    SavePositionNow();
                    if (showToast) ShowToast("Position & size reset");
                    return;
                }
            }

            Rect work = SystemParameters.WorkArea;
            Left = work.Right - ActualWidth - 16;
            Top = Math.Max(work.Top + 16, work.Bottom - 440);
            SavePositionNow();
            if (showToast) ShowToast("Position & size reset");
        }

        private void ClampToCurrentMonitorWorkArea()
        {
            if (_hwnd == IntPtr.Zero) return;
            if (!GetWindowRect(_hwnd, out WinRect wr)) return;
            if (!TryGetCurrentMonitorInfo(out MonitorInfoEx mi)) return;

            int w = wr.Right - wr.Left;
            int h = wr.Bottom - wr.Top;
            int newX = wr.Left;
            int newY = wr.Top;

            if (newX < mi.rcWork.Left) newX = mi.rcWork.Left;
            if (newY < mi.rcWork.Top) newY = mi.rcWork.Top;
            if (newX + w > mi.rcWork.Right) newX = Math.Max(mi.rcWork.Left, mi.rcWork.Right - w);
            if (newY + h > mi.rcWork.Bottom) newY = Math.Max(mi.rcWork.Top, mi.rcWork.Bottom - h);

            if (newX != wr.Left || newY != wr.Top)
            {
                SetWindowPos(_hwnd, IntPtr.Zero, newX, newY, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
            }
        }

        private void AdjustCurrentMonitorScale(int deltaPercent)
        {
            SetCurrentMonitorScale(_currentScalePercent + deltaPercent, save: true, toast: true);
        }

        private void SetCurrentMonitorScale(int percent, bool save, bool toast)
        {
            int clamped = Math.Clamp(percent, 85, 160);
            _currentScalePercent = clamped;
            double factor = clamped / 100.0;

            _uiScale.ScaleX = factor;
            _uiScale.ScaleY = factor;

            ApplyMonitorConstraintsAndDimensions(factor);

            if (_scalePercentText != null) _scalePercentText.Text = clamped + "%";
            if (_scaleMonitorTag != null) _scaleMonitorTag.Text = FormatMonitorLabel(_currentMonitorKey);
            foreach (var preset in _scalePresetButtons)
            {
                bool active = preset.Percent == clamped;
                BindRes(preset.Button, Control.BackgroundProperty, active ? "BrushAccentBg" : "BrushControlBg");
                BindRes(preset.Button, Control.BorderBrushProperty, active ? "BrushAccent" : "BrushSectionBorder");
                BindRes(preset.Label, TextBlock.ForegroundProperty, active ? "BrushAccent" : "BrushTextSecondary");
                preset.Label.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            }

            if (save)
            {
                _settings.MonitorScalePercent[_currentMonitorKey] = clamped;
                SettingsManager.Save(_settings);
            }

            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(ClampToCurrentMonitorWorkArea));
            if (toast) ShowToast($"UI Size: {clamped}% ({FormatMonitorLabel(_currentMonitorKey)})");
        }

        private void SyncScaleForCurrentMonitor(bool force)
        {
            string monKey = GetCurrentMonitorKey();
            if (!force && string.Equals(monKey, _currentMonitorKey, StringComparison.OrdinalIgnoreCase))
            {
                ApplyMonitorConstraintsAndDimensions(_currentScalePercent / 100.0);
                return;
            }

            _currentMonitorKey = monKey;
            int savedPct = _settings.MonitorScalePercent.TryGetValue(monKey, out int pct) ? pct : 100;
            SetCurrentMonitorScale(savedPct, save: false, toast: false);
        }

        private void ApplyMonitorConstraintsAndDimensions(double scaleFactor)
        {
            if (_mainScroll == null || _cardBorder == null) return;
            double safeScale = Math.Max(0.85, scaleFactor);
            double workWidthDips = SystemParameters.WorkArea.Width;
            double workHeightDips = SystemParameters.WorkArea.Height;
            if (TryGetCurrentMonitorInfo(out MonitorInfoEx mi))
            {
                var dpi = VisualTreeHelper.GetDpi(this);
                double dpiScaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
                double dpiScaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
                workWidthDips = (mi.rcWork.Right - mi.rcWork.Left) / dpiScaleX;
                workHeightDips = (mi.rcWork.Bottom - mi.rcWork.Top) / dpiScaleY;
            }

            double maxLogicalW = Math.Clamp((workWidthDips - 24.0) / safeScale, MinWidthDip, MaxWidthDip);
            double maxLogicalH = Math.Max(MinHeightDip, (workHeightDips - 24.0) / safeScale);

            double clampedW = Math.Clamp(_widthDip, MinWidthDip, maxLogicalW);
            _cardBorder.Width = clampedW;

            if (_customHeightDip.HasValue)
            {
                double clampedH = Math.Clamp(_customHeightDip.Value, MinHeightDip, maxLogicalH);
                _cardBorder.Height = clampedH;
                _mainScroll.MaxHeight = double.PositiveInfinity;
                _lockedSubViewHeight = double.NaN;
                _mainScroll.Height = double.NaN;
            }
            else
            {
                _cardBorder.Height = double.NaN;
                double availableLogical = (workHeightDips - 115.0) / safeScale;
                _mainScroll.MaxHeight = Math.Clamp(availableLogical, MinHeightDip, 680.0);
            }

            UpdateResponsiveSystemChipColumns();
        }

        private string GetCurrentMonitorKey()
        {
            if (TryGetCurrentMonitorInfo(out MonitorInfoEx mi) && !string.IsNullOrWhiteSpace(mi.szDevice))
            {
                return mi.szDevice.Trim();
            }
            return "DEFAULT";
        }

        private static string FormatMonitorLabel(string monitorKey)
        {
            if (string.IsNullOrWhiteSpace(monitorKey) || monitorKey == "DEFAULT") return "Display";
            string cleaned = monitorKey.Replace(@"\\.\", string.Empty).Replace("DISPLAY", "Display ");
            return cleaned.Trim();
        }

        private bool TryGetCurrentMonitorInfo(out MonitorInfoEx info)
        {
            info = new MonitorInfoEx { cbSize = Marshal.SizeOf<MonitorInfoEx>() };
            if (_hwnd == IntPtr.Zero) return false;
            IntPtr hMon = MonitorFromWindow(_hwnd, MonitorDefaultToNearest);
            if (hMon == IntPtr.Zero) return false;
            return GetMonitorInfo(hMon, ref info);
        }

        private void ScheduleAliasSave()
        {
            _aliasEditDirty = true;
            if (_aliasSaveTimer == null)
            {
                _aliasSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
                _aliasSaveTimer.Tick += (_, _) => FlushPendingAliasSave();
            }
            _aliasSaveTimer.Stop();
            _aliasSaveTimer.Start();
        }

        private void FlushPendingAliasSave(bool renderMainChips = true)
        {
            _aliasSaveTimer?.Stop();
            if (!_aliasEditDirty) return;
            _aliasEditDirty = false;
            SettingsManager.Save(_settings);
            if (renderMainChips)
            {
                RenderSystemDefaultChips();
                RenderFocusApps();
            }
        }

        private void SchedulePositionSave()
        {
            if (_savePosTimer == null)
            {
                _savePosTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
                _savePosTimer.Tick += (_, _) =>
                {
                    _savePosTimer.Stop();
                    SavePositionNow();
                };
            }
            _savePosTimer.Stop();
            _savePosTimer.Start();
        }

        private void SavePositionNow()
        {
            if (!IsVisible || WindowState == WindowState.Minimized) return;
            if (_hwnd != IntPtr.Zero && GetWindowRect(_hwnd, out WinRect wr) &&
                wr.Left > -30000 && wr.Top > -30000 && (wr.Right - wr.Left) > 50 && (wr.Bottom - wr.Top) > 50)
            {
                _settings.LeftPx = wr.Left;
                _settings.TopPx = wr.Top;
                _settings.HasPixelPosition = true;
            }
            if (!double.IsNaN(Left) && !double.IsNaN(Top))
            {
                _settings.Left = Left;
                _settings.Top = Top;
                _settings.HasPosition = true;
            }
            _settings.WidthDip = Math.Round(_widthDip, 1);
            _settings.CustomHeightDip = _customHeightDip.HasValue ? Math.Round(_customHeightDip.Value, 1) : null;
            SettingsManager.Save(_settings);
        }

        private IntPtr WindowWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WmNcHitTest = 0x0084;
            const int WmEnterSizeMove = 0x0231;
            const int WmExitSizeMove = 0x0232;
            const int HtCaption = 2;

            if (msg == WmEnterSizeMove)
            {
                _isMovingWindow = true;
            }
            else if (msg == WmExitSizeMove)
            {
                _isMovingWindow = false;
                SyncScaleForCurrentMonitor(force: false);
                ClampToCurrentMonitorWorkArea();
                SavePositionNow();
            }
            else if (msg == WmNcHitTest && _titleDragArea != null)
            {
                // Return HTCAPTION ONLY on the top title drag area, EXCLUDING resize grips and the clickable Mic Muted pill
                int screenX = unchecked((short)(lParam.ToInt64() & 0xFFFF));
                int screenY = unchecked((short)((lParam.ToInt64() >> 16) & 0xFFFF));
                var screenPt = new Point(screenX, screenY);
                try
                {
                    foreach (var thumb in _resizeThumbs)
                    {
                        if (thumb.ActualWidth <= 0 || thumb.ActualHeight <= 0) continue;
                        Point gripPt = thumb.PointFromScreen(screenPt);
                        if (gripPt.X >= 0 && gripPt.Y >= 0 && gripPt.X <= thumb.ActualWidth && gripPt.Y <= thumb.ActualHeight)
                        {
                            return IntPtr.Zero;
                        }
                    }

                    if (_micMutedPill != null && _micMutedPill.Visibility == Visibility.Visible)
                    {
                        Point pillPt = _micMutedPill.PointFromScreen(screenPt);
                        if (pillPt.X >= 0 && pillPt.Y >= 0 && pillPt.X <= _micMutedPill.ActualWidth && pillPt.Y <= _micMutedPill.ActualHeight)
                        {
                            return IntPtr.Zero;
                        }
                    }

                    Point pt = _titleDragArea.PointFromScreen(screenPt);
                    if (pt.X >= 0 && pt.Y >= 0 && pt.X <= _titleDragArea.ActualWidth && pt.Y <= _titleDragArea.ActualHeight)
                    {
                        handled = true;
                        return new IntPtr(HtCaption);
                    }
                }
                catch { }
            }

            return IntPtr.Zero;
        }

        public void RequestGracefulExit() => QuitApp();

        internal FrameworkElement DetachEmbeddedMainView()
        {
            if (_embeddedMainHost != null) return _embeddedMainHost;

            if (_mainAudioView.Parent is Panel p1) p1.Children.Remove(_mainAudioView);
            if (_addAppPicker.Parent is Panel p2) p2.Children.Remove(_addAppPicker);
            if (_toastBorder.Parent is Panel p3) p3.Children.Remove(_toastBorder);

            var bodyStack = new StackPanel();
            bodyStack.Children.Add(_addAppPicker);
            bodyStack.Children.Add(_mainAudioView);

            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                PanningMode = PanningMode.VerticalOnly,
                Content = bodyStack
            };

            _embeddedMainHost = new Grid();
            System.Windows.Documents.TextElement.SetFontFamily(_embeddedMainHost, UiFont);
            _embeddedMainHost.Children.Add(scroll);
            _embeddedMainHost.Children.Add(_toastBorder);
            ThemePalette.ApplyToResources(_embeddedMainHost.Resources, _isLightTheme);
            RefreshDevicesAndUi(reapplyPinnedRoutes: false);
            return _embeddedMainHost;
        }

        internal FrameworkElement DetachEmbeddedSettingsView()
        {
            if (_embeddedSettingsHost != null) return _embeddedSettingsHost;

            if (_settingsView.Parent is Panel p) p.Children.Remove(_settingsView);
            _settingsView.Visibility = Visibility.Visible;
            RenderSettingsDeviceLists();

            _embeddedSettingsHost = new Border { Child = _settingsView };
            ThemePalette.ApplyToResources(_embeddedSettingsHost.Resources, _isLightTheme);
            return _embeddedSettingsHost;
        }

        internal void ApplyEmbeddedTheme(bool isLight)
        {
            _isLightTheme = isLight;
            ThemePalette.ApplyToResources(Resources, isLight);
            if (_embeddedMainHost != null) ThemePalette.ApplyToResources(_embeddedMainHost.Resources, isLight);
            if (_embeddedSettingsHost != null) ThemePalette.ApplyToResources(_embeddedSettingsHost.Resources, isLight);
            ApplyThemeVisuals();
        }

        internal void SetEmbeddedCompactMode(bool isCompact)
        {
            if (!_isEmbeddedHost) return;
            _embeddedCompactMode = isCompact;
            if (isCompact && _addPickerOpen)
            {
                _addPickerOpen = false;
                _addAppPicker.Visibility = Visibility.Collapsed;
                _mainAudioView.Visibility = Visibility.Visible;
            }
            if (_focusAppsHeader != null)
                _focusAppsHeader.Visibility = isCompact ? Visibility.Collapsed : Visibility.Visible;
            if (_focusAppsPanel != null)
                _focusAppsPanel.Visibility = isCompact ? Visibility.Collapsed : Visibility.Visible;
            if (_routingHintPanel != null)
                _routingHintPanel.Visibility = isCompact
                    ? Visibility.Collapsed
                    : (_routingHintOpen ? Visibility.Visible : Visibility.Collapsed);
            if (_sysDefaultCard != null)
                _sysDefaultCard.Margin = isCompact ? new Thickness(0) : new Thickness(0, 0, 0, 10);
        }

        /// <summary>Drives the app list the way a user would, with made-up apps. The caller supplies an empty data folder.</summary>
        internal static void RunAppListSelfTest(Action<bool, string> check)
        {
            var settings = new WidgetSettings();
            foreach (string name in new[] { "Alpha", "Beta", "Gamma", "Delta" })
                settings.PinnedApps.Add(new FocusAppConfig { ExeName = $"audioroute-test-{name}.exe", DisplayName = name, Collapsed = true });
            SettingsManager.Save(settings);

            var window = new MainWindow(isEmbeddedHost: true);
            try
            {
                var view = window.DetachEmbeddedMainView();
                var list = window._settings.PinnedApps;
                void Layout()
                {
                    view.Measure(new Size(340, 900));
                    view.Arrange(new Rect(0, 0, 340, 900));
                    view.UpdateLayout();
                }
                Button Tile(string name) => window._appTileUi[$"audioroute-test-{name}.exe"].Tile;
                bool HasCard(string name) => window._appCardUi.ContainsKey($"audioroute-test-{name}.exe");
                double TileTop() => Tile("Beta").TranslatePoint(new Point(0, 0), view).Y;
                static void Press(Button b) => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

                Layout();
                check(HasCard("Alpha") && window._appCardUi.Count == 1 && window._appTileUi.Count == 3, "First app is a card, the others are icons, none is open");

                double top = TileTop();
                double closedHeight = window._focusAppsPanel.ActualHeight;
                Press(Tile("Beta"));
                Layout();
                check(HasCard("Beta") && window._appCardUi.Count == 2 && Math.Abs(TileTop() - top) < 0.5, "Clicking an icon opens its card below and no icon moves");
                Press(Tile("Gamma"));
                Layout();
                check(HasCard("Gamma") && !HasCard("Beta"), "Clicking another icon switches to it");
                Press(Tile("Gamma"));
                Layout();
                check(window._appCardUi.Count == 1 && Math.Abs(window._focusAppsPanel.ActualHeight - closedHeight) < 0.5, "Clicking the open icon closes it");

                Press(Tile("Gamma"));
                window.TogglePinned(list[2]);
                Layout();
                check(list[2].Pinned == true && HasCard("Gamma") && window._appTileUi.Count == 2 && window._openAppExe == null, "Pinning moves an icon to the cards");
                check(SettingsManager.Load().PinnedApps.Count(a => a.Pinned == true) == 2, "Pinned apps are saved");
                window.TogglePinned(list[0]);
                window.TogglePinned(list[2]);
                Layout();
                check(window._appCardUi.Count == 0 && window._appTileUi.Count == 4, "All apps can be icons");
                check(SettingsManager.Load().PinnedApps.All(a => a.Pinned == false), "Unpinning every app survives a restart");

                static bool HasText(DependencyObject root, string text) =>
                    root is TextBlock t && t.Text == text || LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().Any(c => HasText(c, text));
                check(HasText(window.DetachEmbeddedSettingsView(), VersionText), $"Settings ends with the version ({VersionText})");
            }
            finally { window.DisposeEmbeddedHost(); }
        }

        internal void InvokeEmbeddedHeaderPillClick() =>
            ToggleSystemMuteAndSync(EDataFlow.Capture, showToast: true);

        internal void DisposeEmbeddedHost()
        {
            _allowClose = true;
            _pollTimer.Stop();
            FlushPendingAliasSave(renderMainChips: false);
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            _wndSource?.RemoveHook(WindowWndProc);
            _hotkeys.Dispose();
            _tray?.Dispose();
            _audio.Dispose();
            try { Close(); } catch { }
        }

        private void QuitApp()
        {
            _allowClose = true;
            _pollTimer.Stop();
            FlushPendingAliasSave(renderMainChips: false);
            SavePositionNow();
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            _wndSource?.RemoveHook(WindowWndProc);
            _hotkeys.Dispose();
            _tray?.Dispose();
            _audio.Dispose();
            Application.Current.Shutdown();
        }

        #region Multi-Monitor Win32 Interop

        private const uint MonitorDefaultToNearest = 2;
        private const uint SwpNoSize = 0x0001;
        private const uint SwpNoZOrder = 0x0004;
        private const uint SwpNoActivate = 0x0010;

        [StructLayout(LayoutKind.Sequential)]
        private struct WinPoint
        {
            public int X, Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WinRect
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MonitorInfoEx
        {
            public int cbSize;
            public WinRect rcMonitor;
            public WinRect rcWork;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szDevice;
        }

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out WinPoint lpPoint);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetWindowRect(IntPtr hWnd, out WinRect lpRect);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfoEx lpmi);

        #endregion

        #region WPF Visual Helpers

        private static void BindRes(FrameworkElement el, DependencyProperty prop, string resourceKey)
        {
            el.SetResourceReference(prop, resourceKey);
        }

        private static void BindRes(FrameworkContentElement el, DependencyProperty prop, string resourceKey)
        {
            el.SetResourceReference(prop, resourceKey);
        }

        private static void SetOptionalRes(FrameworkElement el, DependencyProperty prop, string? resourceKey, object fallbackValue)
        {
            if (resourceKey != null) el.SetResourceReference(prop, resourceKey);
            else el.SetValue(prop, fallbackValue);
        }

        private void ApplyScrollBarResources()
        {
            const string scrollBarStyleXaml = @"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
       TargetType='ScrollBar'>
  <Setter Property='Width' Value='8'/>
  <Setter Property='MinWidth' Value='8'/>
  <Setter Property='Background' Value='Transparent'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='ScrollBar'>
        <Grid Background='Transparent' Margin='2,2,0,2'>
          <Track x:Name='PART_Track' IsDirectionReversed='True'>
            <Track.DecreaseRepeatButton>
              <RepeatButton Command='ScrollBar.PageUpCommand' Opacity='0' Focusable='False'/>
            </Track.DecreaseRepeatButton>
            <Track.IncreaseRepeatButton>
              <RepeatButton Command='ScrollBar.PageDownCommand' Opacity='0' Focusable='False'/>
            </Track.IncreaseRepeatButton>
            <Track.Thumb>
              <Thumb Focusable='False'>
                <Thumb.Template>
                  <ControlTemplate TargetType='Thumb'>
                    <Border x:Name='ThumbBd' Background='{DynamicResource BrushScrollThumb}' CornerRadius='3' Margin='1,0'/>
                    <ControlTemplate.Triggers>
                      <Trigger Property='IsMouseOver' Value='True'>
                        <Setter TargetName='ThumbBd' Property='Background' Value='{DynamicResource BrushScrollThumbHover}'/>
                      </Trigger>
                      <Trigger Property='IsDragging' Value='True'>
                        <Setter TargetName='ThumbBd' Property='Background' Value='{DynamicResource BrushScrollThumbDrag}'/>
                      </Trigger>
                    </ControlTemplate.Triggers>
                  </ControlTemplate>
                </Thumb.Template>
              </Thumb>
            </Track.Thumb>
          </Track>
        </Grid>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>";

            Resources[typeof(ScrollBar)] = (Style)XamlReader.Parse(scrollBarStyleXaml);
        }

        private static Style CreateKeyboardFocusStyle()
        {
            const string focusXaml = @"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>
  <Setter Property='Control.Template'>
    <Setter.Value>
      <ControlTemplate>
        <Border BorderBrush='{DynamicResource BrushFocusRing}' BorderThickness='1.5' CornerRadius='7' Margin='-2' SnapsToDevicePixels='True'/>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>";
            return (Style)XamlReader.Parse(focusXaml);
        }

        private static FrameworkElement BuildNativeAppIconElement(ImageSource? iconSrc)
        {
            if (iconSrc != null)
            {
                return new Image
                {
                    Source = iconSrc,
                    Width = 18,
                    Height = 18,
                    VerticalAlignment = VerticalAlignment.Center
                };
            }

            var fallbackTxt = new TextBlock
            {
                Text = "A",
                FontSize = 10,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(fallbackTxt, TextBlock.ForegroundProperty, "BrushTextSecondary");

            var fallbackBd = new Border
            {
                Width = 18,
                Height = 18,
                CornerRadius = new CornerRadius(4),
                BorderThickness = new Thickness(1),
                Child = fallbackTxt
            };
            BindRes(fallbackBd, Border.BackgroundProperty, "BrushControlBg");
            BindRes(fallbackBd, Border.BorderBrushProperty, "BrushSectionBorder");
            return fallbackBd;
        }

        private static Path CreateIcon(string geometry, string strokeResKey, double size)
        {
            var path = new Path
            {
                Data = Geometry.Parse(geometry),
                StrokeThickness = 1.7,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            BindRes(path, Shape.StrokeProperty, strokeResKey);
            return path;
        }

        private static (Button Btn, Path Icon) CreateHeaderIconButton(string geo, string tooltip, string strokeResKey = "BrushTextSecondary")
        {
            var icon = new Path
            {
                Data = Geometry.Parse(geo),
                StrokeThickness = 2.0,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round
            };
            BindRes(icon, Shape.StrokeProperty, strokeResKey);

            var canvas = new Canvas { Width = 24, Height = 24 };
            canvas.Children.Add(icon);
            var viewbox = new Viewbox
            {
                Width = 14.5,
                Height = 14.5,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = canvas
            };

            return (CreateHeaderButton(viewbox, tooltip), icon);
        }

        private static Button CreateHeaderButton(UIElement icon, string tooltip)
        {
            var btn = CreateSemanticButton(icon, new Thickness(0), 8);
            btn.Width = 32;
            btn.Height = 32;
            btn.Margin = new Thickness(4, 0, 0, 0);
            btn.Background = Brushes.Transparent;
            btn.BorderBrush = Brushes.Transparent;
            btn.ToolTip = tooltip;
            return btn;
        }

        private static CheckBox CreateFluentToggleSwitch(object labelContent, bool isChecked, string accentResKey)
        {
            string xaml =
                "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='CheckBox'>" +
                "<Grid Background='Transparent'>" +
                "  <Grid.ColumnDefinitions>" +
                "    <ColumnDefinition Width='*'/>" +
                "    <ColumnDefinition Width='Auto'/>" +
                "  </Grid.ColumnDefinitions>" +
                "  <ContentPresenter Grid.Column='0' VerticalAlignment='Center' Margin='0,0,10,0'/>" +
                "  <Border x:Name='Track' Grid.Column='1' Width='38' Height='20' CornerRadius='10' " +
                "          Background='{DynamicResource BrushSwitchTrackOff}' BorderBrush='{DynamicResource BrushSwitchBorderOff}' BorderThickness='1' VerticalAlignment='Center'>" +
                "    <Ellipse x:Name='Knob' Width='14' Height='14' Fill='{DynamicResource BrushSwitchKnobOff}' HorizontalAlignment='Left' VerticalAlignment='Center' Margin='2,0,2,0'/>" +
                "  </Border>" +
                "</Grid>" +
                "<ControlTemplate.Triggers>" +
                "  <Trigger Property='IsChecked' Value='True'>" +
                "    <Setter TargetName='Track' Property='Background' Value='{DynamicResource " + accentResKey + "}'/>" +
                "    <Setter TargetName='Track' Property='BorderBrush' Value='{DynamicResource " + accentResKey + "}'/>" +
                "    <Setter TargetName='Knob' Property='Fill' Value='{DynamicResource BrushAccentFg}'/>" +
                "    <Setter TargetName='Knob' Property='HorizontalAlignment' Value='Right'/>" +
                "  </Trigger>" +
                "  <Trigger Property='IsMouseOver' Value='True'>" +
                "    <Setter TargetName='Track' Property='BorderBrush' Value='{DynamicResource " + accentResKey + "}'/>" +
                "  </Trigger>" +
                "</ControlTemplate.Triggers>" +
                "</ControlTemplate>";

            return new CheckBox
            {
                Content = labelContent,
                IsChecked = isChecked,
                Cursor = Cursors.Hand,
                FocusVisualStyle = KeyboardFocusStyle,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Template = (ControlTemplate)XamlReader.Parse(xaml)
            };
        }

        private static ControlTemplate CreateFluentCheckBoxTemplate(string accentResKey)
        {
            string xaml =
                "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='CheckBox'>" +
                "<Grid Background='Transparent'>" +
                "  <Grid.ColumnDefinitions>" +
                "    <ColumnDefinition Width='Auto'/>" +
                "    <ColumnDefinition Width='*'/>" +
                "  </Grid.ColumnDefinitions>" +
                "  <Border x:Name='Box' Width='18' Height='18' CornerRadius='5' Background='{DynamicResource BrushControlBg}' BorderBrush='{DynamicResource BrushCheckBoxBorder}' BorderThickness='1.2' VerticalAlignment='Center' Margin='0,0,8,0'>" +
                "    <Path x:Name='CheckMark' Data='M 3.5,8.5 L 7,12 L 13.5,4.5' Stroke='{DynamicResource BrushAccentFg}' StrokeThickness='2' StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round' Visibility='Collapsed'/>" +
                "  </Border>" +
                "  <ContentPresenter Grid.Column='1' VerticalAlignment='Center'/>" +
                "</Grid>" +
                "<ControlTemplate.Triggers>" +
                "  <Trigger Property='IsChecked' Value='True'>" +
                "    <Setter TargetName='Box' Property='Background' Value='{DynamicResource " + accentResKey + "}'/>" +
                "    <Setter TargetName='Box' Property='BorderBrush' Value='{DynamicResource " + accentResKey + "}'/>" +
                "    <Setter TargetName='CheckMark' Property='Visibility' Value='Visible'/>" +
                "  </Trigger>" +
                "  <Trigger Property='IsMouseOver' Value='True'>" +
                "    <Setter TargetName='Box' Property='BorderBrush' Value='{DynamicResource " + accentResKey + "}'/>" +
                "  </Trigger>" +
                "</ControlTemplate.Triggers>" +
                "</ControlTemplate>";
            return (ControlTemplate)XamlReader.Parse(xaml);
        }

        private static Button CreateAccentButton(object content, Thickness padding, double radius)
        {
            var btn = CreateSemanticButton(content, padding, radius);
            BindRes(btn, Control.BackgroundProperty, "BrushAccent");
            BindRes(btn, Control.BorderBrushProperty, "BrushAccent");
            return btn;
        }

        private static Button CreateStyledButton(object content, Thickness padding, double radius)
        {
            return CreateSemanticButton(content, padding, radius);
        }

        private static Button CreateSemanticButton(object content, Thickness padding, double radius, bool dashedBorder = false)
        {
            var btn = new Button
            {
                Content = content,
                Padding = padding,
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                FocusVisualStyle = KeyboardFocusStyle
            };
            BindRes(btn, Control.BackgroundProperty, "BrushControlBg");
            BindRes(btn, Control.BorderBrushProperty, "BrushSectionBorder");

            double innerRadius = Math.Max(0, radius - 1);
            string rStr = radius.ToString(CultureInfo.InvariantCulture);
            string innerStr = innerRadius.ToString(CultureInfo.InvariantCulture);

            string borderMarkup = dashedBorder
                ? "<Border x:Name='Bd' Background='{TemplateBinding Background}' CornerRadius='" + rStr + "'>" +
                  "  <Grid>" +
                  "    <Rectangle Stroke='{TemplateBinding BorderBrush}' StrokeThickness='1.2' StrokeDashArray='3,2' RadiusX='" + rStr + "' RadiusY='" + rStr + "' IsHitTestVisible='False'/>" +
                  "    <Border x:Name='HoverOverlay' Background='Transparent' CornerRadius='" + innerStr + "' IsHitTestVisible='False'/>" +
                  "    <ContentPresenter Margin='{TemplateBinding Padding}' HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='{TemplateBinding VerticalContentAlignment}'/>" +
                  "  </Grid>" +
                  "</Border>"
                : "<Border x:Name='Bd' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='" + rStr + "'>" +
                  "  <Grid>" +
                  "    <Border x:Name='HoverOverlay' Background='Transparent' CornerRadius='" + innerStr + "' IsHitTestVisible='False'/>" +
                  "    <ContentPresenter Margin='{TemplateBinding Padding}' HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='{TemplateBinding VerticalContentAlignment}'/>" +
                  "  </Grid>" +
                  "</Border>";

            string xaml =
                "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>" +
                borderMarkup +
                "<ControlTemplate.Triggers>" +
                "  <Trigger Property='IsMouseOver' Value='True'>" +
                "    <Setter TargetName='HoverOverlay' Property='Background' Value='{DynamicResource BrushHoverOverlay}'/>" +
                "  </Trigger>" +
                "  <Trigger Property='IsPressed' Value='True'>" +
                "    <Setter TargetName='HoverOverlay' Property='Background' Value='{DynamicResource BrushPressOverlay}'/>" +
                "  </Trigger>" +
                "</ControlTemplate.Triggers>" +
                "</ControlTemplate>";

            btn.Template = (ControlTemplate)XamlReader.Parse(xaml);
            return btn;
        }

        private static Slider CreateSlimSlider(string accentResKey, double height, double thumbVisualSize)
        {
            double halfThumb = thumbVisualSize / 2.0;
            double dotSize = Math.Max(7, thumbVisualSize - 7);
            string hStr = height.ToString(CultureInfo.InvariantCulture);
            string tv = thumbVisualSize.ToString(CultureInfo.InvariantCulture);
            string hr = halfThumb.ToString(CultureInfo.InvariantCulture);
            string ds = dotSize.ToString(CultureInfo.InvariantCulture);

            string xaml =
                "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' " +
                "xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Slider'>" +
                "<Grid Background='Transparent' Height='" + hStr + "' VerticalAlignment='Center'>" +
                "  <Border Height='5' Margin='1,0' CornerRadius='2.5' Background='{DynamicResource BrushSliderTrack}' VerticalAlignment='Center' IsHitTestVisible='False'/>" +
                "  <Track x:Name='PART_Track' IsHitTestVisible='False'>" +
                "    <Track.DecreaseRepeatButton>" +
                "      <RepeatButton Command='Slider.DecreaseLarge' Focusable='False' IsHitTestVisible='False'>" +
                "        <RepeatButton.Template>" +
                "          <ControlTemplate TargetType='RepeatButton'>" +
                "            <Border Height='5' Margin='1,0,0,0' CornerRadius='2.5,0,0,2.5' Background='{DynamicResource " + accentResKey + "}' VerticalAlignment='Center'/>" +
                "          </ControlTemplate>" +
                "        </RepeatButton.Template>" +
                "      </RepeatButton>" +
                "    </Track.DecreaseRepeatButton>" +
                "    <Track.IncreaseRepeatButton>" +
                "      <RepeatButton Command='Slider.IncreaseLarge' Focusable='False' IsHitTestVisible='False'>" +
                "        <RepeatButton.Template>" +
                "          <ControlTemplate TargetType='RepeatButton'>" +
                "            <Border Height='" + hStr + "' Background='Transparent'/>" +
                "          </ControlTemplate>" +
                "        </RepeatButton.Template>" +
                "      </RepeatButton>" +
                "    </Track.IncreaseRepeatButton>" +
                "    <Track.Thumb>" +
                "      <Thumb Focusable='False' IsHitTestVisible='False'>" +
                "        <Thumb.Template>" +
                "          <ControlTemplate TargetType='Thumb'>" +
                "            <Grid Width='" + tv + "' Height='" + hStr + "' Background='Transparent'>" +
                "              <Border Width='" + tv + "' Height='" + tv + "' CornerRadius='" + hr + "' Background='{DynamicResource BrushSliderThumbBg}' BorderBrush='{DynamicResource BrushSliderThumbBorder}' BorderThickness='1.2'>" +
                "                <Ellipse x:Name='dot' Width='" + ds + "' Height='" + ds + "' Fill='{DynamicResource " + accentResKey + "}'/>" +
                "              </Border>" +
                "            </Grid>" +
                "          </ControlTemplate>" +
                "        </Thumb.Template>" +
                "      </Thumb>" +
                "    </Track.Thumb>" +
                "  </Track>" +
                "</Grid>" +
                "</ControlTemplate>";

            var slider = new Slider
            {
                Minimum = 0,
                Maximum = 100,
                IsSnapToTickEnabled = true,
                TickFrequency = 1,
                IsMoveToPointEnabled = false,
                Cursor = Cursors.Hand,
                FocusVisualStyle = KeyboardFocusStyle,
                Height = height,
                Template = (ControlTemplate)XamlReader.Parse(xaml)
            };
            DisableTouchGestures(slider);

            // Direct full-track touch & mouse scrubbing: touch or click ANYWHERE along the bar and slide smoothly
            // without needing to hit the thumb center, and capture touch so ScrollViewer never hijacks horizontal drags.
            void UpdateValueFromX(double x)
            {
                double pad = Math.Min(halfThumb, slider.ActualWidth * 0.25);
                double usable = Math.Max(1.0, slider.ActualWidth - (2.0 * pad));
                double ratio = Math.Clamp((x - pad) / usable, 0.0, 1.0);
                slider.Value = Math.Round(slider.Minimum + ratio * (slider.Maximum - slider.Minimum));
            }

            slider.PreviewTouchDown += (_, e) =>
            {
                if (!slider.IsEnabled) return;
                slider.CaptureTouch(e.TouchDevice);
                UpdateValueFromX(e.GetTouchPoint(slider).Position.X);
                e.Handled = true;
            };
            slider.PreviewTouchMove += (_, e) =>
            {
                if (!slider.AreAnyTouchesCaptured) return;
                UpdateValueFromX(e.GetTouchPoint(slider).Position.X);
                e.Handled = true;
            };
            slider.PreviewTouchUp += (_, e) =>
            {
                if (!slider.AreAnyTouchesCaptured) return;
                UpdateValueFromX(e.GetTouchPoint(slider).Position.X);
                slider.ReleaseTouchCapture(e.TouchDevice);
                e.Handled = true;
            };

            slider.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if (e.StylusDevice != null || !slider.IsEnabled) return;
                slider.CaptureMouse();
                UpdateValueFromX(e.GetPosition(slider).X);
                e.Handled = true;
            };
            slider.PreviewMouseMove += (_, e) =>
            {
                if (e.StylusDevice != null || !slider.IsMouseCaptured) return;
                UpdateValueFromX(e.GetPosition(slider).X);
                e.Handled = true;
            };
            slider.PreviewMouseLeftButtonUp += (_, e) =>
            {
                if (e.StylusDevice != null || !slider.IsMouseCaptured) return;
                slider.ReleaseMouseCapture();
                e.Handled = true;
            };

            return slider;
        }

        #endregion
    }
}
