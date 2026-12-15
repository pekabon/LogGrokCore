using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;

namespace LogGrokCore.Colors
{
    public class ColorSettings
    {
        public static readonly DependencyProperty ColorSettingsProperty = DependencyProperty.RegisterAttached(
            "ColorSettings",
            typeof(ColorSettings),
            typeof(ColorSettings),
            new FrameworkPropertyMetadata(default(ColorSettings), FrameworkPropertyMetadataOptions.Inherits));

        public static void SetColorSettings(DependencyObject element, ColorSettings value)
        {
            element.SetValue(ColorSettingsProperty, value);
        }

        public static ColorSettings? GetColorSettings(DependencyObject element)
        {
            return element.GetValue(ColorSettingsProperty) as ColorSettings;
        }

        public class ColorRule
        {
            public ColorRule(Regex regex, Brush? foreground, Brush? background)
            {
                Regex = regex;
                Foreground = foreground;
                Background = background;
            }

            public Brush? Foreground { get; }
            public Brush? Background { get; }
            public Regex Regex { get; }

            public bool IsMatch(string text)
            {
                return Regex.IsMatch(text);
            }
        }

        public IReadOnlyList<ColorRule> Rules { get; private set; }

        private const string LightThemeName = "Light";
        private const string DarkThemeName = "Dark";

        private static readonly ConcurrentDictionary<string, Brush?> CachedBruches = new();
        private static readonly ConcurrentDictionary<string, Regex> CachedRegexes = new();

        private readonly Configuration.ColorSettings _colorSettingsConfiguration;

        public ColorSettings(Configuration.ColorSettings colorSettingsConfiguration)
            : this(colorSettingsConfiguration, GetResolvedThemeName(), GetListBackground())
        {
        }

        // The application resolves the theme at startup. The test host has no Application:
        // the App type initializer cannot run there, and the default theme name applies.
        internal static string GetResolvedThemeName()
        {
            return Application.Current is null ? LightThemeName : Bootstrap.App.ResolvedTheme.Name;
        }

        // The list background is the ThemeBackground brush of the theme behind the log list.
        // The MahApps theme brushes use plain string keys. The test host has no Application:
        // the tests pass the color of the brush.
        internal static Color GetListBackground()
        {
            return Application.Current?.TryFindResource("MahApps.Brushes.ThemeBackground") is SolidColorBrush brush
                ? brush.Color
                : System.Windows.Media.Colors.White;
        }

        // The tests resolve against an explicit theme name and list background. The application uses the resolved theme.
        internal ColorSettings(Configuration.ColorSettings colorSettingsConfiguration, string themeName, Color listBackground)
        {
            _colorSettingsConfiguration = colorSettingsConfiguration;
            Rules = BuildRules(themeName, listBackground);
        }

        // A theme change rebuilds the rules under the new theme. The captured configuration stays.
        internal void ReResolve(string themeName)
        {
            Rules = BuildRules(themeName, GetListBackground());
        }

        private IReadOnlyList<ColorRule> BuildRules(string themeName, Color listBackground)
        {
            Brush? CreateBrush(string colorString)
            {
                if (string.IsNullOrEmpty(colorString)) return null;
                var color = (Color)ColorConverter.ConvertFromString(colorString);
                var brush = new SolidColorBrush(color);

                brush.Freeze();
                return brush;
            }

            // The theme name in the key keeps the brushes of the themes apart.
            Brush? CreateThemeBrush(string theme, string colorString)
            {
                return CachedBruches.GetOrAdd(theme + "|" + colorString, _ => CreateBrush(colorString));
            }

            var isDarkTheme = string.Equals(themeName, DarkThemeName, StringComparison.OrdinalIgnoreCase);

            ColorRule Convert(Configuration.ColorRule rule)
            {
                var foregroundColor = isDarkTheme && !string.IsNullOrEmpty(rule.DarkForegroundColor)
                    ? rule.DarkForegroundColor
                    : rule.ForegroundColor;
                var backgroundColor = isDarkTheme && !string.IsNullOrEmpty(rule.DarkBackgroundColor)
                    ? rule.DarkBackgroundColor
                    : rule.BackgroundColor;

                // Under the dark theme a rule without a dark foreground gets a readable color.
                // A rule with a dark foreground keeps it. An unknown theme keeps the base colors.
                if (isDarkTheme && string.IsNullOrEmpty(rule.DarkForegroundColor))
                {
                    if (!string.IsNullOrEmpty(foregroundColor))
                    {
                        var background = string.IsNullOrEmpty(backgroundColor)
                            ? listBackground
                            : (Color)ColorConverter.ConvertFromString(backgroundColor);
                        var foreground = (Color)ColorConverter.ConvertFromString(foregroundColor);
                        foregroundColor = ColorContrast.AdjustForeground(foreground, background).ToString();
                    }
                    else if (!string.IsNullOrEmpty(backgroundColor)
                             && ColorContrast.ContrastRatio(
                                 System.Windows.Media.Colors.Black,
                                 (Color)ColorConverter.ConvertFromString(backgroundColor)) >= 4.5)
                    {
                        foregroundColor = System.Windows.Media.Colors.Black.ToString();
                    }
                }

                return new ColorRule(
                    CachedRegexes.GetOrAdd(rule.RegexString, s => new Regex(s, RegexOptions.Compiled)),
                    CreateThemeBrush(themeName, foregroundColor),
                    CreateThemeBrush(themeName, backgroundColor));
            }

            // The compilation of the matchers skips the rules with Enabled false:
            // a disabled rule keeps its colors in the file but does not color lines.
            return _colorSettingsConfiguration.Rules.Where(rule => rule.Enabled).Select(Convert).ToList();
        }

        // Raised once per NotifyThemeRulesChanged call. Open documents re-resolve their rules on it.
        public static event EventHandler? ThemeRulesChanged;

        public static void NotifyThemeRulesChanged()
        {
            ThemeRulesChanged?.Invoke(typeof(ColorSettings), EventArgs.Empty);
        }
    }
}