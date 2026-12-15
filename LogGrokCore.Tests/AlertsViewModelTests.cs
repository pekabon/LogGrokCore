using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.IO.Packaging;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using LogGrokCore.Alerts;
using LogGrokCore.Colors;
using LogGrokCore.Controls;
using LogGrokCore.Correlator;
using LogGrokCore.Correlator.Engine;
using LogGrokCore.Data;
using LogGrokCore.Data.Index;
using LogGrokCore.MarkedLines;
using LogGrokCore.Search;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Tests
{
    [TestClass]
    public class AlertsViewModelTests
    {
        private const string LogFormatRegex = @"^(?'time'\d\d:\d\d:\d\d\.\d\d\d)\t(?'level'\w+)\t(?'text'[^\r\n]*)";

        private const string AlertRulesYaml = @"
title: Rule A
id: a-rule
detection:
  selection_a:
    text|contains: A
  condition: selection_a
---
title: Rule B
id: b-rule
detection:
  selection_b:
    text|contains: B
  condition: selection_b
---
title: Rule C
id: c-rule
detection:
  selection_c:
    text|contains: C
  condition: selection_c
---
title: A then B
id: ab-order
correlation:
  type: temporal_ordered
  rules:
    - a-rule
    - b-rule
  timespan: 10s
  x-reset-rules:
    - c-rule
";

        private const string BaseRulesOnlyYaml = @"
title: Rule A
id: a-rule
detection:
  selection_a:
    text|contains: A
  condition: selection_a
---
title: Rule B
id: b-rule
detection:
  selection_b:
    text|contains: B
  condition: selection_b
";

        private const string FillerRulesYaml = @"
title: Filler Rule
id: filler-rule
detection:
  keywords:
    - filler
  condition: keywords
---
title: Filler Count
id: filler-count
correlation:
  type: event_count
  rules: [filler-rule]
  condition: gt 1000000
";

        private readonly List<DocumentViewModel> _documents = new();
        private readonly List<IDisposable> _disposables = new();
        private readonly List<string> _tempFiles = new();
        private readonly List<string> _tempFolders = new();

        [TestCleanup]
        public void Cleanup()
        {
            foreach (var document in _documents)
                document.Dispose();
            foreach (var disposable in _disposables)
                disposable.Dispose();
            foreach (var fileName in _tempFiles)
                DeleteIfExists(fileName);
            foreach (var folder in _tempFolders)
            {
                try
                {
                    Directory.Delete(folder, true);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                }
            }

            ResetInstance();
        }

        [TestMethod]
        public void AlertEventsAreEmptyBeforeTheFirstExpansionAndLoadOnIt()
        {
            var document = CreateLoadedDocumentViewModel(
                new[] { "10:00:00.000\tINFO\tA", "10:00:01.000\tINFO\tB" });
            var ticks = new DateTime(1, 1, 1, 10, 0, 0, 0).Ticks;
            var alertViewModel = new AlertViewModel(
                document,
                new Alert("ab-order", "A then B", "high", "group-one", new[] { 0, 1 }, ticks, ticks));

            Assert.AreEqual(0, alertViewModel.Events.Count);
            Assert.IsFalse(alertViewModel.IsExpanded);

            alertViewModel.ToggleCommand.Execute(null);

            Assert.IsTrue(alertViewModel.IsExpanded);
            Assert.AreEqual(2, alertViewModel.Events.Count);
            Assert.AreEqual(0, alertViewModel.Events[0].LineNumber);
            Assert.AreEqual("10:00:00.000\tINFO\tA", alertViewModel.Events[0].Text);
            Assert.AreEqual(1, alertViewModel.Events[1].LineNumber);
            Assert.AreEqual("10:00:01.000\tINFO\tB", alertViewModel.Events[1].Text);
            Assert.AreEqual(0, alertViewModel.HiddenEventCount);
        }

        [TestMethod]
        public void AnAlertWith250LinesLoads200RowsAndReports50HiddenEvents()
        {
            var document = CreateLoadedDocumentViewModel(CreateFillerLines(250));
            var ticks = new DateTime(1, 1, 1, 10, 0, 0, 0).Ticks;
            var lineNumbers = Enumerable.Range(0, 250).ToArray();
            var alertViewModel = new AlertViewModel(
                document,
                new Alert("filler-count", "Filler Count", "medium", "group", lineNumbers, ticks, ticks));

            alertViewModel.ToggleCommand.Execute(null);

            Assert.AreEqual(250, alertViewModel.Count);
            Assert.AreEqual(200, alertViewModel.Events.Count);
            Assert.AreEqual(50, alertViewModel.HiddenEventCount);
        }

        [TestMethod]
        public void ActivateCommandNavigatesToTheLineOfTheRowOrToTheFirstLine()
        {
            var document = CreateLoadedDocumentViewModel(
                new[] { "10:00:00.000\tINFO\tA", "10:00:01.000\tINFO\tB" });
            var ticks = new DateTime(1, 1, 1, 10, 0, 0, 0).Ticks;
            var alertViewModel = new AlertViewModel(
                document,
                new Alert("ab-order", "A then B", "high", "group-one", new[] { 0, 1 }, ticks, ticks));
            var navigations = new List<(DocumentViewModel Document, int LineNumber)>();
            alertViewModel.NavigationRequested += (navigated, lineNumber) =>
                navigations.Add((navigated, lineNumber));

            alertViewModel.ActivateCommand.Execute(new AlertEventViewModel(1, "10:00:01.000\tINFO\tB"));

            Assert.AreEqual(1, navigations.Count);
            Assert.AreSame(document, navigations[0].Document);
            Assert.AreEqual(1, navigations[0].LineNumber);

            alertViewModel.ActivateCommand.Execute(null);

            Assert.AreEqual(2, navigations.Count);
            Assert.AreEqual(0, navigations[1].LineNumber);
        }

        [TestMethod]
        public void SettingTheCurrentEventRaisesNavigationRequestedWithTheLineOfTheEvent()
        {
            var document = CreateLoadedDocumentViewModel(
                new[] { "10:00:00.000\tINFO\tA", "10:00:01.000\tINFO\tB" });
            var ticks = new DateTime(1, 1, 1, 10, 0, 0, 0).Ticks;
            var alertViewModel = new AlertViewModel(
                document,
                new Alert("ab-order", "A then B", "high", "group-one", new[] { 0, 1 }, ticks, ticks));
            alertViewModel.ToggleCommand.Execute(null);
            var navigations = new List<(DocumentViewModel Document, int LineNumber)>();
            alertViewModel.NavigationRequested += (navigated, lineNumber) =>
                navigations.Add((navigated, lineNumber));

            alertViewModel.CurrentEvent = alertViewModel.Events[1];

            Assert.AreEqual(1, navigations.Count);
            Assert.AreSame(document, navigations[0].Document);
            Assert.AreEqual(1, navigations[0].LineNumber);
        }

        [TestMethod]
        public void ClosingAnAlertClearsTheCurrentEventAndRaisesNoNavigation()
        {
            var document = CreateLoadedDocumentViewModel(
                new[] { "10:00:00.000\tINFO\tA", "10:00:01.000\tINFO\tB" });
            var ticks = new DateTime(1, 1, 1, 10, 0, 0, 0).Ticks;
            var alertViewModel = new AlertViewModel(
                document,
                new Alert("ab-order", "A then B", "high", "group-one", new[] { 0, 1 }, ticks, ticks));
            alertViewModel.ToggleCommand.Execute(null);
            alertViewModel.CurrentEvent = alertViewModel.Events[0];
            var navigations = new List<(DocumentViewModel Document, int LineNumber)>();
            alertViewModel.NavigationRequested += (navigated, lineNumber) =>
                navigations.Add((navigated, lineNumber));

            alertViewModel.ToggleCommand.Execute(null);

            Assert.IsFalse(alertViewModel.IsExpanded);
            Assert.IsNull(alertViewModel.CurrentEvent);
            Assert.AreEqual(0, navigations.Count);
        }

        [TestMethod]
        public void ActivateCommandOnAnAlertRaisesNavigationRequestedOfThePane()
        {
            var document = CreateLoadedDocumentViewModel(
                new[] { "10:00:00.000\tINFO\tA", "10:00:01.000\tINFO\tB" });
            SetRulesFolder(CreateRulesFolder(AlertRulesYaml));
            var alerts = new AlertsViewModel(new ObservableCollection<DocumentViewModel> { document });

            document.RunCorrelationCommand.Execute(null);
            WaitUntil(() => alerts.Alerts.Count == 1);

            var alert = alerts.Alerts[0];
            DocumentViewModel navigatedDocument = null!;
            var navigatedLineNumber = -1;
            alerts.NavigationRequested += (navigated, lineNumber) =>
            {
                navigatedDocument = navigated;
                navigatedLineNumber = lineNumber;
            };

            alert.ActivateCommand.Execute(alert.Events[1]);
            Assert.AreSame(document, navigatedDocument);
            Assert.AreEqual(1, navigatedLineNumber);

            alert.ActivateCommand.Execute(null);
            Assert.AreEqual(0, navigatedLineNumber);
        }

        [TestMethod]
        public void ANewRunReplacesTheAlertsOfThatDocument()
        {
            var document = CreateLoadedDocumentViewModel(
                new[] { "10:00:00.000\tINFO\tA", "10:00:01.000\tINFO\tB" });
            var rulesFolder = CreateRulesFolder(AlertRulesYaml);
            SetRulesFolder(rulesFolder);
            var alerts = new AlertsViewModel(new ObservableCollection<DocumentViewModel> { document });

            document.RunCorrelationCommand.Execute(null);
            WaitUntil(() => alerts.Alerts.Count == 1);
            var firstAlert = alerts.Alerts[0];

            File.WriteAllText(Path.Combine(rulesFolder, "rules.yaml"), BaseRulesOnlyYaml);
            document.RunCorrelationCommand.Execute(null);
            WaitUntil(() => alerts.Alerts.Count == 0);

            CollectionAssert.DoesNotContain(alerts.Alerts, firstAlert);
            Assert.IsFalse(alerts.IsRunning);
            Assert.AreEqual(100.0, alerts.Progress);
            Assert.AreEqual(0, alerts.Errors.Count);
        }

        [TestMethod]
        public void AClosedDocumentLosesItsAlerts()
        {
            var documentA = CreateLoadedDocumentViewModel(
                new[] { "10:00:00.000\tINFO\tA", "10:00:01.000\tINFO\tB" });
            var documentB = CreateLoadedDocumentViewModel(
                new[] { "10:00:02.000\tINFO\tA", "10:00:03.000\tINFO\tB" });
            SetRulesFolder(CreateRulesFolder(AlertRulesYaml));
            var documents = new ObservableCollection<DocumentViewModel> { documentA };
            var alerts = new AlertsViewModel(documents);

            documentA.RunCorrelationCommand.Execute(null);
            WaitUntil(() => alerts.Alerts.Count == 1);

            documents.Add(documentB);
            documentB.RunCorrelationCommand.Execute(null);
            WaitUntil(() => alerts.Alerts.Count == 2);

            documents.Remove(documentA);

            Assert.AreEqual(1, alerts.Alerts.Count);
            Assert.AreSame(documentB, alerts.Alerts[0].Document);
        }

        [TestMethod]
        public void AlertViewModelBuildsTheTextsFromTheEngineAlert()
        {
            var document = CreateLoadedDocumentViewModel(new[] { "10:00:00.000\tINFO\tA" });
            var timeOnlyTicks = new DateTime(1, 1, 1, 10, 0, 0, 123).Ticks;
            var endTicks = new DateTime(1, 1, 1, 10, 0, 5, 456).Ticks;
            var alert = new Alert(
                "ab-order", "A then B", "high", "group-one", new[] { 3, 5, 9 }, timeOnlyTicks, endTicks);

            var alertViewModel = new AlertViewModel(document, alert);

            Assert.AreSame(document, alertViewModel.Document);
            Assert.AreEqual(3, alertViewModel.LineNumber);
            Assert.AreEqual("A then B", alertViewModel.Title);
            Assert.AreEqual("high", alertViewModel.Level);
            Assert.AreEqual("group-one", alertViewModel.GroupKey);
            Assert.AreEqual("group-one", alertViewModel.GroupText);
            Assert.AreEqual(3, alertViewModel.Count);
            Assert.AreEqual("3, 5, 9", alertViewModel.LinesText);
            Assert.AreEqual("10:00:00.123", alertViewModel.TimeText);
            Assert.AreEqual("10:00:00.123 – 10:00:05.456", alertViewModel.TimeRangeText);
            Assert.AreEqual("10:00:05.456", alertViewModel.TriggeredAtText);

            var datedTicks = new DateTime(2024, 3, 4, 10, 0, 0, 123).Ticks;
            var datedAlertViewModel = new AlertViewModel(document, alert with { StartTicks = datedTicks });
            Assert.AreEqual("2024-03-04 10:00:00.123", datedAlertViewModel.TimeText);

            var datedEndTicks = new DateTime(2024, 3, 4, 10, 0, 5, 456).Ticks;
            var datedEndAlertViewModel = new AlertViewModel(document, alert with { EndTicks = datedEndTicks });
            Assert.AreEqual("2024-03-04 10:00:05.456", datedEndAlertViewModel.TriggeredAtText);
        }

        [TestMethod]
        public void RunCorrelationUpdatesIsRunningAndProgress()
        {
            var document = CreateLoadedDocumentViewModel(
                new[] { "10:00:00.000\tINFO\tA", "10:00:01.000\tINFO\tB" });
            SetRulesFolder(CreateRulesFolder(AlertRulesYaml));
            var alerts = new AlertsViewModel(new ObservableCollection<DocumentViewModel> { document });

            Assert.IsFalse(alerts.IsRunning);
            Assert.AreEqual(0.0, alerts.Progress);

            document.RunCorrelationCommand.Execute(null);
            Assert.IsTrue(alerts.IsRunning);

            WaitUntil(() => alerts.Progress == 100.0);
            Assert.IsFalse(alerts.IsRunning);
            Assert.AreEqual(1, alerts.Alerts.Count);
        }

        [TestMethod]
        public void RunWithEmptyRulesFolderFillsErrorsAndAddsNoAlerts()
        {
            var document = CreateLoadedDocumentViewModel(new[] { "10:00:00.000\tINFO\tA" });
            SetRulesFolder(CreateTempFolder());
            var alerts = new AlertsViewModel(new ObservableCollection<DocumentViewModel> { document });

            document.RunCorrelationCommand.Execute(null);

            WaitUntil(() => alerts.Errors.Count == 1);
            Assert.AreEqual(0, alerts.Alerts.Count);
            StringAssert.Contains(alerts.Errors[0], "No Sigma rule files");
        }

        [TestMethod]
        public void RunWithCorrelationDisabledReportsOneErrorAndAddsNoAlerts()
        {
            var document = CreateLoadedDocumentViewModel(
                new[] { "10:00:00.000\tINFO\tA", "10:00:01.000\tINFO\tB" });
            SetRulesFolder(CreateRulesFolder(AlertRulesYaml));
            ApplicationSettings.Instance().CorrelationSettings.Enabled = false;
            var alerts = new AlertsViewModel(new ObservableCollection<DocumentViewModel> { document });

            document.RunCorrelationCommand.Execute(null);

            Assert.IsFalse(document.IsCorrelationRunning);
            WaitUntil(() => alerts.Errors.Count == 1);
            StringAssert.Contains(alerts.Errors[0], "The correlation rules are off");
            Assert.AreEqual(0, alerts.Alerts.Count);
        }

        [TestMethod]
        public void MainWindowViewModelProvidesAlertsViewModelForItsContentId()
        {
            // ApplicationSettings has a private parameterless constructor.
            var applicationSettings =
                (ApplicationSettings)Activator.CreateInstance(typeof(ApplicationSettings), true)!;
            using var viewModel = new MainWindowViewModel(
                applicationSettings,
                new SearchAutocompleteCache(),
                documents => new MarkedLinesViewModel(documents));

            Assert.AreSame(viewModel.AlertsViewModel, viewModel.GetContent(AlertsViewModel.ContentId));
            Assert.AreSame(viewModel.MarkedLinesViewModel, viewModel.GetContent(Constants.MarkedLinesContentId));
        }

        [TestMethod]
        public void DisposeStopsTheRunAndSuppressesTheCompletedEvent()
        {
            var document = CreateLoadedDocumentViewModel(CreateFillerLines(200_000));
            SetRulesFolder(CreateRulesFolder(FillerRulesYaml));

            document.RunCorrelationCommand.Execute(null);
            Assert.IsTrue(document.IsCorrelationRunning);

            document.Dispose();
            Assert.IsFalse(document.IsCorrelationRunning);

            var completed = false;
            document.CorrelationCompleted += (_, _) => completed = true;
            Thread.Sleep(1000);
            Assert.IsFalse(completed, "The disposed document must not report a result.");
        }

        [TestMethod]
        public void ANewRunStopsTheRunThatGoes()
        {
            var document = CreateLoadedDocumentViewModel(CreateFillerLines(60_000));
            SetRulesFolder(CreateRulesFolder(FillerRulesYaml));
            var results = new List<CorrelationResult>();
            document.CorrelationCompleted += (_, result) =>
            {
                lock (results)
                    results.Add(result);
            };

            document.RunCorrelationCommand.Execute(null);
            document.RunCorrelationCommand.Execute(null);

            WaitUntil(() =>
            {
                lock (results)
                    return results.Count == 1;
            });
            Thread.Sleep(300);
            lock (results)
                Assert.AreEqual(1, results.Count, "The stopped run must not report a result.");
            Assert.IsFalse(document.IsCorrelationRunning);
        }

        [TestMethod]
        public void ARunWithTenAlertsExpandsThemAll()
        {
            var document = CreateLoadedDocumentViewModel(CreatePairLines(10));
            SetRulesFolder(CreateRulesFolder(AlertRulesYaml));
            var alerts = new AlertsViewModel(new ObservableCollection<DocumentViewModel> { document });

            document.RunCorrelationCommand.Execute(null);
            WaitUntil(() => alerts.Alerts.Count == 10);

            Assert.IsTrue(alerts.Alerts.All(alert => alert.IsExpanded));
        }

        [TestMethod]
        public void ARunWithElevenAlertsCollapsesThemAll()
        {
            var document = CreateLoadedDocumentViewModel(CreatePairLines(11));
            SetRulesFolder(CreateRulesFolder(AlertRulesYaml));
            var alerts = new AlertsViewModel(new ObservableCollection<DocumentViewModel> { document });

            document.RunCorrelationCommand.Execute(null);
            WaitUntil(() => alerts.Alerts.Count == 11);

            Assert.IsTrue(alerts.Alerts.All(alert => !alert.IsExpanded));
            Assert.AreEqual(0, alerts.Alerts[0].Events.Count);
        }

        [TestMethod]
        public void DismissErrorsCommandEmptiesTheErrors()
        {
            var document = CreateLoadedDocumentViewModel(new[] { "10:00:00.000\tINFO\tA" });
            SetRulesFolder(CreateTempFolder());
            var alerts = new AlertsViewModel(new ObservableCollection<DocumentViewModel> { document });

            document.RunCorrelationCommand.Execute(null);
            WaitUntil(() => alerts.Errors.Count == 1);

            alerts.DismissErrorsCommand.Execute(null);

            Assert.AreEqual(0, alerts.Errors.Count);
        }

        [TestMethod]
        public void AlertsViewTemplateLoadsWithoutBindingErrors()
        {
            var document = CreateLoadedDocumentViewModel(
                new[] { "10:00:00.000\tINFO\tA", "10:00:01.000\tINFO\tB" });
            var ticks = new DateTime(1, 1, 1, 10, 0, 0, 123).Ticks;
            var alertViewModel = new AlertViewModel(
                document,
                new Alert("ab-order", "A then B", "high", "group-one", new[] { 0, 1 }, ticks, ticks),
                isExpanded: true);
            var alertsViewModel = new AlertsViewModel(new ObservableCollection<DocumentViewModel> { document });

            // The pane fills its list at the completion of a run. The test adds one expanded
            // alert directly, so the line of the alert and the rows of its events instantiate.
            var alertsCollection = (ObservableCollection<AlertViewModel>)typeof(AlertsViewModel)
                .GetField("_alerts", BindingFlags.NonPublic | BindingFlags.Instance)!
                .GetValue(alertsViewModel)!;
            alertsCollection.Add(alertViewModel);

            Exception error = null;
            var listener = new BindingErrorListener();
            var thread = new Thread(() =>
            {
                try
                {
                    EnsureApplication();
                    EnsurePackUriSchemeIsRegistered();
                    var template = LoadTemplate("AlertsViewTemplate.xaml", "LogGrokCore.Alerts", typeof(AlertsViewModel));
                    var previousLevel = PresentationTraceSources.DataBindingSource.Switch.Level;
                    PresentationTraceSources.Refresh();
                    PresentationTraceSources.DataBindingSource.Listeners.Add(listener);
                    PresentationTraceSources.DataBindingSource.Switch.Level =
                        SourceLevels.Error | SourceLevels.Warning;
                    try
                    {
                        var presenter = new ContentPresenter
                        {
                            Content = alertsViewModel,
                            ContentTemplate = template
                        };
                        // The toolbar binds the run command over the window: the test shows
                        // one window, so the ancestor of that binding exists.
                        var window = new Window
                        {
                            Content = presenter,
                            Width = 800,
                            Height = 600,
                            ShowActivated = false,
                            ShowInTaskbar = false
                        };
                        window.Show();
                        window.Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
                        window.Close();

                        if (listener.Errors.Count > 0)
                            throw new InvalidOperationException(
                                "The template has binding errors:\n" + string.Join("\n", listener.Errors));
                    }
                    finally
                    {
                        PresentationTraceSources.DataBindingSource.Listeners.Remove(listener);
                        PresentationTraceSources.DataBindingSource.Switch.Level = previousLevel;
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
        public void AlertsViewTemplateHasNoRotateTransformAndNoGroupTextBinding()
        {
            // The test reads the template from the repository tree, like LoadTemplate does.
            var path = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "..",
                "LogGrokCore", "Styles", "AlertsViewTemplate.xaml"));
            var xaml = File.ReadAllText(path);

            Assert.IsFalse(xaml.Contains("RotateTransform"), "The template must not contain a RotateTransform.");
            Assert.IsFalse(xaml.Contains("GroupText"), "The template must not contain a binding to GroupText.");
        }

        // A log with one A then B pair per alert of the temporal rule.
        private static string[] CreatePairLines(int pairCount)
        {
            var lines = new string[pairCount * 2];
            for (var index = 0; index < pairCount; index++)
            {
                lines[2 * index] = $"10:00:{index:D2}.000\tINFO\tA";
                lines[2 * index + 1] = $"10:00:{index:D2}.500\tINFO\tB";
            }

            return lines;
        }

        private static void EnsureApplication()
        {
            if (_application != null) return;
            // Another test class can own the Application of the AppDomain: reuse it.
            _application = Application.Current ?? new Application();
        }

        private static Application _application;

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
            var context = new System.Windows.Markup.ParserContext
            {
                BaseUri = new Uri($"pack://application:,,,/LogGrokCore;component/Styles/{fileName}")
            };
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xaml));
            var dictionary =
                (ResourceDictionary)System.Windows.Markup.XamlReader.Load(stream, context)!;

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

        // Collects the binding errors of one template load.
        private sealed class BindingErrorListener : TraceListener
        {
            public List<string> Errors { get; } = new();

            public override void Write(string message)
            {
            }

            public override void WriteLine(string message)
            {
                if (message != null)
                    Errors.Add(message);
            }
        }

        private DocumentViewModel CreateLoadedDocumentViewModel(IReadOnlyList<string> lines)
        {
            var (content, lineOffsets) = CreateLogContent(lines);
            var fileName = Path.Combine(
                Path.GetTempPath(), "LogGrokCoreTests", Guid.NewGuid().ToString("N") + ".log");
            Directory.CreateDirectory(Path.GetDirectoryName(fileName)!);
            File.WriteAllBytes(fileName, content);
            _tempFiles.Add(fileName);

            var logFile = new LogFile(fileName, 0);
            _disposables.Add(logFile);
            var lineIndex = new LineIndex();
            foreach (var offset in lineOffsets)
                lineIndex.Add(offset);
            lineIndex.Finish((int)(logFile.FileSize - lineOffsets[lineOffsets.Length - 1]));

            var metaInformation = new LogMetaInformation(new LogFormat
            {
                Regex = LogFormatRegex,
                IndexedFields = Array.Empty<string>(),
                Transformations = Array.Empty<string>(),
                XorMask = 0
            });
            var lineProvider = new LineProvider(lineIndex, logFile);
            var logModelFacade = new LogModelFacade(
                logFile,
                lineIndex,
                lineProvider,
                new RegexBasedLineParser(metaInformation),
                new Indexer(),
                metaInformation);
            var searchViewModel = new SearchViewModel(
                pattern => throw new NotSupportedException(), new SearchAutocompleteCache());
            var document = new DocumentViewModel(
                lineProvider,
                logModelFacade,
                logViewModel: null!,
                searchViewModel,
                new Selection(),
                new ColorSettings(new LogGrokCore.Colors.Configuration.ColorSettings()),
                new TransformationPerformer(Array.Empty<string>()));
            _documents.Add(document);
            return document;
        }

        private static (byte[] Content, long[] LineOffsets) CreateLogContent(IReadOnlyList<string> lines)
        {
            var builder = new StringBuilder();
            var lineOffsets = new long[lines.Count];
            for (var i = 0; i < lines.Count; i++)
            {
                lineOffsets[i] = builder.Length;
                builder.Append(lines[i]).Append("\r\n");
            }

            return (Encoding.UTF8.GetBytes(builder.ToString()), lineOffsets);
        }

        private string CreateRulesFolder(string yaml)
        {
            var folder = CreateTempFolder();
            File.WriteAllText(Path.Combine(folder, "rules.yaml"), yaml);
            return folder;
        }

        private string CreateTempFolder()
        {
            var folder = Path.Combine(
                Path.GetTempPath(), "LogGrokCoreTests", "Alerts_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            _tempFolders.Add(folder);
            return folder;
        }

        // The command of the run reads the rules folder from the settings singleton.
        private static void SetRulesFolder(string folder)
        {
            ApplicationSettings.Instance().CorrelationSettings.RulesFolder = folder;
        }

        private static string[] CreateFillerLines(int lineCount)
        {
            var lines = new string[lineCount];
            for (var i = 0; i < lineCount; i++)
                lines[i] = "10:00:00.000\tINFO\tfiller " + i.ToString("D6");
            return lines;
        }

        private static void WaitUntil(Func<bool> condition)
        {
            for (var attempt = 0; attempt < 1000; ++attempt)
            {
                if (condition())
                    return;
                Thread.Sleep(10);
            }

            Assert.Fail("The condition was not met within 10 seconds.");
        }

        private static void DeleteIfExists(string fileName)
        {
            for (var attempt = 0; attempt < 20; ++attempt)
            {
                try
                {
                    File.Delete(fileName);
                    return;
                }
                catch (IOException)
                {
                    Thread.Sleep(50);
                }
                catch (UnauthorizedAccessException)
                {
                    return;
                }
            }
        }

        private static void ResetInstance()
        {
            typeof(ApplicationSettings)
                .GetField("instance", BindingFlags.NonPublic | BindingFlags.Static)?
                .SetValue(null, null);
        }
    }
}
