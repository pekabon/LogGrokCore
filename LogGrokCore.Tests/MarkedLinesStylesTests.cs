using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Packaging;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Tests
{
    // The two style files of the pane "Marked lines": the template of the pane
    // and the style of the pin control.
    [TestClass]
    public class MarkedLinesStylesTests
    {
        private const string MarkedLinesViewTemplate = "MarkedLinesViewTemplate.xaml";
        private const string PinCheckboxStyle = "PinCheckboxStyle.xaml";

        [TestMethod]
        public void MarkedLinesViewTemplateLoadsWithoutALiteralColor()
        {
            var source = ReadStyle(MarkedLinesViewTemplate);
            AssertHasNoLiteralColor(source);

            LoadOnStaThread(AddAssemblyName(source), MarkedLinesViewTemplate);
        }

        [TestMethod]
        public void PinCheckboxStyleLoadsWithoutALiteralColor()
        {
            var source = ReadStyle(PinCheckboxStyle);
            AssertHasNoLiteralColor(source);

            LoadOnStaThread(AddAssemblyName(source), PinCheckboxStyle);
        }

        // A literal color is a hex value, or the name of a color in an attribute.
        // "Transparent" hides a brush: it is not a color of the palette.
        private static void AssertHasNoLiteralColor(string xaml)
        {
            var literals = new List<string>();
            foreach (Match match in Regex.Matches(xaml, @"#[0-9A-Fa-f]{6,8}"))
            {
                literals.Add(match.Value);
            }

            foreach (Match match in Regex.Matches(xaml, @"=""([A-Za-z]+)"""))
            {
                var value = match.Groups[1].Value;
                if (value != "Transparent" && IsColorName(value))
                {
                    literals.Add(match.Value);
                }
            }

            Assert.AreEqual(0, literals.Count, "Literal colors: " + string.Join(", ", literals));
        }

        // The converter of WPF accepts the name of a color and rejects each other word.
        private static bool IsColorName(string value)
        {
            try
            {
                return ColorConverter.ConvertFromString(value) is Color;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        // WPF loads XAML on an STA thread. The test runner has none, and a second
        // Application in one process throws, so the test creates no application.
        private static void LoadOnStaThread(string xaml, string fileName)
        {
            Exception error = null;
            var thread = new Thread(() =>
            {
                try
                {
                    // The Themes dictionary of App uses pack URIs. The pack scheme
                    // parser registers itself on the first use of the packaging API.
                    PackUriHelper.CreatePartUri(new Uri("/setup", UriKind.Relative));

                    // The merged dictionaries resolve against the compiled file:
                    // the pack base URI gives the pack scheme that a merged dictionary needs.
                    var context = new ParserContext
                    {
                        BaseUri = new Uri($"pack://application:,,,/LogGrokCore;component/Styles/{fileName}")
                    };
                    using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xaml));
                    XamlReader.Load(stream, context);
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

        // The test reads the dictionary from the repository tree: four levels up
        // from the test output folder, then LogGrokCore and Styles.
        private static string ReadStyle(string fileName)
        {
            var path = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "..",
                "LogGrokCore", "Styles", fileName));
            return File.ReadAllText(path);
        }

        // A loose XAML file has no local assembly, so each namespace of the file
        // content needs the assembly name of the application.
        private static string AddAssemblyName(string xaml)
        {
            return Regex.Replace(
                xaml,
                @"clr-namespace:(LogGrokCore[\w.]*)""",
                "clr-namespace:$1;assembly=LogGrokCore\"");
        }
    }
}
