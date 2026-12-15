using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;
using System.Windows;
using DryIoc;
using LogGrokCore.Data;
using LogGrokCore.Diagnostics;
using LogGrokCore.MarkedLines;
using LogGrokCore.Search;
using Splat.DryIoc;

namespace LogGrokCore.Bootstrap
{
    public partial class App
    {
        private readonly Container _container;
        public App()
        {
#if DEBUG
            CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
#endif
            TracesLogger.Initialize();
            ExceptionsLogger.Initialize();
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            _container = new Container();
            LoggerRegistrationHelper.Register(_container);

            Trace.TraceInformation($"Git info: {ThisAssembly.Git.Branch}:{ThisAssembly.Git.Commit}");

            _container.UseDryIocDependencyResolver();
            RegisterDependencies(_container);
            Trace.TraceInformation("Initialization complete.");
            
            InitializeComponent();
        }

        private const int SW_RESTORE = 9;

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        public void OnNextInstanceStared(IEnumerable<string> commandLine)
        {
            ProcessCommandLine(commandLine);

            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (MainWindow == null) return;
                if (MainWindow.WindowState == WindowState.Minimized)
                {
                    var hwnd = new WindowInteropHelper(MainWindow).Handle;
                    if (hwnd != IntPtr.Zero)
                    {
                        ShowWindow(hwnd, SW_RESTORE);
                    }
                    else
                    {
                        MainWindow.WindowState = WindowState.Normal;
                    }
                }

                MainWindow.Activate();
                MainWindow.Focus();
            }));
        }

        private const string DefaultThemeName = "Light";

        // The control styles of the application. Each theme merges them as its last dictionary.
        private static readonly Uri ControlsDictionaryUri =
            new("pack://application:,,,/LogGrokCore;component/Styles/Controls.xaml");

        // A theme name maps to its dictionaries. A new theme adds one line here and one palette dictionary.
        internal static readonly Dictionary<string, ThemeDefinition> Themes =
            new(StringComparer.OrdinalIgnoreCase)
            {
                [DefaultThemeName] = new ThemeDefinition(
                    DefaultThemeName,
                    new Uri("pack://application:,,,/MahApps.Metro;component/styles/themes/light.blue.xaml"),
                    new Uri("pack://application:,,,/LogGrokCore;component/Styles/Palette.Light.xaml"),
                    new[] { ControlsDictionaryUri }),
                ["Dark"] = new ThemeDefinition(
                    "Dark",
                    new Uri("pack://application:,,,/MahApps.Metro;component/styles/themes/dark.blue.xaml"),
                    new Uri("pack://application:,,,/LogGrokCore;component/Styles/Palette.Dark.xaml"),
                    new[] { ControlsDictionaryUri })
            };

        // The theme that OnStartup resolved. MainWindow reads it while it builds its content.
        internal static ThemeDefinition ResolvedTheme { get; private set; } = Themes[DefaultThemeName];

        // The dictionaries that the last ApplyTheme call merged. The next call removes them again.
        private static readonly List<ResourceDictionary> MergedThemeDictionaries = new();

        // Re-runnable: it removes the dictionaries of the previous theme before it merges the new ones.
        internal static void ApplyTheme(string? theme)
        {
            if (!Themes.TryGetValue(theme?.Trim() ?? string.Empty, out var themeDefinition))
            {
                Trace.TraceWarning($"Unknown theme '{theme}'. The {DefaultThemeName} theme is used.");
                themeDefinition = Themes[DefaultThemeName];
            }

            var mergedDictionaries = Current.Resources.MergedDictionaries;
            foreach (var previousDictionary in MergedThemeDictionaries)
            {
                mergedDictionaries.Remove(previousDictionary);
            }

            MergedThemeDictionaries.Clear();
            foreach (var dictionaryUri in themeDefinition.DictionaryUris)
            {
                var themeDictionary = new ResourceDictionary { Source = dictionaryUri };
                mergedDictionaries.Add(themeDictionary);
                MergedThemeDictionaries.Add(themeDictionary);
            }

            ResolvedTheme = themeDefinition;

            // Open documents re-resolve their color rules against the new theme.
            Colors.ColorSettings.NotifyThemeRulesChanged();
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            ApplyTheme(ApplicationSettings.Instance().ViewSettings.Theme);

            var mainWindow = _container.Resolve<MainWindow>();
            mainWindow.Show();
            
            ProcessCommandLine(e.Args.Where(item => item != null));
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _container.Resolve<SearchAutocompleteCache>().Save();
            _container.Dispose();
        }

        private void RegisterDependencies(IRegistrator container)
        {
            container.RegisterDelegate(ApplicationSettings.Instance);
            container.Register<MainWindowViewModel>(Reuse.Singleton);
            container.Register<SearchAutocompleteCache>(Reuse.Singleton); 
            container.Register<MarkedLinesViewModel>();
            container.Register<MainWindow>();
        }

        private void ProcessCommandLine(IEnumerable<string> commandLine)
        {            
            var mainVm = _container.Resolve<MainWindowViewModel>();
            foreach (var item in commandLine)
            {
                Dispatcher.BeginInvoke(new Action(() => { mainVm.AddDocument(item); }));
            }
        }
    }

    // The dictionaries of one theme. AdditionalDictionaryUris holds the control styles
    // and the AvalonDock theme dictionaries.
    internal sealed record ThemeDefinition(
        string Name,
        Uri MahAppsThemeDictionaryUri,
        Uri PaletteDictionaryUri,
        IReadOnlyList<Uri> AdditionalDictionaryUris)
    {
        public IEnumerable<Uri> DictionaryUris
        {
            get
            {
                yield return MahAppsThemeDictionaryUri;
                yield return PaletteDictionaryUri;
                foreach (var additionalDictionaryUri in AdditionalDictionaryUris)
                    yield return additionalDictionaryUri;
            }
        }
    }
}
