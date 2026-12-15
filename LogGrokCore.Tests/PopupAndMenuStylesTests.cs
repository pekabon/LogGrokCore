using System;
using System.IO;
using System.IO.Packaging;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Xaml;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Tests
{
    // The dictionary of the filter popup and the dictionary of the context menu
    // of a line must load as loose XAML and follow the design system.
    [TestClass]
    public class PopupAndMenuStylesTests
    {
        // A second Application in one process throws, so the tests create it once.
        private static Application _application;

        [TestMethod]
        public void FilterPopupAndContextMenuDictionariesLoadAsLooseXaml()
        {
            RunInStaThread(() =>
            {
                var popupDictionary = LoadDictionary("FilterPopup.xaml");
                Assert.IsInstanceOfType(popupDictionary["FilterPopup"], typeof(DataTemplate));
                var menuDictionary = LoadDictionary("LogViewContextMenu.xaml");
                Assert.IsTrue(menuDictionary.Contains("FilterContextMenuItem"));
                Assert.IsTrue(menuDictionary.Contains("LogViewContextMenu"));
            });
        }

        [TestMethod]
        public void FilterPopupRootBorderHasCornerRadiusOfEight()
        {
            // The test walks the object model of the loose XAML. A full instantiation
            // of the popup content would load Themes/generic.xaml of the application,
            // whose relative merge of another dictionary the test runner cannot resolve.
            using var stream = File.OpenRead(StylesFilePath("FilterPopup.xaml"));
            var reader = new XamlXmlReader(stream);
            while (reader.Read())
            {
                if (reader.NodeType == XamlNodeType.StartObject
                    && reader.Type.UnderlyingType == typeof(Border))
                {
                    AssertCornerRadiusOfEight(reader);
                    return;
                }
            }
            Assert.Fail("The popup has no root Border.");
        }

        private static void AssertCornerRadiusOfEight(XamlXmlReader reader)
        {
            while (reader.Read())
            {
                if (reader.NodeType == XamlNodeType.StartMember
                    && reader.Member?.Name == "CornerRadius")
                {
                    Assert.IsTrue(reader.Read());
                    Assert.AreEqual(XamlNodeType.Value, reader.NodeType);
                    Assert.AreEqual("8", reader.Value);
                    return;
                }
            }
            Assert.Fail("The root Border of the popup has no CornerRadius.");
        }

        [TestMethod]
        public void FilterContextMenuItemKeepsItsTriggers()
        {
            RunInStaThread(() =>
            {
                var dictionary = LoadDictionary("LogViewContextMenu.xaml");
                var style = (Style)dictionary["FilterContextMenuItem"];
                Assert.IsNotNull(style.BasedOn);
                Assert.AreEqual(2, style.Triggers.Count);
                Assert.IsTrue(style.Triggers.All(t => t is DataTrigger));
            });
        }

        private static void RunInStaThread(Action action)
        {
            Exception error = null;
            var thread = new Thread(() =>
            {
                try
                {
                    EnsureApplication();
                    EnsurePackUriSchemeIsRegistered();
                    EnsureXmlnsAssembliesAreLoaded();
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

        private static void EnsureApplication()
        {
            if (_application != null) return;
            // Another test class can own the Application of the AppDomain: reuse it.
            _application = Application.Current ?? new Application();
        }

        private static ResourceDictionary LoadDictionary(string fileName)
        {
            var xaml = File.ReadAllText(StylesFilePath(fileName));

            // A loose XAML file has no local assembly, so the namespaces of the
            // file content need the assembly name of the application.
            foreach (var clrNamespace in new[]
                     {
                         "LogGrokCore",
                         "LogGrokCore.Controls",
                         "LogGrokCore.Controls.FilterPopup",
                         "LogGrokCore.Controls.ListControls",
                         "LogGrokCore.Filter"
                     })
            {
                xaml = xaml.Replace(
                    $"clr-namespace:{clrNamespace}\"",
                    $"clr-namespace:{clrNamespace};assembly=LogGrokCore\"");
            }

            // The merged dictionaries resolve against the compiled dictionary:
            // the pack base URI gives the pack scheme that a merged dictionary needs.
            var context = new ParserContext
            {
                BaseUri = new Uri($"pack://application:,,,/LogGrokCore;component/Styles/{fileName}")
            };
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xaml));
            return (ResourceDictionary)System.Windows.Markup.XamlReader.Load(stream, context)!;
        }

        // The test reads a file of the repository tree: four levels up from the
        // test output folder, then LogGrokCore and Styles.
        private static string StylesFilePath(string fileName)
        {
            return Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "..",
                "LogGrokCore", "Styles", fileName));
        }

        // The Themes dictionary of App uses pack URIs. The pack scheme parser registers
        // itself on the first use of the packaging API. The test runner has no WPF application.
        private static void EnsurePackUriSchemeIsRegistered()
        {
            PackUriHelper.CreatePartUri(new Uri("/setup", UriKind.Relative));
        }

        // A loose XAML file resolves an xmlns URI only over the loaded assemblies.
        // The menu dictionary uses the converter of AvalonDock without a prefix and
        // the icons of MahApps through the xmlns URIs of their two assemblies.
        private static void EnsureXmlnsAssembliesAreLoaded()
        {
            Assembly.Load("AvalonDock");
            Assembly.Load("MahApps.Metro.IconPacks.Material");
        }
    }
}
