using System;
using System.Windows.Media;
using LogGrokCore.Colors;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WpfColors = System.Windows.Media.Colors;

namespace LogGrokCore.Tests
{
    [TestClass]
    public class ColorSettingsTests
    {
        private const string BaseForegroundColor = "Red";
        private const string DarkForegroundColor = "#FFFF6B6B";
        private const string BaseBackgroundColor = "#FFCD5C5C";
        private const string DarkBackgroundColor = "#FF5A2B2B";

        // The dark list background is the ThemeBackground of the MahApps dark theme.
        private static readonly Color DarkListBackground = ParseColor("#FF252525");

        [TestMethod]
        public void DarkVariantsApplyUnderDarkTheme()
        {
            var settings = new ColorSettings(CreateConfiguration(), "Dark", DarkListBackground);

            Assert.AreEqual(ParseColor(DarkForegroundColor), ForegroundColorOf(settings));
            Assert.AreEqual(ParseColor(DarkBackgroundColor), BackgroundColorOf(settings));
        }

        [TestMethod]
        public void BaseColorsApplyUnderLightTheme()
        {
            var settings = new ColorSettings(CreateConfiguration(), "Light", DarkListBackground);

            Assert.AreEqual(ParseColor(BaseForegroundColor), ForegroundColorOf(settings));
            Assert.AreEqual(ParseColor(BaseBackgroundColor), BackgroundColorOf(settings));
        }

        [TestMethod]
        public void BaseColorsApplyUnderUnknownTheme()
        {
            var settings = new ColorSettings(CreateConfiguration(), "SomeFutureTheme", DarkListBackground);

            Assert.AreEqual(ParseColor(BaseForegroundColor), ForegroundColorOf(settings));
            Assert.AreEqual(ParseColor(BaseBackgroundColor), BackgroundColorOf(settings));
        }

        [TestMethod]
        public void EmptyDarkVariantsGetAdjustedColorsUnderDarkTheme()
        {
            var configuration = CreateConfiguration();
            configuration.Rules[0].DarkForegroundColor = string.Empty;
            configuration.Rules[0].DarkBackgroundColor = string.Empty;

            var settings = new ColorSettings(configuration, "Dark", DarkListBackground);

            var foreground = ForegroundColorOf(settings);
            Assert.AreEqual(ParseColor(BaseBackgroundColor), BackgroundColorOf(settings));
            Assert.AreNotEqual(ParseColor(BaseForegroundColor), foreground);
            Assert.IsTrue(ColorContrast.ContrastRatio(foreground, ParseColor(BaseBackgroundColor))
                          > ColorContrast.ContrastRatio(ParseColor(BaseForegroundColor), ParseColor(BaseBackgroundColor)));
        }

        [TestMethod]
        public void ForegroundWithoutDarkVariantIsAdjustedAgainstListBackgroundUnderDarkTheme()
        {
            var configuration = CreateConfiguration();
            configuration.Rules[0].ForegroundColor = "DarkRed";
            configuration.Rules[0].DarkForegroundColor = string.Empty;
            configuration.Rules[0].BackgroundColor = string.Empty;
            configuration.Rules[0].DarkBackgroundColor = string.Empty;

            var settings = new ColorSettings(configuration, "Dark", DarkListBackground);

            var foreground = ForegroundColorOf(settings);
            Assert.AreNotEqual(WpfColors.DarkRed, foreground);
            Assert.IsTrue(ColorContrast.ContrastRatio(foreground, DarkListBackground) >= 4.5);
        }

        [TestMethod]
        public void LightBackgroundWithoutForegroundGetsBlackUnderDarkTheme()
        {
            var configuration = CreateConfiguration();
            configuration.Rules[0].ForegroundColor = string.Empty;
            configuration.Rules[0].DarkForegroundColor = string.Empty;
            configuration.Rules[0].BackgroundColor = "#FFEEEEEE";
            configuration.Rules[0].DarkBackgroundColor = string.Empty;

            var settings = new ColorSettings(configuration, "Dark", DarkListBackground);

            Assert.AreEqual(WpfColors.Black, ForegroundColorOf(settings));
            Assert.AreEqual(ParseColor("#FFEEEEEE"), BackgroundColorOf(settings));
        }

        [TestMethod]
        public void BrushCacheDoesNotCollideBetweenThemes()
        {
            var configuration = CreateConfiguration();
            var lightSettings = new ColorSettings(configuration, "Light", DarkListBackground);
            var darkSettings = new ColorSettings(configuration, "Dark", DarkListBackground);

            var lightBrush = AsSolidColorBrush(lightSettings.Rules[0].Foreground);
            var darkBrush = AsSolidColorBrush(darkSettings.Rules[0].Foreground);

            Assert.AreNotSame(lightBrush, darkBrush);
            Assert.AreEqual(ParseColor(BaseForegroundColor), lightBrush.Color);
            Assert.AreEqual(ParseColor(DarkForegroundColor), darkBrush.Color);
        }

        [TestMethod]
        public void ReResolveSwitchesRuleBrushesToNewTheme()
        {
            var settings = new ColorSettings(CreateConfiguration(), "Light", DarkListBackground);

            settings.ReResolve("Dark");

            Assert.AreEqual(ParseColor(DarkForegroundColor), ForegroundColorOf(settings));
            Assert.AreEqual(ParseColor(DarkBackgroundColor), BackgroundColorOf(settings));
        }

        [TestMethod]
        public void NotifyThemeRulesChangedFiresEventOncePerCall()
        {
            var callCount = 0;
            EventHandler handler = (_, _) => callCount++;
            ColorSettings.ThemeRulesChanged += handler;
            try
            {
                ColorSettings.NotifyThemeRulesChanged();
                ColorSettings.NotifyThemeRulesChanged();

                Assert.AreEqual(2, callCount);
            }
            finally
            {
                ColorSettings.ThemeRulesChanged -= handler;
            }
        }

        [TestMethod]
        public void UnsubscribedSubscriberReceivesNoLaterEvents()
        {
            var callCount = 0;
            EventHandler handler = (_, _) => callCount++;
            ColorSettings.ThemeRulesChanged += handler;
            ColorSettings.ThemeRulesChanged -= handler;

            ColorSettings.NotifyThemeRulesChanged();

            Assert.AreEqual(0, callCount);
        }

        [TestMethod]
        public void LuminanceOfBlackIsZeroAndOfWhiteIsOne()
        {
            Assert.AreEqual(0.0, ColorContrast.RelativeLuminance(WpfColors.Black), 0.0001);
            Assert.AreEqual(1.0, ColorContrast.RelativeLuminance(WpfColors.White), 0.0001);
        }

        [TestMethod]
        public void ContrastOfBlackAndWhiteIsAbout21()
        {
            Assert.AreEqual(21.0, ColorContrast.ContrastRatio(WpfColors.Black, WpfColors.White), 0.1);
        }

        [TestMethod]
        public void AdjustForegroundKeepsAColorWithSufficientContrast()
        {
            var adjusted = ColorContrast.AdjustForeground(WpfColors.White, WpfColors.Black);

            Assert.AreEqual(WpfColors.White, adjusted);
        }

        [TestMethod]
        public void AdjustForegroundKeepsHueOfDarkRedAndReachesSufficientContrast()
        {
            var adjusted = ColorContrast.AdjustForeground(WpfColors.DarkRed, DarkListBackground);

            Assert.IsTrue(ColorContrast.ContrastRatio(adjusted, DarkListBackground) >= 4.5);
            Assert.AreEqual(HueOf(WpfColors.DarkRed), HueOf(adjusted), 0.005);
        }

        [TestMethod]
        public void AdjustForegroundKeepsHueOfChocolateAndReachesSufficientContrast()
        {
            var adjusted = ColorContrast.AdjustForeground(WpfColors.Chocolate, DarkListBackground);

            Assert.IsTrue(ColorContrast.ContrastRatio(adjusted, DarkListBackground) >= 4.5);
            Assert.AreEqual(HueOf(WpfColors.Chocolate), HueOf(adjusted), 0.005);
        }

        private static LogGrokCore.Colors.Configuration.ColorSettings CreateConfiguration()
        {
            return new LogGrokCore.Colors.Configuration.ColorSettings
            {
                Rules = new[]
                {
                    new LogGrokCore.Colors.Configuration.ColorRule
                    {
                        RegexString = "error",
                        ForegroundColor = BaseForegroundColor,
                        DarkForegroundColor = DarkForegroundColor,
                        BackgroundColor = BaseBackgroundColor,
                        DarkBackgroundColor = DarkBackgroundColor
                    }
                }
            };
        }

        private static Color ParseColor(string colorString)
        {
            return (Color)ColorConverter.ConvertFromString(colorString);
        }

        private static Color ForegroundColorOf(ColorSettings settings)
        {
            return AsSolidColorBrush(settings.Rules[0].Foreground).Color;
        }

        private static Color BackgroundColorOf(ColorSettings settings)
        {
            return AsSolidColorBrush(settings.Rules[0].Background).Color;
        }

        private static SolidColorBrush AsSolidColorBrush(Brush brush)
        {
            Assert.IsInstanceOfType(brush, typeof(SolidColorBrush));
            return (SolidColorBrush)brush;
        }

        // The hue of the color in HSL, in the range [0, 1).
        private static double HueOf(Color color)
        {
            double r = color.R / 255.0;
            double g = color.G / 255.0;
            double b = color.B / 255.0;
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            if (max == min) return 0.0;
            var delta = max - min;
            double hue;
            if (max == r) hue = (g - b) / delta + (g < b ? 6 : 0);
            else if (max == g) hue = (b - r) / delta + 2;
            else hue = (r - g) / delta + 4;
            return hue / 6.0;
        }
    }
}
