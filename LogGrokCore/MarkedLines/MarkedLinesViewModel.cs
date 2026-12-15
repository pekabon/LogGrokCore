using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Windows.Data;

namespace LogGrokCore.MarkedLines
{
    public class MarkedLinesViewModel : ViewModelBase
    {
        private readonly ObservableCollection<MarkedLineViewModel> _markedLines = new();
        private readonly ObservableCollection<DocumentViewModel> _documents;
        private readonly HashSet<DocumentViewModel> _alreadySubscribed = new();
        private bool _isUpdating;
        
        public ObservableCollection<MarkedLineViewModel> MarkedLines => _markedLines;

        public DelegateCommand CopyLinesCommand { get; }

        public DelegateCommand ItemActivatedCommand { get; }

        public bool HaveMarkedLines => _markedLines.Count != 0;
        
        public IEnumerable? SelectedItems
        {
            get;
            set;
        }

        public MarkedLinesViewModel(ObservableCollection<DocumentViewModel> documents)
        {
            _documents = documents;
            SubscribeToNewDocumentChanges(_documents);

            _documents.CollectionChanged += (_, args) =>
            {
                SubscribeToNewDocumentChanges(_documents);
                OnDocumentsCollectionChanged(args);
            };

            CopyLinesCommand = new DelegateCommand(
                o =>
                {
                    var document = (DocumentViewModel) o;
                    var linesToCopy =
                        $"{document.Title}:".Yield().Concat(
                        MarkedLines.Where(m => m.Document == document)
                            .OrderBy(m => m.Index)
                            .Select(m => m.ToString().Trim('\0').TrimEnd()));

                    TextCopy.ClipboardService.SetText(string.Join("\r\n", linesToCopy));
                });

            ItemActivatedCommand = new DelegateCommand(
                o =>
                {
                    if (o is not MarkedLineViewModel item) return;
                    NavigationRequested?.Invoke(item.Document, item.Index);
                });
            
            var view = (CollectionView)CollectionViewSource.GetDefaultView(MarkedLines);
            var groupDescription = new PropertyGroupDescription("Document");
            view.GroupDescriptions?.Add(groupDescription);
            foreach (var document in _documents)
            {
                UpdateDocumentLines(document);
            }

            InvokePropertyChanged(nameof(HaveMarkedLines));
        }
        
        public event Action<DocumentViewModel, int>? NavigationRequested;

        private void SubscribeToNewDocumentChanges(ObservableCollection<DocumentViewModel> documents)
        {
            var newDocuments = new HashSet<DocumentViewModel>(documents);
            _alreadySubscribed.RemoveWhere(d => !newDocuments.Contains(d));
            foreach (var documentViewModel in documents)
            {
                if (_alreadySubscribed.Contains(documentViewModel)) continue;
                documentViewModel.MarkedLineViewModels.CollectionChanged +=
                    (_, _) => UpdateDocumentLines(documentViewModel);
                documentViewModel.MarkedLinesChanged += () => UpdateDocumentLines(documentViewModel);
                _alreadySubscribed.Add(documentViewModel);
            }
        }

        private void OnDocumentsCollectionChanged(NotifyCollectionChangedEventArgs args)
        {
            RemoveClosedDocuments();

            if (args.Action == NotifyCollectionChangedAction.Remove)
            {
                InvokePropertyChanged(nameof(HaveMarkedLines));
                return;
            }

            if (args.NewItems != null)
            {
                foreach (var item in args.NewItems)
                {
                    if (item is DocumentViewModel document)
                    {
                        UpdateDocumentLines(document);
                    }
                }

                return;
            }

            foreach (var document in _documents)
            {
                UpdateDocumentLines(document);
            }

            InvokePropertyChanged(nameof(HaveMarkedLines));
        }

        private void RemoveClosedDocuments()
        {
            var allDocuments = new HashSet<DocumentViewModel>(_documents);
            for (var i = _markedLines.Count - 1; i >= 0; i--)
            {
                if (!allDocuments.Contains(_markedLines[i].Document))
                    _markedLines.RemoveAt(i);
            }
        }

        private void UpdateDocumentLines(DocumentViewModel document)
        {
            if (_isUpdating)
                return;

            var documentIndex = _documents.IndexOf(document);
            if (documentIndex < 0)
                return;

            _isUpdating = true;
            try
            {
                var index = FindDocumentSegmentStart(document, documentIndex);

                foreach (var (lineNumber, text) in document.MarkedLineViewModels)
                {
                    while (index < _markedLines.Count &&
                           _markedLines[index].Document == document &&
                           _markedLines[index].Index < lineNumber)
                    {
                        _markedLines.RemoveAt(index);
                    }

                    if (index < _markedLines.Count &&
                        _markedLines[index].Document == document &&
                        _markedLines[index].Index == lineNumber)
                    {
                        index++;
                        continue;
                    }

                    _markedLines.Insert(index, new MarkedLineViewModel(document, lineNumber, text));
                    index++;
                }

                while (index < _markedLines.Count && _markedLines[index].Document == document)
                {
                    _markedLines.RemoveAt(index);
                }

                InvokePropertyChanged(nameof(HaveMarkedLines));
            }
            finally
            {
                _isUpdating = false;
            }
        }

        private int FindDocumentSegmentStart(DocumentViewModel document, int documentIndex)
        {
            for (var i = 0; i < _markedLines.Count; i++)
            {
                if (_markedLines[i].Document == document)
                    return i;
            }

            var precedingDocuments = new HashSet<DocumentViewModel>();
            for (var i = 0; i < documentIndex; i++)
            {
                precedingDocuments.Add(_documents[i]);
            }

            var insertIndex = 0;
            while (insertIndex < _markedLines.Count &&
                   precedingDocuments.Contains(_markedLines[insertIndex].Document))
            {
                insertIndex++;
            }

            return insertIndex;
        }
    }
}