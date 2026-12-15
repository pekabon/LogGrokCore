using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Packaging;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using LogGrokCore.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Tests
{
    [TestClass]
    public class SettingsTemplateTests
    {
        // A second Application in one process throws, so the tests create it once.
        private static Application _application;

        // The settings of the template test: the view model of the settings reads this file.
        private const string SettingsYamlForTemplate =
            @"Settings:
  ColorSettings:
    Rules:
      - RegexString: '^ERROR'
        ForegroundColor: Red
        BackgroundColor: White
        DarkForegroundColor: OrangeRed
        DarkBackgroundColor: DarkRed
      - RegexString: WARNING
        ForegroundColor: Yellow
        BackgroundColor: Black
        DarkForegroundColor: Gold
        DarkBackgroundColor: ''
  ViewSettings:
    Theme: Light
  CorrelationSettings:
    Enabled: true
    RulesFolder: rules
  LogFormats:
    - Regex: RuleRegex
";

        [TestMethod]
        public void SettingsViewTemplateLoadsWithNoBindingErrors()
        {
            RunWithSettingsFile(() => RunInStaThread(() =>
            {
                EnsureApplication();
                EnsurePackUriSchemeIsRegistered();
                var template = LoadSettingsViewTemplate();
                var viewModel = new SettingsViewModel();

                // The pane applies the template to a content presenter, so the
                // test does the same: only this path activates the bindings.
                var presenter = new ContentPresenter
                {
                    Content = viewModel,
                    ContentTemplate = template
                };
                var errors = ApplyTemplateWithBindingErrorCapture(presenter);

                CollectionAssert.AreEqual(
                    Array.Empty<string>(),
                    errors,
                    "The template of the settings view has binding errors.");
            }));
        }

        [TestMethod]
        public void ThemeRowTemplateRootHasABackgroundAndTakesAHit()
        {
            RunWithSettingsFile(() => RunInStaThread(() =>
            {
                EnsureApplication();
                EnsurePackUriSchemeIsRegistered();
                var template = LoadSettingsViewTemplate();
                var viewModel = new SettingsViewModel();
                var presenter = new ContentPresenter
                {
                    Content = viewModel,
                    ContentTemplate = template
                };
                presenter.ApplyTemplate();
                // The page lives in one ScrollViewer: layout is not possible on a
                // disconnected tree, so the test applies the templates of the created
                // controls itself, like the layout of a window does at runtime.
                ApplyTemplatesRecursively(presenter);
                var themesList = FindDescendant<ListBox>(
                    presenter, list => ReferenceEquals(list.ItemsSource, viewModel.Themes));
                Assert.IsNotNull(themesList, "The template has no list of the themes.");

                // The container of a theme row outside a list: the test applies the
                // template of the row directly and checks the root of that template.
                var item = new ListBoxItem
                {
                    Style = themesList.ItemContainerStyle,
                    Content = "Light",
                    DataContext = "Light",
                    IsSelected = true
                };
                var errors = ApplyTemplateWithBindingErrorCapture(item);
                CollectionAssert.AreEqual(
                    Array.Empty<string>(),
                    errors,
                    "The template of a theme row has binding errors.");

                var root = VisualTreeHelper.GetChild(item, 0);
                Assert.IsInstanceOfType(root, typeof(Border), "The root of a theme row template must be a border.");
                Assert.IsNotNull(
                    ((Border)root).Background,
                    "The root of a theme row must have a background, so a click on any point of the card hits the row.");

                var radioButton = FindDescendant<RadioButton>(item, radio => true);
                Assert.IsNotNull(radioButton, "The template of a theme row has no radio button.");
                Assert.IsFalse(
                    radioButton.IsHitTestVisible,
                    "The radio button must not take the click: the row takes it.");
                Assert.IsTrue(
                    radioButton.IsChecked == true,
                    "The radio button must show the selected state of the row.");
            }));
        }

        // Applies the template and captures the WPF binding errors of that application.
        private static string[] ApplyTemplateWithBindingErrorCapture(FrameworkElement element)
        {
            var listener = new BindingErrorListener();
            var source = PresentationTraceSources.DataBindingSource;
            var previousLevel = source.Switch.Level;
            source.Listeners.Add(listener);
            source.Switch.Level = SourceLevels.Warning;
            try
            {
                element.ApplyTemplate();
            }
            finally
            {
                source.Listeners.Remove(listener);
                source.Switch.Level = previousLevel;
            }
            return listener.Errors.ToArray();
        }

        private static void RunWithSettingsFile(Action testBody)
        {
            // The view model reads the settings file, so the test writes one
            // and restores the previous state after the test.
            var settingsFileExisted = File.Exists(ApplicationSettings.SettingsFileName);
            var savedFileBytes = settingsFileExisted
                ? File.ReadAllBytes(ApplicationSettings.SettingsFileName)
                : null;
            try
            {
                File.WriteAllText(ApplicationSettings.SettingsFileName, SettingsYamlForTemplate);
                testBody();
            }
            finally
            {
                if (savedFileBytes != null)
                {
                    File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
                }
                else
                {
                    File.Delete(ApplicationSettings.SettingsFileName);
                }
                ResetSettingsInstance();
            }
        }

        private static void RunInStaThread(Action action)
        {
            Exception error = null;
            var thread = new Thread(() =>
            {
                try
                {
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

        private static T FindDescendant<T>(DependencyObject parent, Func<T, bool> predicate)
            where T : class
        {
            var count = VisualTreeHelper.GetChildrenCount(parent);
            for (var i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T typed && predicate(typed)) return typed;
                var result = FindDescendant(child, predicate);
                if (result != null) return result;
            }

            return null;
        }

        // Applies the template of each created control and descends into the children
        // that the template creates. A window applies these templates during layout.
        private static void ApplyTemplatesRecursively(DependencyObject parent)
        {
            var count = VisualTreeHelper.GetChildrenCount(parent);
            for (var i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is FrameworkElement element)
                {
                    element.ApplyTemplate();
                    ApplyTemplatesRecursively(element);
                }
            }
        }

        private static DataTemplate LoadSettingsViewTemplate()
        {
            // The test reads the template from the repository tree:
            // four levels up from the test output folder, then LogGrokCore and Styles.
            var path = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "..",
                "LogGrokCore", "Styles", "SettingsViewTemplate.xaml"));
            var xaml = File.ReadAllText(path);

            // A loose XAML file has no local assembly, so the namespaces of the
            // file content need the assembly name of the application.
            xaml = xaml.Replace(
                "clr-namespace:LogGrokCore.Settings\"",
                "clr-namespace:LogGrokCore.Settings;assembly=LogGrokCore\"");

            // The merged dictionaries resolve against the compiled template:
            // the pack base URI gives the pack scheme that a merged dictionary needs.
            var context = new ParserContext
            {
                BaseUri = new Uri("pack://application:,,,/LogGrokCore;component/Styles/SettingsViewTemplate.xaml")
            };
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xaml));
            var dictionary = (ResourceDictionary)System.Windows.Markup.XamlReader.Load(stream, context)!;

            // A loose dictionary keys a DataType template with a DataTemplateKey,
            // so the lookup goes over the values and matches the data type.
            return dictionary.Values
                .OfType<DataTemplate>()
                .First(t => Equals(t.DataType, typeof(SettingsViewModel)));
        }

        // The Themes dictionary of App uses pack URIs. The pack scheme parser registers
        // itself on the first use of the packaging API. The test runner has no WPF application.
        private static void EnsurePackUriSchemeIsRegistered()
        {
            PackUriHelper.CreatePartUri(new Uri("/setup", UriKind.Relative));
        }

        private static void ResetSettingsInstance()
        {
            var instanceField = typeof(ApplicationSettings).GetField(
                "instance",
                BindingFlags.NonPublic | BindingFlags.Static);
            instanceField!.SetValue(null, null);
        }

        // A trace listener that collects the messages of the WPF binding trace.
        private sealed class BindingErrorListener : TraceListener
        {
            public List<string> Errors { get; } = new List<string>();

            public override void Write(string message)
            {
            }

            public override void WriteLine(string message)
            {
                Errors.Add(message);
            }
        }
    }
}
