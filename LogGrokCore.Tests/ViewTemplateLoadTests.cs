using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.IO;
using System.IO.Packaging;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using LogGrokCore.Alerts;
using LogGrokCore.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Tests
{
    [TestClass]
    public class ViewTemplateLoadTests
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
  ViewSettings:
    Theme: Light
  CorrelationSettings:
    Enabled: true
    RulesFolder: rules
  LogFormats:
    - Regex: RuleRegex
";

        [TestMethod]
        public void AlertsViewTemplateLoadsWithAnEmptyAlertsViewModel()
        {
            Exception error = null;
            var thread = new Thread(() =>
            {
                try
                {
                    EnsureApplication();
                    var template = LoadTemplate(
                        "AlertsViewTemplate.xaml", "LogGrokCore.Alerts", typeof(AlertsViewModel));
                    var viewModel = new AlertsViewModel(new ObservableCollection<DocumentViewModel>());

                    // The pane applies the template to a content presenter, so the
                    // test does the same: only this path activates the bindings.
                    var presenter = new ContentPresenter
                    {
                        Content = viewModel,
                        ContentTemplate = template
                    };
                    presenter.ApplyTemplate();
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
        public void SettingsViewTemplateLoadsWithASettingsViewModel()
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
                Exception error = null;
                var thread = new Thread(() =>
                {
                    try
                    {
                        EnsureApplication();
                        EnsurePackUriSchemeIsRegistered();
                        var template = LoadTemplate(
                            "SettingsViewTemplate.xaml", "LogGrokCore.Settings", typeof(SettingsViewModel));
                        var viewModel = new SettingsViewModel();

                        // The pane applies the template to a content presenter, so the
                        // test does the same: only this path activates the bindings.
                        var presenter = new ContentPresenter
                        {
                            Content = viewModel,
                            ContentTemplate = template
                        };
                        presenter.ApplyTemplate();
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

        private static void EnsureApplication()
        {
            if (_application != null) return;
            // Another test class can own the Application of the AppDomain: reuse it.
            _application = Application.Current ?? new Application();
        }

        private static DataTemplate LoadTemplate(string fileName, string clrNamespace, Type dataType)
        {
            // The test reads the template from the repository tree:
            // four levels up from the test output folder, then LogGrokCore and Styles.
            var path = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "..",
                "LogGrokCore", "Styles", fileName));
            var xaml = File.ReadAllText(path);

            // A loose XAML file has no local assembly, so the namespaces of the
            // file content need the assembly name of the application.
            xaml = xaml.Replace(
                $"clr-namespace:{clrNamespace}\"",
                $"clr-namespace:{clrNamespace};assembly=LogGrokCore\"");

            // The merged dictionaries resolve against the compiled template:
            // the pack base URI gives the pack scheme that a merged dictionary needs.
            var context = new ParserContext
            {
                BaseUri = new Uri($"pack://application:,,,/LogGrokCore;component/Styles/{fileName}")
            };
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xaml));
            var dictionary = (ResourceDictionary)System.Windows.Markup.XamlReader.Load(stream, context)!;

            // A loose dictionary keys a DataType template with a DataTemplateKey,
            // so the lookup goes over the values and matches the data type.
            return dictionary.Values
                .OfType<DataTemplate>()
                .First(t => Equals(t.DataType, dataType));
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
    }
}
