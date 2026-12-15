using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using LogGrokCore.Correlator;

namespace LogGrokCore.Alerts
{
    // The pane with the alerts of the correlation runs of the open documents.
    public class AlertsViewModel : ViewModelBase, IDisposable
    {
        public const string ContentId = "###AlertsContentId";

        // Each new alert of a run opens when the run gives 10 alerts or fewer, and stays closed otherwise.
        private const int AutoExpandAlertCount = 10;

        private readonly ObservableCollection<DocumentViewModel> _documents;
        private readonly HashSet<DocumentViewModel> _subscribedDocuments = new();
        private readonly ObservableCollection<AlertViewModel> _alerts = new();
        private readonly ObservableCollection<string> _errors = new();
        private bool _isRunning;
        private double _progress;

        public AlertsViewModel(ObservableCollection<DocumentViewModel> documents)
        {
            _documents = documents;
            SynchronizeDocumentSubscriptions();
            _documents.CollectionChanged += OnDocumentsCollectionChanged;
            ApplicationSettings.Instance().CorrelationSettingsReloaded += OnCorrelationSettingsReloaded;

            DismissErrorsCommand = new DelegateCommand(_errors.Clear);
        }

        public ObservableCollection<AlertViewModel> Alerts => _alerts;

        public ObservableCollection<string> Errors => _errors;

        public bool IsRunning
        {
            get => _isRunning;
            private set => SetAndRaiseIfChanged(ref _isRunning, value);
        }

        // The progress of the running correlation in percents (0 to 100).
        public double Progress
        {
            get => _progress;
            private set => SetAndRaiseIfChanged(ref _progress, value);
        }

        public DelegateCommand DismissErrorsCommand { get; }

        // The auto-run of the correlation rules after the load of a log:
        // the button "Run rules" of this pane hides when the switch is on.
        public bool IsAutoRun => ApplicationSettings.Instance().CorrelationSettings.AutoRun;

        public event Action<DocumentViewModel, int>? NavigationRequested;

        private void OnAlertNavigationRequested(DocumentViewModel document, int lineNumber)
        {
            NavigationRequested?.Invoke(document, lineNumber);
        }

        private void OnDocumentsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            SynchronizeDocumentSubscriptions();
            RemoveClosedDocumentAlerts();
            UpdateIsRunning();
        }

        private void SynchronizeDocumentSubscriptions()
        {
            var liveDocuments = new HashSet<DocumentViewModel>(_documents);
            foreach (var document in _subscribedDocuments.Where(d => !liveDocuments.Contains(d)).ToArray())
            {
                UnsubscribeDocument(document);
            }

            foreach (var document in _documents)
            {
                if (_subscribedDocuments.Contains(document)) continue;
                SubscribeDocument(document);
            }
        }

        private void SubscribeDocument(DocumentViewModel document)
        {
            _subscribedDocuments.Add(document);
            document.CorrelationCompleted += OnCorrelationCompleted;
            document.CorrelationProgressChanged += OnCorrelationProgressChanged;
            document.PropertyChanged += OnDocumentPropertyChanged;
        }

        private void UnsubscribeDocument(DocumentViewModel document)
        {
            _subscribedDocuments.Remove(document);
            document.CorrelationCompleted -= OnCorrelationCompleted;
            document.CorrelationProgressChanged -= OnCorrelationProgressChanged;
            document.PropertyChanged -= OnDocumentPropertyChanged;
        }

        private void OnDocumentPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(DocumentViewModel.IsCorrelationRunning) &&
                e.PropertyName != string.Empty) return;
            UpdateIsRunning();
        }

        // The reload of the settings file replaced the sections: the binding reads the value again.
        private void OnCorrelationSettingsReloaded()
        {
            InvokePropertyChanged(nameof(IsAutoRun));
        }

        private void OnCorrelationProgressChanged(DocumentViewModel document, double progress)
        {
            Progress = progress;
        }

        private void OnCorrelationCompleted(DocumentViewModel document, CorrelationResult result)
        {
            RemoveDocumentAlerts(document);
            var isExpanded = result.Alerts.Count <= AutoExpandAlertCount;
            foreach (var alert in result.Alerts)
            {
                var alertViewModel = new AlertViewModel(document, alert, isExpanded);
                alertViewModel.NavigationRequested += OnAlertNavigationRequested;
                _alerts.Add(alertViewModel);
            }

            // The errors of the last completed run replace the previous errors.
            _errors.Clear();
            foreach (var error in result.Errors)
            {
                _errors.Add(error);
            }

            Progress = 100.0;
            UpdateIsRunning();
        }

        private void RemoveDocumentAlerts(DocumentViewModel document)
        {
            for (var i = _alerts.Count - 1; i >= 0; i--)
            {
                if (_alerts[i].Document != document) continue;
                _alerts[i].NavigationRequested -= OnAlertNavigationRequested;
                _alerts.RemoveAt(i);
            }
        }

        private void RemoveClosedDocumentAlerts()
        {
            var liveDocuments = new HashSet<DocumentViewModel>(_documents);
            for (var i = _alerts.Count - 1; i >= 0; i--)
            {
                if (liveDocuments.Contains(_alerts[i].Document)) continue;
                _alerts[i].NavigationRequested -= OnAlertNavigationRequested;
                _alerts.RemoveAt(i);
            }
        }

        private void UpdateIsRunning()
        {
            IsRunning = _documents.Any(d => d.IsCorrelationRunning);
        }

        public void Dispose()
        {
            ApplicationSettings.Instance().CorrelationSettingsReloaded -= OnCorrelationSettingsReloaded;
        }
    }
}
