using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Input;
using LogGrokCore.Controls;
using LogGrokCore.Controls.GridView;
using LogGrokCore.Controls.ListControls;
using LogGrokCore.Data;
using LogGrokCore.Data.Index;
using LogGrokCore.Data.Search;
using LogGrokCore.Data.Virtualization;
using LogGrokCore.Filter;

namespace LogGrokCore.Search
{
    public class SearchDocumentViewModel : ViewModelBase, IDisposable
    {
        private readonly GridViewFactory _viewFactory;
        private SearchPattern _searchPattern;
        
        public Action<int>? NavigateToIndexRequested;
        private  bool _isIndeterminateProgress;

        private readonly object _cancellationTokenSourceLock = new();
        private CancellationTokenSource? _currentSearchCancellationTokenSource;
        private bool _isSearching;
        private double _progress;
        private Regex? _highlightRegex;
        private readonly FilterSettings _filterSettings;
     
        private SubIndexer? _currentSearchIndexer;
        private int? _currentItemIndex;
        private readonly LogModelFacade _logModelFacade;
        private SearchLineIndex? _currentSearchLineIndex;
        private readonly Selection _markedLines;
        private readonly TransformationPerformer _transformationPerformer;

        public SearchDocumentViewModel(LogModelFacade logModelFacade,
            FilterSettings filterSettings,
            GridViewFactory viewFactory,
            SearchPattern searchPattern,
            Selection markedLines,
            ColumnSettings columnSettings,
            TransformationPerformer transformationPerformer)
        {
            
            _viewFactory = viewFactory;

            _logModelFacade = logModelFacade;

            _filterSettings = filterSettings;
            _filterSettings.ExclusionsChanged += UpdateLines;

            _markedLines = markedLines;
            _transformationPerformer = transformationPerformer;

            ColumnSettings = columnSettings;

            SearchPattern = searchPattern;
            ItemActivatedCommand = new DelegateCommand(
                param =>
                {
                    if (param is not BaseLogLineViewModel itemViewModel)
                        return;

                    NavigateToIndexRequested?.Invoke(itemViewModel.Index);
                });
        }

        public ColumnSettings ColumnSettings { get; }
        
        public string Title => $"{SearchPattern.Pattern} ({Lines.Count})";

        public NavigateToLineRequest NavigateToLineRequest { get; } = new();

        public bool IsIndeterminateProgress
        {
            get => _isIndeterminateProgress;
            set => SetAndRaiseIfChanged(ref _isIndeterminateProgress, value); 
        }

        public bool IsSearching         
        {
            get => _isSearching;
            set => SetAndRaiseIfChanged(ref _isSearching, value); 
        }

        public double SearchProgress 
        {
            get => _progress;
            set => SetAndRaiseIfChanged(ref _progress, value); 
        }

        public Regex? HighlightRegex
        {
            get => _highlightRegex;
            set => SetAndRaiseIfChanged(ref _highlightRegex, value);
        }

        public GrowingLogLinesCollection Lines { get; } = 
            new(new List<ItemViewModel>(), new List<ItemViewModel>());
        
        public ViewBase CustomView => _viewFactory.CreateView(ColumnSettings.ColumnWidths);

        public SearchPattern SearchPattern
        {
            get => _searchPattern;
            set
            {
                if (_searchPattern.Equals(value)) return;
                _searchPattern = value;
                HighlightRegex = _searchPattern.GetRegex(RegexOptions.None);
                StartSearch();
            }
        }

        public int? CurrentItemIndex
        {
            get => _currentItemIndex;
            set => SetAndRaiseIfChanged(ref _currentItemIndex, value < 0 ? null : value);
        }

        public ICommand ItemActivatedCommand
        {
            get;
            private set;
        }
        
        public void Dispose()
        {
            _filterSettings.ExclusionsChanged -= UpdateLines;

            lock (_cancellationTokenSourceLock)
            {
                _currentSearchCancellationTokenSource?.Cancel();
                _currentSearchCancellationTokenSource = null;
            }
        }
        
        private void StartSearch()
        {
            lock (_cancellationTokenSourceLock)
            {
                if (_currentSearchCancellationTokenSource != null &&
                    _currentSearchCancellationTokenSource.IsCancellationRequested)
                    return;
                
                _currentSearchCancellationTokenSource?.Cancel();
            }

            var newCancellationTokenSource = new CancellationTokenSource();

            SearchProgress = 0;
            IsIndeterminateProgress = true;
            CurrentItemIndex = null;
            
            var (progress, searchIndexer, searchLineIndex) = Data.Search.Search.CreateSearchIndex(
                _logModelFacade,
                _searchPattern.GetRegex(RegexOptions.Compiled),
                newCancellationTokenSource.Token);

            _currentSearchIndexer = searchIndexer;
            _currentSearchLineIndex = searchLineIndex;

            lock (_cancellationTokenSourceLock)
            {
                _currentSearchCancellationTokenSource = newCancellationTokenSource;
            }

            UpdateLines();
            UpdateDocumentWhileLoading(progress, newCancellationTokenSource.Token);
            InvokePropertyChanged(nameof(Title));
        }

        private IReadOnlyList<ItemViewModel> GetLineCollection(
            SubIndexer searchIndexer,          // components -> searchResultLineNumber
            SearchLineIndex searchLineIndex, // searchResultLineNumber -> originalLogLineNumber mapping

            IReadOnlyDictionary<int, IEnumerable<string>> exclusions)
        {
            var lineProvider = _logModelFacade.LineProvider; // originalLogLineNumber -> string 
            var lineParser = _logModelFacade.LineParser;

            var filteredSearchResultLineNumbersProvider = searchIndexer.GetIndexedLinesProvider(exclusions); // collection of filtered searchResultLineNumbers
            // to map from search result line numbers to original line numbers
            var filteredOriginalLineNumbersProvider =
                new ItemProviderMapper<int>(filteredSearchResultLineNumbersProvider, searchLineIndex);

            var filteredLineWithOriginalLineNumber =
                new ItemProviderMapper<(int originalLogLineNumber, string str)>(
                    filteredOriginalLineNumbersProvider, lineProvider);

            return new VirtualList<(int originalLogLineNumber, string str), ItemViewModel>(
                    filteredLineWithOriginalLineNumber, indexAndString =>
                        new LineViewModel(indexAndString.originalLogLineNumber, indexAndString.str, lineParser, 
                            _markedLines, _transformationPerformer));
        } 
        
        private DateTime _isSearchingShowStartTime = DateTime.Now;
        private bool _localIsSearching;
        
        private async void SetIsSearching(bool isSearching)
        {
            var minProgressShowTimeMs = 500;
            var delayBeforeShowProgress = 500;
            
            if (isSearching == _localIsSearching)
                return;
                
            _localIsSearching = isSearching;
            Trace.TraceInformation($"localIsSearching = {_localIsSearching}");

            if (!IsSearching)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(delayBeforeShowProgress));
                if (!_localIsSearching) return;
                IsSearching = true;
                _isSearchingShowStartTime = DateTime.Now;
            }
            else
            {
                var showTime = DateTime.Now - _isSearchingShowStartTime;
                var minShowTime = minProgressShowTimeMs;
                if (DateTime.Now -  _isSearchingShowStartTime < TimeSpan.FromMilliseconds(minShowTime))
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(minShowTime - showTime.TotalMilliseconds));
                } 
                    
                IsSearching = false;
            }
        }
        
        private async void UpdateDocumentWhileLoading(Data.Search.Search.Progress progress,
            CancellationToken cancellationToken)
        {
            try
            {
                SetIsSearching(true);

                var delay = 10;
                while (!progress.IsFinished)
                {
                    var count = Lines?.Count;
                    Lines?.UpdateCount();
                    if (count != Lines?.Count)
                        InvokePropertyChanged(nameof(Title));

                    IsIndeterminateProgress = false;
                    SearchProgress = progress.Value * 100.0;

                    await Task.WhenAny(Task.Delay(delay, cancellationToken), progress.Completion);
                    if (cancellationToken.IsCancellationRequested)
                        return;
                    if (delay < 150)
                        delay *= 2;
                }

                if (cancellationToken.IsCancellationRequested)
                    return;

                Lines?.UpdateCount();
                SearchProgress = progress.Value * 100.0;
                SetIsSearching(false);
                InvokePropertyChanged(nameof(Title));
            }
            catch (OperationCanceledException)
            {
            }
        }

        private void UpdateLines()
        {
            if (_currentSearchIndexer == null || _currentSearchLineIndex == null)
                return;
            
            var currentItemIndex = CurrentItemIndex;
            var originalLineIndex = currentItemIndex switch
            {
                { } ind => (Lines[ind] as LineViewModel)?.Index,
                _ => null
            };

            var foundLines = GetLineCollection(
                _currentSearchIndexer, _currentSearchLineIndex, _filterSettings.Exclusions);
            
            Lines.Reset(new List<ItemViewModel>(), foundLines);

            if (originalLineIndex is not { } index) return;
            
            var nearestIndex = _currentSearchLineIndex.GetIndexByOriginalIndex(index);
            if (nearestIndex < 0 || nearestIndex >= Lines.Count)
                CurrentItemIndex = null;
            else
                NavigateToLineRequest.Raise(_currentSearchLineIndex.GetIndexByOriginalIndex(index));
        }
    }
}