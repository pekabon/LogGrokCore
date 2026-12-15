using System;
using System.IO;
using System.IO.Packaging;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using LogGrokCore.Bootstrap;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Tests
{
    [TestClass]
    public class ControlStylesTests
    {
        // A second Application in one process throws, so the tests create it once.
        private static Application _application;

        private static readonly Type[] ImplicitStyleTypes =
        {
            typeof(Button), typeof(TextBox), typeof(CheckBox), typeof(RadioButton),
            typeof(ListBoxItem), typeof(ListViewItem), typeof(ScrollBar),
            typeof(ContextMenu), typeof(MenuItem)
        };

        private static readonly string[] NamedStyleKeys =
        {
            "Button.Accent", "Button.Outline", "Button.Secondary", "Button.Ghost",
            "Button.Icon", "Card", "SectionTitle", "CheckBox.Switch"
        };

        [TestMethod]
        public void ControlsDictionaryDefinesTheNineImplicitStylesAndTheEightNamedStyles()
        {
            Exception error = null;
            var thread = new Thread(() =>
            {
                try
                {
                    var dictionary = LoadControlsDictionary();
                    foreach (var type in ImplicitStyleTypes)
                    {
                        Assert.IsTrue(dictionary.Contains(type), $"The implicit style of {type.Name} is missing.");
                    }
                    foreach (var key in NamedStyleKeys)
                    {
                        Assert.IsTrue(dictionary.Contains(key), $"The named style '{key}' is missing.");
                    }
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

        [TestMethod]
        public void EachThemeEndsWithTheControlsDictionary()
        {
            foreach (var themeDefinition in App.Themes.Values)
            {
                var lastDictionaryUri = themeDefinition.DictionaryUris.Last();
                Assert.IsTrue(
                    lastDictionaryUri.OriginalString.EndsWith("/Styles/Controls.xaml", StringComparison.Ordinal),
                    $"The theme '{themeDefinition.Name}' does not end with the Controls.xaml dictionary.");
            }
        }

        [TestMethod]
        public void ButtonTextBoxListBoxItemAndTheAccentButtonHaveARadiusOfSix()
        {
            Exception error = null;
            var thread = new Thread(() =>
            {
                try
                {
                    var dictionary = LoadControlsDictionary();
                    AssertCornerRadiusIsSix((Style)dictionary[typeof(Button)], "Button");
                    AssertCornerRadiusIsSix((Style)dictionary[typeof(TextBox)], "TextBox");
                    AssertCornerRadiusIsSix((Style)dictionary[typeof(ListBoxItem)], "ListBoxItem");
                    AssertCornerRadiusIsSix((Style)dictionary["Button.Accent"], "Button.Accent");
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

        [TestMethod]
        public void TheButtonsTheTextBoxTheListBoxItemTheToolTipAndTheCardHaveTheMetricsOfTheStage()
        {
            Exception error = null;
            var thread = new Thread(() =>
            {
                try
                {
                    var dictionary = LoadControlsDictionary();

                    var buttonStyles = new[]
                    {
                        (Style)dictionary[typeof(Button)],
                        (Style)dictionary["Button.Accent"],
                        (Style)dictionary["Button.Outline"],
                        (Style)dictionary["Button.Secondary"],
                        (Style)dictionary["Button.Ghost"]
                    };
                    foreach (var style in buttonStyles)
                    {
                        AssertDoubleSetter(style, FrameworkElement.MinHeightProperty, 32.0, "a button of the stage");
                        AssertThicknessSetter(style, Control.PaddingProperty, new Thickness(14, 4, 14, 4), "a button of the stage");
                        AssertVerticalContentAlignmentIsCenter(style, "a button of the stage");
                    }

                    var textBox = (Style)dictionary[typeof(TextBox)];
                    AssertDoubleSetter(textBox, FrameworkElement.MinHeightProperty, 32.0, "TextBox");
                    AssertThicknessSetter(textBox, Control.PaddingProperty, new Thickness(10, 4, 10, 4), "TextBox");
                    AssertVerticalContentAlignmentIsCenter(textBox, "TextBox");

                    var iconButton = (Style)dictionary["Button.Icon"];
                    AssertDoubleSetter(iconButton, FrameworkElement.WidthProperty, 28.0, "Button.Icon");
                    AssertDoubleSetter(iconButton, FrameworkElement.HeightProperty, 28.0, "Button.Icon");
                    AssertDoubleSetter(iconButton, FrameworkElement.MinHeightProperty, 28.0, "Button.Icon");
                    AssertThicknessSetter(iconButton, Control.PaddingProperty, new Thickness(0), "Button.Icon");

                    var listBoxItem = (Style)dictionary[typeof(ListBoxItem)];
                    AssertThicknessSetter(listBoxItem, Control.PaddingProperty, new Thickness(10, 6, 10, 6), "ListBoxItem");

                    var card = (Style)dictionary["Card"];
                    AssertThicknessSetter(card, Border.PaddingProperty, new Thickness(16), "Card");
                    AssertCornerRadius(card, new CornerRadius(8), "Card");

                    var toolTip = (Style)dictionary[typeof(ToolTip)];
                    AssertDynamicResourceSetter(toolTip, Control.BackgroundProperty, "PopupBackground", "ToolTip");
                    AssertDynamicResourceSetter(toolTip, Control.BorderBrushProperty, "PopupBorder", "ToolTip");
                    AssertThicknessSetter(toolTip, Control.BorderThicknessProperty, new Thickness(1), "ToolTip");
                    AssertThicknessSetter(toolTip, Control.PaddingProperty, new Thickness(10, 6, 10, 6), "ToolTip");
                    AssertCornerRadius(toolTip, new CornerRadius(6), "ToolTip");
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

        [TestMethod]
        public void TheSwitchStyleHasATrackOfFortyByTwenty()
        {
            Exception error = null;
            var thread = new Thread(() =>
            {
                try
                {
                    var dictionary = LoadControlsDictionary();
                    var style = (Style)dictionary["CheckBox.Switch"];
                    var templateSetter = style.Setters
                        .OfType<Setter>()
                        .FirstOrDefault(setter => setter.Property == Control.TemplateProperty);
                    Assert.IsNotNull(templateSetter, "The switch style has no Template setter.");
                    var template = (ControlTemplate)templateSetter.Value!;
                    var track = FindTemplateElement(template.LoadContent(), "Track");
                    Assert.IsNotNull(track, "The switch style has no Track element.");
                    Assert.AreEqual(40.0, track.Width, "The width of the switch track is not 40.");
                    Assert.AreEqual(20.0, track.Height, "The height of the switch track is not 20.");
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

        private static FrameworkElement FindTemplateElement(DependencyObject parent, string name)
        {
            for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
            {
                var child = VisualTreeHelper.GetChild(parent, index);
                if (child is FrameworkElement element && element.Name == name) return element;
                var found = FindTemplateElement(child, name);
                if (found != null) return found;
            }

            return null;
        }

        private static void AssertCornerRadiusIsSix(Style style, string name)
        {
            AssertCornerRadius(style, new CornerRadius(6), name);
        }

        private static void AssertCornerRadius(Style style, CornerRadius radius, string name)
        {
            var radiusSetter = style.Setters
                .OfType<Setter>()
                .FirstOrDefault(setter => setter.Property.Name == "CornerRadius");
            Assert.IsNotNull(radiusSetter, $"The style '{name}' has no CornerRadius setter.");
            var value = radiusSetter.Value;
            Assert.IsNotNull(value, $"The style '{name}' has no CornerRadius value.");
            Assert.AreEqual(radius, (CornerRadius)value, $"The radius of '{name}' is not {radius}.");
        }

        private static void AssertDoubleSetter(Style style, DependencyProperty property, double value, string name)
        {
            var setter = style.Setters
                .OfType<Setter>()
                .FirstOrDefault(item => item.Property == property);
            Assert.IsNotNull(setter, $"The style '{name}' has no {property.Name} setter.");
            var storedValue = setter.Value;
            Assert.IsNotNull(storedValue, $"The style '{name}' has no {property.Name} value.");
            Assert.AreEqual(value, (double)storedValue, $"The {property.Name} of '{name}' is not {value}.");
        }

        private static void AssertThicknessSetter(Style style, DependencyProperty property, Thickness value, string name)
        {
            var setter = style.Setters
                .OfType<Setter>()
                .FirstOrDefault(item => item.Property == property);
            Assert.IsNotNull(setter, $"The style '{name}' has no {property.Name} setter.");
            var storedValue = setter.Value;
            Assert.IsNotNull(storedValue, $"The style '{name}' has no {property.Name} value.");
            Assert.AreEqual(value, (Thickness)storedValue, $"The {property.Name} of '{name}' is not {value}.");
        }

        private static void AssertVerticalContentAlignmentIsCenter(Style style, string name)
        {
            var setter = style.Setters
                .OfType<Setter>()
                .FirstOrDefault(item => item.Property == Control.VerticalContentAlignmentProperty);
            Assert.IsNotNull(setter, $"The style '{name}' has no VerticalContentAlignment setter.");
            var storedValue = setter.Value;
            Assert.IsNotNull(storedValue, $"The style '{name}' has no VerticalContentAlignment value.");
            Assert.AreEqual(VerticalAlignment.Center, (VerticalAlignment)storedValue, $"The content of '{name}' is not centered.");
        }

        private static void AssertDynamicResourceSetter(Style style, DependencyProperty property, string resourceKey, string name)
        {
            var setter = style.Setters
                .OfType<Setter>()
                .FirstOrDefault(item => item.Property == property);
            Assert.IsNotNull(setter, $"The style '{name}' has no {property.Name} setter.");
            var resource = setter.Value as DynamicResourceExtension;
            Assert.IsNotNull(resource, $"The {property.Name} of '{name}' is not a DynamicResource.");
            Assert.AreEqual(resourceKey, (string)resource.ResourceKey!, $"The {property.Name} of '{name}' has not the key '{resourceKey}'.");
        }

        private static void EnsureApplication()
        {
            if (Application.Current != null) return;
            _application = new Application();
        }

        private static ResourceDictionary LoadControlsDictionary()
        {
            EnsureApplication();
            EnsurePackUriSchemeIsRegistered();

            // The test reads the dictionary from the repository tree:
            // four levels up from the test output folder, then LogGrokCore and Styles.
            var path = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "..",
                "LogGrokCore", "Styles", "Controls.xaml"));
            var xaml = File.ReadAllText(path);

            // The merged dictionaries resolve against the compiled template:
            // the pack base URI gives the pack scheme that a merged dictionary needs.
            var context = new ParserContext
            {
                BaseUri = new Uri("pack://application:,,,/LogGrokCore;component/Styles/Controls.xaml")
            };
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xaml));
            return (ResourceDictionary)XamlReader.Load(stream, context)!;
        }

        // The Themes dictionary of App uses pack URIs. The pack scheme parser registers
        // itself on the first use of the packaging API. The test runner has no WPF application.
        private static void EnsurePackUriSchemeIsRegistered()
        {
            PackUriHelper.CreatePartUri(new Uri("/setup", UriKind.Relative));
        }
    }
}
