using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using LogGrokCore.Correlator.Engine;

namespace LogGrokCore.Alerts
{
    // One event of an alert: one line of the document of the run.
    public class AlertEventViewModel
    {
        public AlertEventViewModel(int lineNumber, string text)
        {
            LineNumber = lineNumber;
            Text = text;
        }

        public int LineNumber { get; }

        public string Text { get; }
    }

    // One alert of a correlation run. It binds the alert of the engine to the document of the run.
    public class AlertViewModel : ViewModelBase
    {
        // The rows of the events load at the first expansion, 200 at the most.
        private const int MaxEventRowCount = 200;

        private readonly ObservableCollection<AlertEventViewModel> _events = new();
        private AlertEventViewModel? _currentEvent;
        private bool _isExpanded;
        private bool _eventsLoaded;

        public AlertViewModel(DocumentViewModel document, Alert alert, bool isExpanded = false)
        {
            Document = document;
            Alert = alert;
            LineNumber = alert.Lines.Count > 0 ? alert.Lines[0] : 0;
            Title = alert.Title;
            Level = alert.Level;
            GroupKey = alert.GroupKey;
            LinesText = string.Join(", ", alert.Lines);
            GroupText = string.Join(", ", alert.GroupKey.Split('|'));
            TimeText = FormatTicks(alert.StartTicks);
            TimeRangeText = $"{FormatTicks(alert.StartTicks)} – {FormatTicks(alert.EndTicks)}";
            TriggeredAtText = FormatTicks(alert.EndTicks);
            ToggleCommand = new DelegateCommand(Toggle);
            ActivateCommand = new ActivateNavigationCommand(this);
            IsExpanded = isExpanded;
            if (isExpanded)
                LoadEvents();
        }

        public DocumentViewModel Document { get; }

        public Alert Alert { get; }

        public int LineNumber { get; }

        public string Title { get; }

        public string Level { get; }

        public string GroupKey { get; }

        public string LinesText { get; }

        public string TimeText { get; }

        public string TimeRangeText { get; }

        // The time of the trigger: the last event completes the rule.
        public string TriggeredAtText { get; }

        // The values of the group key of the engine, joined with ", ".
        public string GroupText { get; }

        // The number of the events of the alert.
        public int Count => Alert.Lines.Count;

        // The number of the events that stay hidden after the load of the first 200 rows.
        public int HiddenEventCount => Alert.Lines.Count - _events.Count;

        public ObservableCollection<AlertEventViewModel> Events => _events;

        public bool IsExpanded
        {
            get => _isExpanded;
            private set => SetAndRaiseIfChanged(ref _isExpanded, value);
        }

        // The current event of the alert: a move of the selection navigates to its line.
        public AlertEventViewModel? CurrentEvent
        {
            get => _currentEvent;
            set
            {
                if (Equals(_currentEvent, value))
                    return;
                _currentEvent = value;
                InvokePropertyChanged(nameof(CurrentEvent));
                // The clear of the selection navigates to nothing.
                if (value != null)
                    NavigationRequested?.Invoke(Document, value.LineNumber);
            }
        }

        public DelegateCommand ToggleCommand { get; }

        public ICommand ActivateCommand { get; }

        // The user activates the alert or one of its events: the pane navigates to that line.
        public event Action<DocumentViewModel, int>? NavigationRequested;

        private void Toggle()
        {
            // The close of the alert clears the current event: no navigation on the close.
            if (IsExpanded)
                CurrentEvent = null;
            LoadEvents();
            IsExpanded = !IsExpanded;
        }

        // DelegateCommand throws for a null parameter, and the activation without a row
        // navigates to the first line: the alert defines its own command.
        private sealed class ActivateNavigationCommand : ICommand
        {
            private readonly AlertViewModel _owner;

            public ActivateNavigationCommand(AlertViewModel owner)
            {
                _owner = owner;
            }

            public bool CanExecute(object? parameter)
            {
                return true;
            }

            public void Execute(object? parameter)
            {
                var lineNumber = parameter is AlertEventViewModel eventRow
                    ? eventRow.LineNumber
                    : _owner.LineNumber;
                _owner.NavigationRequested?.Invoke(_owner.Document, lineNumber);
            }

            public event EventHandler? CanExecuteChanged
            {
                add { }
                remove { }
            }
        }

        // The rows of the events load at the first expansion, 200 at the most.
        private void LoadEvents()
        {
            if (_eventsLoaded)
                return;

            _eventsLoaded = true;
            var rowCount = Math.Min(Alert.Lines.Count, MaxEventRowCount);
            for (var index = 0; index < rowCount; index++)
            {
                var lineNumber = Alert.Lines[index];
                _events.Add(new AlertEventViewModel(lineNumber, Document.GetLineText(lineNumber)));
            }
        }

        private static string FormatTicks(long ticks)
        {
            var time = new DateTime(ticks);
            // A time of the day only resolves to the date 0001-01-01: the text shows the time of the day only.
            return time.Date == DateTime.MinValue.Date
                ? time.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)
                : time.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
        }
    }
}
