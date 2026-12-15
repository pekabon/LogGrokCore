using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using LogGrokCore.Colors;
using LogGrokCore.Controls;
using LogGrokCore.Correlation;
using LogGrokCore.Correlator;
using LogGrokCore.Correlator.Engine;
using LogGrokCore.Data;
using LogGrokCore.Data.Virtualization;
using LogGrokCore.Search;

namespace LogGrokCore
{
    public class DocumentViewModel : ViewModelBase, IDisposable
    {
        private readonly Selection _markedLines;
        private readonly ObservableCollection<(int number, string text)> _markedLineViewModels = new();
        private bool _isMarkedLineViewModelsOutdated = true;
        private bool _isCurrentDocument;
        private readonly LineProvider _lineProvider;
        private readonly TransformationPerformer _transformationPerformer;
        private readonly LogModelFacade _logModelFacade;
        private CancellationTokenSource? _correlationCts;
        private bool _isCorrelationRunning;

        public DocumentViewModel(
            LineProvider lineProvider,
            LogModelFacade logModelFacade,
            LogViewModel logViewModel, 
            SearchViewModel searchViewModel,
            Selection markedLines,
            ColorSettings colorSettings,
            TransformationPerformer transformationPerformer)
        {
            var logFileFilePath = logModelFacade.LogFile.FilePath;
            
            Title = 
                Path.GetFileName(logFileFilePath) 
                    ?? throw new InvalidOperationException($"Invalid path: {logFileFilePath}");

            LogViewModel = logViewModel;
            SearchViewModel = searchViewModel;
            ColorSettings = colorSettings;
            
            SearchViewModel.CurrentLineChanged += lineNumber => NavigateTo(lineNumber);
            SearchViewModel.CurrentSearchChanged += regex => LogViewModel.HighlightRegex = regex;

            _markedLines = markedLines;
            _transformationPerformer = transformationPerformer;
            _lineProvider = lineProvider;
            _logModelFacade = logModelFacade;
            _markedLines.Changed += OnMarkedLinesChanged;

            // The end of the load of the log arrives as the change of IsLoading of the log view.
            if (logViewModel != null)
            {
                logViewModel.PropertyChanged += OnLogViewModelPropertyChanged;
                // The load can end before the subscription: the trigger runs then.
                if (!logViewModel.IsLoading)
                {
                    logViewModel.PropertyChanged -= OnLogViewModelPropertyChanged;
                    OnLogLoaded();
                }
            }

            CopyPathToClipboardCommand =
                new DelegateCommand(() => TextCopy.ClipboardService.SetText(logFileFilePath));

            CopyFilenameToClipboardCommand = new DelegateCommand(() => TextCopy.ClipboardService.SetText(Path.GetFileName(logFileFilePath)));

            OpenContainingFolderCommand = new DelegateCommand(() => OpenContainingFolder(logFileFilePath));
            RunCorrelationCommand = new DelegateCommand(RunCorrelation);
            DocumentId = logFileFilePath;
        }

        public string DocumentId { get; }
    
        public event Action? MarkedLinesChanged;
        
        public ICommand CopyPathToClipboardCommand { get; }

        public ICommand CopyFilenameToClipboardCommand { get; }

        public ICommand OpenContainingFolderCommand { get; }

        public ICommand RunCorrelationCommand { get; }

        public bool IsCorrelationRunning
        {
            get => _isCorrelationRunning;
            private set => SetAndRaiseIfChanged(ref _isCorrelationRunning, value);
        }

        public event Action<DocumentViewModel, CorrelationResult>? CorrelationCompleted;

        // Reports the progress of the running correlation in percents (0 to 100).
        public event Action<DocumentViewModel, double>? CorrelationProgressChanged;

        public void NavigateTo(int lineNumber)
        {
            LogViewModel.NavigateTo(lineNumber);
        }

        // The text of one line, or an empty text when the number is outside the document.
        public string GetLineText(int lineNumber)
        {
            if (lineNumber < 0 || lineNumber >= _lineProvider.Count)
                return string.Empty;

            var values = new (int, string)[1];
            _lineProvider.Fetch(lineNumber, values.AsSpan());
            // The index of a line holds its end of line: the rows show the text without it.
            return values[0].Item2.TrimEnd('\r', '\n');
        }
        
        public ObservableCollection<(int number, string text)> MarkedLineViewModels
        {
            get
            {
                if (_isMarkedLineViewModelsOutdated)
                {
                    RebuildMarkedLineViewModels(
                        _markedLineViewModels, _markedLines, _lineProvider, _transformationPerformer);
                    _isMarkedLineViewModelsOutdated = false;
                }

                return _markedLineViewModels;
            }
        }

        private void OnMarkedLinesChanged()
        {
            _isMarkedLineViewModelsOutdated = true;
            MarkedLinesChanged?.Invoke();
        }

        // Rebuilds the target collection from the marked line numbers.
        // Contiguous numbers merge into ranges, each range costs one Fetch call
        // (the ItemProviderMapper.FetchRanges pattern).
        internal static void RebuildMarkedLineViewModels(
            ObservableCollection<(int number, string text)> target,
            Selection markedLines,
            IItemProvider<(int, string)> lineProvider,
            TransformationPerformer transformationPerformer)
        {
            target.Clear();
            var lineNumbers = markedLines.ToList();
            lineNumbers.Sort();
            var rangeStart = -1;
            var rangeEnd = -1;
            foreach (var lineNumber in lineNumbers)
            {
                if (rangeStart >= 0 && lineNumber == rangeEnd + 1)
                {
                    rangeEnd = lineNumber;
                }
                else
                {
                    if (rangeStart >= 0)
                    {
                        AppendMarkedLineRange(target, lineProvider, transformationPerformer, rangeStart, rangeEnd);
                    }

                    rangeStart = lineNumber;
                    rangeEnd = lineNumber;
                }
            }

            if (rangeStart >= 0)
            {
                AppendMarkedLineRange(target, lineProvider, transformationPerformer, rangeStart, rangeEnd);
            }
        }

        private static void AppendMarkedLineRange(
            ObservableCollection<(int number, string text)> target,
            IItemProvider<(int, string)> lineProvider,
            TransformationPerformer transformationPerformer,
            int rangeStart,
            int rangeEnd)
        {
            var rangeLength = rangeEnd - rangeStart + 1;
            var lines = new (int, string)[rangeLength];
            lineProvider.Fetch(rangeStart, lines.AsSpan());
            for (var index = 0; index < lines.Length; index++)
            {
                target.Add((rangeStart + index, transformationPerformer.Transform(lines[index].Item2)));
            }
        }

        public Selection MarkedLines => _markedLines;        
        
        public string Title { get; }

        public LogViewModel LogViewModel { get; }

        public SearchViewModel SearchViewModel { get; }

        public ColorSettings ColorSettings { get; }
        public bool IsCurrentDocument
        {
            get => _isCurrentDocument;
            set => SetAndRaiseIfChanged(ref _isCurrentDocument, value);
        }
        
        private void OpenContainingFolder(string path)
        {
            var filePath = path;

            var cmdLine = File.Exists(filePath)
                ? $"/select, {filePath}"
                : $"/select, {Directory.GetParent(filePath)?.FullName}";

            _ = Process.Start("explorer.exe", cmdLine);
        }

        // The load of the log is over: the log view left the loading state.
        // A failed load starts no run.
        private void OnLogViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(LogViewModel.IsLoading) || LogViewModel.IsLoading) return;
            LogViewModel.PropertyChanged -= OnLogViewModelPropertyChanged;
            OnLogLoaded();
        }

        // The end of the load of the document: starts the same run as RunCorrelationCommand
        // when CorrelationSettings.Enabled and AutoRun are on.
        // One run goes at a time: a load during a run starts no second run.
        internal void OnLogLoaded()
        {
            var correlationSettings = ApplicationSettings.Instance().CorrelationSettings;
            if (!correlationSettings.Enabled || !correlationSettings.AutoRun) return;
            if (IsCorrelationRunning || !_logModelFacade.IsLoaded) return;
            RunCorrelation();
        }

        // Loads the rules of the settings folder and runs the correlation on a thread of the pool.
        // A run that goes is stopped. The result arrives on the captured user interface thread.
        // A switch that is off starts no run: the method reports one error line through the event.
        private void RunCorrelation()
        {
            StopCorrelation();

            var correlationSettings = ApplicationSettings.Instance().CorrelationSettings;
            if (!correlationSettings.Enabled)
            {
                ReportDisabledCorrelation();
                return;
            }

            var ruleSet = RuleSetLoader.Load(correlationSettings.RulesFolder, out _);
            // The rules whose keys are disabled go out of the set: the base rules and the errors stay.
            var disabledRules = correlationSettings.DisabledRules;
            if (disabledRules.Length > 0)
                ruleSet = ruleSet.Excluding(disabledRules);
            var facade = _logModelFacade;
            var dispatcher = Application.Current?.Dispatcher;
            var cancellationTokenSource = new CancellationTokenSource();
            _correlationCts = cancellationTokenSource;
            IsCorrelationRunning = true;

            _ = Task.Run(() =>
            {
                try
                {
                    var progress = new Progress<double>(
                        value => RunOnCapturedThread(
                            dispatcher, () => CorrelationProgressChanged?.Invoke(this, value * 100.0)));
                    var result = CorrelationRunner.Run(facade, ruleSet, progress, cancellationTokenSource.Token);
                    // The compiler reports only its own errors: the errors of the load join them here.
                    var errors = ruleSet.Errors.Concat(result.Errors).ToArray();
                    ReportCorrelationResult(
                        dispatcher,
                        cancellationTokenSource,
                        new CorrelationResult(result.Alerts, errors));
                }
                catch (OperationCanceledException)
                {
                    // A stopped run reports no result. Only the newest run owns the state of the document.
                    RunOnCapturedThread(dispatcher, () =>
                    {
                        if (_correlationCts == cancellationTokenSource)
                            IsCorrelationRunning = false;
                    });
                }
                catch (Exception exception)
                {
                    ReportCorrelationResult(
                        dispatcher,
                        cancellationTokenSource,
                        new CorrelationResult(Array.Empty<Alert>(), new[] { exception.Message }));
                }
            });
        }

        private void ReportCorrelationResult(
            Dispatcher? dispatcher,
            CancellationTokenSource cancellationTokenSource,
            CorrelationResult result)
        {
            RunOnCapturedThread(dispatcher, () =>
            {
                if (_correlationCts != cancellationTokenSource)
                    return;

                IsCorrelationRunning = false;
                CorrelationCompleted?.Invoke(this, result);
            });
        }

        // Reports that the correlation rules are off. The event arrives on the captured user interface thread.
        private void ReportDisabledCorrelation()
        {
            var dispatcher = Application.Current?.Dispatcher;
            RunOnCapturedThread(
                dispatcher,
                () => CorrelationCompleted?.Invoke(
                    this,
                    new CorrelationResult(
                        Array.Empty<Alert>(),
                        new[] { "The correlation rules are off (Settings, Correlation rules)." })));
        }

        // Runs the action on the captured user interface thread when one exists.
        private static void RunOnCapturedThread(Dispatcher? dispatcher, Action action)
        {
            if (dispatcher != null)
                dispatcher.Invoke(action);
            else
                action();
        }

        // Stops the run that goes. A stopped run reports no result.
        private void StopCorrelation()
        {
            var cancellationTokenSource = _correlationCts;
            if (cancellationTokenSource == null)
                return;

            _correlationCts = null;
            IsCorrelationRunning = false;
            cancellationTokenSource.Cancel();
            cancellationTokenSource.Dispose();
        }

        public void Dispose()
        {
            StopCorrelation();
            if (LogViewModel != null)
                LogViewModel.PropertyChanged -= OnLogViewModelPropertyChanged;
            _markedLines.Changed -= OnMarkedLinesChanged;
        }
    }
}