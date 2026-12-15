using System;
using System.IO.Packaging;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LogGrokCore.Colors;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Tests
{
    // The tokens of the palettes and the border of the dark pane styles.
    [TestClass]
    public class PaletteTests
    {
        // The keys of the surfaces, the borders, the secondary text, the selection, and the levels.
        private static readonly string[] TokenKeys =
        {
            "CardBackground", "CardBorder", "ControlBorder", "ControlHoverBackground",
            "ControlPressedBackground", "TextSecondary", "Divider", "ListSelection",
            "LevelCritical", "LevelHigh", "LevelMedium", "LevelLow", "LevelInformational"
        };

        private const string DarkPaletteFile = "Palette.Dark.xaml";

        private const string LightPaletteFile = "Palette.Light.xaml";

        private const double MinimumBorderContrast = 2.2;

        [TestMethod]
        public void DarkPaletteDefinesTheTokensWithABrushThatIsNotTransparent()
        {
            RunInSta(() => AssertTokensAreDefined(LoadDictionary(DarkPaletteFile)));
        }

        [TestMethod]
        public void LightPaletteDefinesTheTokensWithABrushThatIsNotTransparent()
        {
            RunInSta(() => AssertTokensAreDefined(LoadDictionary(LightPaletteFile)));
        }

        [TestMethod]
        public void DarkBorderBrushesHaveTheMinimumContrastOnTheDarkSurfaces()
        {
            RunInSta(() =>
            {
                var palette = LoadDictionary(DarkPaletteFile);
                string[] surfaceKeys = { "CardBackground", "PopupBackground" };
                string[] borderKeys = { "PopupBorder", "CardBorder", "ControlBorder", "MahApps.Brushes.Highlight" };
                foreach (var surfaceKey in surfaceKeys)
                {
                    var surface = ColorOf(palette, surfaceKey);
                    foreach (var borderKey in borderKeys)
                    {
                        var contrast = ColorContrast.ContrastRatio(ColorOf(palette, borderKey), surface);
                        Assert.IsTrue(contrast >= MinimumBorderContrast,
                            $"{borderKey} on {surfaceKey} has a contrast of {contrast:F2}.");
                    }
                }

                // WindowBorder and Divider frame the window background, not the cards.
                var windowSurface = ColorOf(palette, "MahApps.Brushes.WindowTitle");
                string[] windowBorderKeys = { "WindowBorder", "Divider" };
                foreach (var borderKey in windowBorderKeys)
                {
                    var contrast = ColorContrast.ContrastRatio(ColorOf(palette, borderKey), windowSurface);
                    Assert.IsTrue(contrast >= MinimumBorderContrast,
                        $"{borderKey} on the window background has a contrast of {contrast:F2}.");
                }
            });
        }

        [TestMethod]
        public void DarkPaneControlStylesHaveABorderOfOneDeviceIndependentUnit()
        {
            RunInSta(() =>
            {
                var dictionary = LoadDictionary("AvalonDockDark.xaml");
                string[] styleKeys =
                {
                    "AvalonDockDark_DocumentPaneControlStyle", "AvalonDockDark_AnchorablePaneControlStyle"
                };
                foreach (var styleKey in styleKeys)
                {
                    var style = dictionary[styleKey] as Style;
                    Assert.IsNotNull(style, $"{styleKey} is not a style.");
                    var setter = style.Setters.OfType<Setter>()
                        .FirstOrDefault(s => s.Property == Border.BorderThicknessProperty);
                    Assert.IsNotNull(setter, $"{styleKey} has no setter of BorderThickness.");
                    Assert.IsInstanceOfType(setter.Value, typeof(Thickness), styleKey);
                    Assert.AreEqual(new Thickness(1), setter.Value, styleKey);
                }
            });
        }

        // The dictionaries of WPF load on a single-threaded apartment thread. The test
        // runner has no such thread: each test creates one and reports the error that it gets.
        private static void RunInSta(Action action)
        {
            Exception error = null;
            var thread = new Thread(() =>
            {
                try
                {
                    EnsurePackUriSchemeIsRegistered();
                    action();
                }
                catch (Exception exception)
                {
                    error = exception;
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();

            Assert.IsNull(error, error?.ToString());
        }

        // The application loads its dictionaries from the compiled resources: the test does the same.
        private static ResourceDictionary LoadDictionary(string fileName)
        {
            return new ResourceDictionary
            {
                Source = new Uri($"pack://application:,,,/LogGrokCore;component/Styles/{fileName}", UriKind.Absolute)
            };
        }

        private static void AssertTokensAreDefined(ResourceDictionary palette)
        {
            foreach (var key in TokenKeys)
            {
                Assert.IsTrue(palette.Contains(key), $"The palette does not define {key}.");
                var brush = palette[key] as SolidColorBrush;
                Assert.IsNotNull(brush, $"{key} is not a solid color brush.");
                Assert.IsTrue(brush.Color.A > 0 && brush.Opacity > 0, $"{key} is transparent.");
            }
        }

        private static Color ColorOf(ResourceDictionary palette, string key)
        {
            return ((SolidColorBrush)palette[key]).Color;
        }

        // The static constructor of Application registers the pack scheme of WebRequest. The test
        // runner has no Application object, and a second Application in one process throws: the test
        // runs the static constructor and no constructor of the object.
        private static void EnsurePackUriSchemeIsRegistered()
        {
            PackUriHelper.CreatePartUri(new Uri("/setup", UriKind.Relative));
            RuntimeHelpers.RunClassConstructor(typeof(Application).TypeHandle);
        }
    }
}
