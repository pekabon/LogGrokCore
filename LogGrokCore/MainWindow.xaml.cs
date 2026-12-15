using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Shell;
using AvalonDock.Layout;
using AvalonDock.Layout.Serialization;
using AvalonDock.Themes;
using LogGrokCore.Alerts;
using LogGrokCore.AvalonDockExtensions;
using LogGrokCore.Bootstrap;
using LogGrokCore.Settings;

namespace LogGrokCore
{
    public static class Constants
    {
        public const string MarkedLinesContentId = "###MarkedLinesContentId";

        public const string DefaultAvalonDockLayout =
            @"<?xml version=""1.0"" encoding=""utf-8""?>
                <LayoutRoot>
                    <RootPanel Orientation=""Horizontal"">
                    <LayoutDocumentPane />
                    <LayoutAnchorablePane DockWidth=""300"" DocMinWidth=""300"">
                    <LayoutAnchorable 
                        AutoHideMinWidth=""100"" 
                        AutoHideMinHeight=""100"" 
                        Title=""Marked lines"" 
                        ContentId=""###MarkedLinesContentId"" 
                        CanClose=""False"" 
                        CanHide=""False""/>
                    <LayoutAnchorable 
                        AutoHideMinWidth=""100"" 
                        AutoHideMinHeight=""100"" 
                        Title=""Alerts"" 
                        IsSelected=""True"" 
                        ContentId=""###AlertsContentId"" 
                        CanClose=""False"" 
                        CanHide=""False""/>
                    </LayoutAnchorablePane>
                    </RootPanel>
                    <TopSide />
                    <RightSide />
                    <LeftSide />
                    <BottomSide />
                    <FloatingWindows />
                    <Hidden />
        </LayoutRoot>";
    }

    public partial class MainWindow
    {
        private const string LightThemeName = "Light";

        private const string DarkThemeName = "Dark";

        private const string DarkDocumentPaneControlStyleKey = "AvalonDockDark_DocumentPaneControlStyle";

        private const string DarkAnchorablePaneControlStyleKey = "AvalonDockDark_AnchorablePaneControlStyle";

        private static readonly Uri LightAvalonDockThemeUri =
            new("pack://application:,,,/AvalonDock.Themes.Metro;component/Theme.xaml", UriKind.Absolute);

        private static readonly Uri DarkAvalonDockThemeUri =
            new("pack://application:,,,/LogGrokCore;component/Styles/AvalonDockDark.xaml", UriKind.Absolute);

        private readonly bool _isWindows11;
        private HwndSource? _hwndSource;
        private readonly Theme _lightDockTheme;
        private readonly MainWindowViewModel _mainWindowViewModel;
        private readonly SettingsViewModel _settingsViewModel;
        private SettingsWindow? _settingsWindow;

        public MainWindow(MainWindowViewModel mainWindowViewModel)
        {
            var operatingSystem = Environment.OSVersion;
            if (operatingSystem.Version.Build >= 22000) // windows 11 heuristic
            {
                _isWindows11 = true;
                Trace.TraceInformation("Windows 11 detected");
                WindowChrome.SetWindowChrome(this, new WindowChrome() { CaptionHeight = 0 });
                WindowStyle = WindowStyle.None;
            }
            
            DataContext = mainWindowViewModel;
            Closing += SaveLayout;
            Loaded += LoadLayout;
            mainWindowViewModel.DocumentOpenFailed += OnDocumentOpenFailed;
            Closed += (_, _) => mainWindowViewModel.DocumentOpenFailed -= OnDocumentOpenFailed;

            _mainWindowViewModel = mainWindowViewModel;
            _mainWindowViewModel.ShowSettingsRequested += OnShowSettingsRequested;
            _settingsViewModel = mainWindowViewModel.SettingsViewModel;
            _settingsViewModel.ThemeChangeRequested += OnThemeChangeRequested;

            var isDarkTheme = IsDarkTheme();
            ApplyAvalonDockThemeResources(isDarkTheme);

            InitializeComponent();

            _lightDockTheme = DockingManager.Theme;
            ApplyDockPaneControlStyles(isDarkTheme);
            if (isDarkTheme)
            {
                DockingManager.Theme = (Theme)FindResource("AvalonDockDarkTheme");
            }
        }

        private static bool IsDarkTheme()
        {
            return string.Equals(App.ResolvedTheme.Name, DarkThemeName, StringComparison.OrdinalIgnoreCase);
        }

        private void ApplyTheme(string themeName)
        {
            App.ApplyTheme(themeName);
            var isDarkTheme = IsDarkTheme();
            ApplyAvalonDockThemeResources(isDarkTheme);
            DockingManager.Theme = isDarkTheme ? (Theme)FindResource("AvalonDockDarkTheme") : _lightDockTheme;
            ApplyDockPaneControlStyles(isDarkTheme);
            ApplicationSettings.Instance().PersistTheme(themeName);
        }

        private void OnShowSettingsRequested(object? sender, EventArgs e)
        {
            ShowSettings();
        }

        private void OnThemeChangeRequested(string themeName)
        {
            ApplyTheme(themeName);
        }

        private void ShowSettings()
        {
            if (_settingsWindow != null)
            {
                _settingsWindow.Activate();
                return;
            }

            var settingsWindow = new SettingsWindow(_settingsViewModel);
            _settingsWindow = settingsWindow;
            settingsWindow.Owner = this;
            settingsWindow.Closed += OnSettingsWindowClosed;
            settingsWindow.Show();
        }

        private void OnSettingsWindowClosed(object? sender, EventArgs e)
        {
            var settingsWindow = (SettingsWindow)sender!;
            settingsWindow.Closed -= OnSettingsWindowClosed;
            _settingsWindow = null;
        }

        // The Metro DockingManager style embeds tab strip styles with a light selected-tab indicator.
        // Dark replaces them with the styles of AvalonDockDark.xaml. Clearing the values restores
        // the styles of the active DockingManager theme.
        private void ApplyDockPaneControlStyles(bool isDarkTheme)
        {
            if (isDarkTheme)
            {
                if (Application.Current?.TryFindResource(DarkDocumentPaneControlStyleKey) is Style documentPaneControlStyle)
                {
                    DockingManager.DocumentPaneControlStyle = documentPaneControlStyle;
                }

                if (Application.Current?.TryFindResource(DarkAnchorablePaneControlStyleKey) is Style anchorablePaneControlStyle)
                {
                    DockingManager.AnchorablePaneControlStyle = anchorablePaneControlStyle;
                }

                return;
            }

            DockingManager.ClearValue(AvalonDock.DockingManager.DocumentPaneControlStyleProperty);
            DockingManager.ClearValue(AvalonDock.DockingManager.AnchorablePaneControlStyleProperty);
        }

        private static void ApplyAvalonDockThemeResources(bool isDarkTheme)
        {
            var application = Application.Current;
            if (application == null)
            {
                return;
            }

            var mergedDictionaries = application.Resources.MergedDictionaries;
            var activeUri = isDarkTheme ? DarkAvalonDockThemeUri : LightAvalonDockThemeUri;

            for (var i = mergedDictionaries.Count - 1; i >= 0; i--)
            {
                var source = mergedDictionaries[i].Source;
                if (source != null && (source.Equals(LightAvalonDockThemeUri) || source.Equals(DarkAvalonDockThemeUri)))
                {
                    mergedDictionaries.RemoveAt(i);
                }
            }

            mergedDictionaries.Add(new ResourceDictionary { Source = activeUri });
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            if (_isWindows11)
            {
                // Add the hook before base.OnSourceInitialized so it intercepts saved placement restoration.
                var hwnd = new WindowInteropHelper(this).Handle;
                _hwndSource = HwndSource.FromHwnd(hwnd);
                _hwndSource?.AddHook(WndProc);
            }

            base.OnSourceInitialized(e);

            // MahApps has applied the saved placement inside the base call: validate it against the live monitors.
            ValidateRestoredBounds();

            if (_isWindows11 && _hwndSource != null)
            {
                // The hook that was added last runs first: this hook runs before the WPF WindowChromeWorker hook.
                _hwndSource.AddHook(WndProcNcCalcSize);
                WindowWorkArea.ApplyMaximizedBounds(_hwndSource.Handle);
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            _mainWindowViewModel.ShowSettingsRequested -= OnShowSettingsRequested;
            _settingsViewModel.ThemeChangeRequested -= OnThemeChangeRequested;

            if (_hwndSource is { IsDisposed: false })
            {
                _hwndSource.RemoveHook(WndProcNcCalcSize);
                _hwndSource.RemoveHook(WndProc);
            }

            _hwndSource = null;
            base.OnClosed(e);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WindowWorkArea.WmGetMinMaxInfo &&
                WindowWorkArea.HandleGetMinMaxInfo(hwnd, lParam, MinWidth, MinHeight))
            {
                handled = true;
            }

            return IntPtr.Zero;
        }

        private IntPtr WndProcNcCalcSize(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WindowWorkArea.WmNcCalcSize &&
                wParam != IntPtr.Zero)
            {
                // Never set handled: the WPF WindowChromeWorker hook must run after this one.
                WindowWorkArea.ClampMaximizedClientArea(hwnd, lParam);
            }

            return IntPtr.Zero;
        }

        private void LoadLayout(object sender, RoutedEventArgs e)
        {
            var settingsFileName = GetSettingsFileName();
            var contentProvider = (IContentProvider) DataContext;
            var layoutSerializer = new XmlLayoutSerializer(DockingManager);

            layoutSerializer.LayoutSerializationCallback += (_, args) =>
            {
                if (args.Model is LayoutDocument)
                {
                    args.Cancel = true;
                    return;
                }

                var content = contentProvider.GetContent(args.Model.ContentId);
                if (content != null)
                {
                    args.Content = new ContentControl { Content = content };
                }
            };

            try
            {
                using var reader =
                    File.Exists(settingsFileName)
                        ? new StreamReader(settingsFileName)
                        : new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(Constants.DefaultAvalonDockLayout)));
                layoutSerializer.Deserialize(reader);
            }
            catch (Exception exception)
            {
                // A corrupt or unreadable layout file must not crash the application start.
                Trace.TraceError($"Cannot load layout from {settingsFileName}: {exception.Message}. The default layout is used.");
                using var defaultReader = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(Constants.DefaultAvalonDockLayout)));
                layoutSerializer.Deserialize(defaultReader);
            }
            // A layout that a user saved before the alerts pane existed has no such anchorable.
            EnsureAlertsAnchorable(contentProvider);

            // The application starts on the pane of the alerts, also when a saved layout selects another pane.
            var alertsAnchorable = DockingManager.Layout.Descendents().OfType<LayoutAnchorable>()
                .FirstOrDefault(a => a.ContentId == AlertsViewModel.ContentId);
            if (alertsAnchorable != null)
            {
                alertsAnchorable.IsSelected = true;
            }

            ValidateFloatingWindowBounds();

            foreach (var layoutAnchorable in DockingManager.Layout.Children
                .OfType<LayoutAnchorable>()
                .Where(l => l.IsHidden).ToList())
            {
                layoutAnchorable.Show();
            }
        }

        // When the loaded layout has no anchorable for the alerts, create it and dock it
        // into the pane of the marked lines or into the first pane of the layout.
        private void EnsureAlertsAnchorable(IContentProvider contentProvider)
        {
            var layout = DockingManager.Layout;
            if (layout.Descendents().OfType<LayoutAnchorable>()
                .Any(a => a.ContentId == AlertsViewModel.ContentId)) return;

            var pane = layout.Descendents().OfType<LayoutAnchorablePane>()
                .FirstOrDefault(p => p.Children.Any(c => c.ContentId == Constants.MarkedLinesContentId))
                ?? layout.Descendents().OfType<LayoutAnchorablePane>().FirstOrDefault();
            if (pane == null) return;

            var content = contentProvider.GetContent(AlertsViewModel.ContentId);
            var anchorable = new LayoutAnchorable
            {
                Title = "Alerts",
                ContentId = AlertsViewModel.ContentId,
                CanClose = false,
                CanHide = false,
                Content = content != null ? new ContentControl { Content = content } : null
            };
            pane.Children.Add(anchorable);
        }

        private void ValidateFloatingWindowBounds()
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            var dpi = GetDpiForWindow(hwnd);
            var dpiScale = dpi > 0 ? dpi / DefaultDpi : 1.0;

            foreach (var floatingWindow in DockingManager.Layout.FloatingWindows)
            {
                // The floating bounds are stored on the contents of the window, not on the window.
                var contents = floatingWindow.Descendents().OfType<LayoutContent>().ToList();
                var boundsOwner = contents.FirstOrDefault();
                if (boundsOwner == null)
                {
                    continue;
                }

                var bounds = MoveToPrimaryMonitor(boundsOwner.FloatingLeft, boundsOwner.FloatingTop,
                    boundsOwner.FloatingWidth, boundsOwner.FloatingHeight, hwnd, dpiScale);

                // One floating window has one rect: update all its contents together.
                foreach (var content in contents)
                {
                    (content.FloatingLeft, content.FloatingTop, content.FloatingWidth, content.FloatingHeight) = bounds;
                }
            }
        }

        private (double Left, double Top, double Width, double Height) MoveToPrimaryMonitor(
            double left, double top, double width, double height, IntPtr hwnd, double dpiScale)
        {
            var boundsRect = new RECT
            {
                Left = (int)Math.Round(left * dpiScale),
                Top = (int)Math.Round(top * dpiScale),
                Right = (int)Math.Round((left + width) * dpiScale),
                Bottom = (int)Math.Round((top + height) * dpiScale)
            };

            // Keep the floating window when its rect intersects a live monitor.
            if (MonitorFromRect(ref boundsRect, MonitorDefaultToNull) != IntPtr.Zero)
            {
                return (left, top, width, height);
            }

            // The saved monitor is gone: put the window on the primary monitor work area.
            var monitorInfo = new MONITORINFO
            {
                cbSize = Marshal.SizeOf<MONITORINFO>()
            };

            var primaryMonitor = MonitorFromWindow(hwnd, MonitorDefaultToPrimary);
            if (primaryMonitor == IntPtr.Zero || !GetMonitorInfoW(primaryMonitor, ref monitorInfo))
            {
                return (left, top, width, height);
            }

            var workArea = monitorInfo.rcWork;
            var workWidth = workArea.Right - workArea.Left;
            var workHeight = workArea.Bottom - workArea.Top;
            if (workWidth <= 0 || workHeight <= 0)
            {
                return (left, top, width, height);
            }

            // The floating bounds are DIPs: put the window into the work area in DIPs.
            left = workArea.Left / dpiScale;
            top = workArea.Top / dpiScale;

            // Keep the saved size, clamped to the work area.
            width = Math.Clamp(width, 1, workWidth / dpiScale);
            height = Math.Clamp(height, 1, workHeight / dpiScale);
            return (left, top, width, height);
        }

        private void OnDocumentOpenFailed(object? sender, string fileName)
        {
            MessageBox.Show(this, $"Cannot open file {fileName}.", "LogGrokCore",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }

        private void SaveLayout(object? sender, CancelEventArgs e)
        {
            var fileName = GetSettingsFileName();
            var serializer = new XmlLayoutSerializer(DockingManager);
            var tempFileName = fileName + ".tmp";

            try
            {
                using (var writer = new StreamWriter(tempFileName))
                {
                    serializer.Serialize(writer);
                }

                // The move replaces the target atomically: a failed save keeps the previous layout.
                File.Move(tempFileName, fileName, true);
            }
            catch (Exception exception)
            {
                Trace.TraceError($"Cannot save layout to {fileName}: {exception.Message}");

                // Never leave a partial temporary file behind.
                try
                {
                    File.Delete(tempFileName);
                }
                catch
                {
                    // The next save overwrites the leftover temporary file.
                }
            }
        }
        private static string GetSettingsFileName()
        {
            return HomeDirectoryPathProvider.GetDataFileFullPath("layout.settings");
        }

        private void ValidateRestoredBounds()
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var windowRect))
            {
                return;
            }

            var wasMaximized = WindowState == WindowState.Maximized;

            // Keep the saved placement when the restored rect intersects a live monitor.
            if (MonitorFromRect(ref windowRect, MonitorDefaultToNull) != IntPtr.Zero)
            {
                return;
            }

            // The saved monitor is gone: put the window on the primary monitor work area.
            var monitorInfo = new MONITORINFO
            {
                cbSize = Marshal.SizeOf<MONITORINFO>()
            };

            var primaryMonitor = MonitorFromWindow(hwnd, MonitorDefaultToPrimary);
            if (primaryMonitor == IntPtr.Zero || !GetMonitorInfoW(primaryMonitor, ref monitorInfo))
            {
                return;
            }

            var workArea = monitorInfo.rcWork;
            var workWidth = workArea.Right - workArea.Left;
            var workHeight = workArea.Bottom - workArea.Top;
            if (workWidth <= 0 || workHeight <= 0)
            {
                return;
            }

            if (wasMaximized)
            {
                // Restore to normal first so the maximized rect follows the valid bounds.
                WindowState = WindowState.Normal;
                if (!GetWindowRect(hwnd, out windowRect))
                {
                    return;
                }
            }

            var dpi = GetDpiForWindow(hwnd);
            var dpiScale = dpi > 0 ? dpi / DefaultDpi : 1.0;

            // Keep the saved size, clamped to the work area.
            var widthPx = Math.Clamp(windowRect.Right - windowRect.Left, 1, workWidth);
            var heightPx = Math.Clamp(windowRect.Bottom - windowRect.Top, 1, workHeight);

            Left = workArea.Left / dpiScale;
            Top = workArea.Top / dpiScale;
            Width = widthPx / dpiScale;
            Height = heightPx / dpiScale;

            // Apply the maximized state only after the normal bounds sit on a valid monitor.
            if (wasMaximized)
            {
                WindowState = WindowState.Maximized;
            }
        }

        private const uint MonitorDefaultToNull = 0x00000000;
        private const uint MonitorDefaultToPrimary = 0x00000001;
        private const double DefaultDpi = 96.0;

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        [DllImport("user32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr MonitorFromRect(ref RECT lprc, uint dwFlags);

        [DllImport("user32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);

        [DllImport("user32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetWindowRect(IntPtr hwnd, out RECT lpRect);

        [DllImport("user32.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint GetDpiForWindow(IntPtr hwnd);
    }
}