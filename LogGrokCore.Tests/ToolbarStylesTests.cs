using System;
using System.IO;
using System.IO.Packaging;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Tests
{
    [TestClass]
    public class ToolbarStylesTests
    {
        private const string ToggleButtonStyleFileName = "ToggleButtonStyle.xaml";
        private const string DocumentSearchTemplateFileName = "DocumentSearchTemplate.xaml";

        // A literal color is a hex value, or the name of a color of WPF in an attribute
        // or in a setter of a brush or a color property. Transparent is not a color:
        // a theme does not change it.
        private static readonly Regex HexColor = new Regex("#[0-9A-Fa-f]{3,8}");
        private static readonly Regex BrushAttribute = new Regex(@"\b(?<property>\w+)=""(?<value>[A-Za-z]+)""");
        private static readonly Regex BrushSetter = new Regex(@"Property=""(?<property>\w+)""\s+Value=""(?<value>[A-Za-z]+)""");

        [TestMethod]
        public void ToggleButtonStyleDictionaryLoadsAsLooseXaml()
        {
            var dictionary = RunInSta(() => LoadDictionary(ToggleButtonStyleFileName));

            Assert.IsTrue(dictionary.Contains("SearchOptionToggleButtonStyle"));
        }

        [TestMethod]
        public void DocumentSearchTemplateDictionaryLoadsAsLooseXaml()
        {
            var dictionary = RunInSta(() => LoadDictionary(DocumentSearchTemplateFileName));

            Assert.IsTrue(dictionary.Contains("SearchParametersTemplate"));
        }

        [TestMethod]
        public void ToggleTemplateRootBorderHasCornerRadiusSix()
        {
            var radius = RunInSta(() =>
            {
                var style = (Style)LoadDictionary(ToggleButtonStyleFileName)["SearchOptionToggleButtonStyle"];
                var template = (ControlTemplate)style.Setters
                    .OfType<Setter>()
                    .First(setter => setter.Property == Control.TemplateProperty)
                    .Value;

                // The border belongs to the thread that loaded it, so the test reads
                // the value on the same thread.
                return ((Border)template.LoadContent()).CornerRadius;
            });

            Assert.AreEqual(new CornerRadius(6), radius);
        }

        [TestMethod]
        public void SearchTextBoxStyleHasCornerRadiusSix()
        {
            var radius = RunInSta(() =>
            {
                var template = (DataTemplate)LoadDictionary(DocumentSearchTemplateFileName)["SearchParametersTemplate"];
                var textBox = ((Grid)template.LoadContent()).Children.OfType<TextBox>().Single();
                // MahApps.Metro has no reference in the test project, so the test
                // names the attached property of the corner radius.
                var setter = textBox.Style.Setters
                    .OfType<Setter>()
                    .First(setter => setter.Property?.OwnerType?.FullName == "MahApps.Metro.Controls.ControlsHelper" &&
                        setter.Property.Name == "CornerRadius");
                return (CornerRadius)setter.Value;
            });

            Assert.AreEqual(new CornerRadius(6), radius);
        }

        [TestMethod]
        public void ToolbarDictionariesHaveNoLiteralColor()
        {
            var fileNames = new[] { ToggleButtonStyleFileName, DocumentSearchTemplateFileName };
            foreach (var fileName in fileNames)
            {
                Assert.IsFalse(HasLiteralColor(ReadXaml(fileName)), fileName);
            }
        }

        // WPF needs a single-threaded apartment thread, and the test runner has none.
        // The test creates no Application: a second one in one process throws.
        private static T RunInSta<T>(Func<T> action)
        {
            Exception error = null;
            var result = default(T);
            var thread = new Thread(() =>
            {
                try
                {
                    result = action();
                }
                catch (Exception exception)
                {
                    error = exception;
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            if (error != null) ExceptionDispatchInfo.Capture(error).Throw();
            return result;
        }

        private static ResourceDictionary LoadDictionary(string fileName)
        {
            var xaml = ReadXaml(fileName);

            // A loose XAML file has no local assembly, so the namespaces of the file
            // content need the assembly name of the application.
            xaml = Regex.Replace(xaml, @"clr-namespace:(LogGrokCore[A-Za-z.]*)""",
                "clr-namespace:$1;assembly=LogGrokCore\"");

            // The merged dictionaries resolve against the compiled dictionary: the pack
            // base URI gives the pack scheme that a merged dictionary needs.
            EnsurePackUriSchemeIsRegistered();

            // A type without a prefix takes its namespace from the declarations of the
            // loaded assemblies. The converter of the search template is in AvalonDock,
            // so the test loads that assembly first.
            Assembly.Load("AvalonDock");
            var context = new ParserContext
            {
                BaseUri = new Uri($"pack://application:,,,/LogGrokCore;component/Styles/{fileName}")
            };
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xaml));
            return (ResourceDictionary)XamlReader.Load(stream, context)!;
        }

        private static string ReadXaml(string fileName)
        {
            // The test reads the dictionary from the repository tree: four levels up
            // from the test output folder, then LogGrokCore and Styles.
            var path = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "..",
                "LogGrokCore", "Styles", fileName));
            return File.ReadAllText(path);
        }

        // The pack scheme parser registers itself on the first use of the packaging API.
        private static void EnsurePackUriSchemeIsRegistered()
        {
            PackUriHelper.CreatePartUri(new Uri("/setup", UriKind.Relative));
        }

        private static bool HasLiteralColor(string xaml)
        {
            // The name is complete: Colors alone is the namespace LogGrokCore.Colors here.
            var colorNames = typeof(System.Windows.Media.Colors).GetProperties(BindingFlags.Public | BindingFlags.Static)
                .Select(property => property.Name)
                .Where(name => name != nameof(System.Windows.Media.Colors.Transparent))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var candidates = BrushAttribute.Matches(xaml).Cast<Match>()
                .Concat(BrushSetter.Matches(xaml).Cast<Match>());
            return HexColor.IsMatch(xaml) || candidates.Any(match =>
                IsColorProperty(match.Groups["property"].Value) && colorNames.Contains(match.Groups["value"].Value));
        }

        private static bool IsColorProperty(string name) =>
            name == "Background" || name == "Foreground" || name == "Fill" || name == "Stroke" ||
            name.EndsWith("Brush", StringComparison.Ordinal) || name.EndsWith("Color", StringComparison.Ordinal);
    }
}
