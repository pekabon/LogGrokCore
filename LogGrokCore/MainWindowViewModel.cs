using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Windows;
using System.Windows.Input;
using LogGrokCore.AvalonDockExtensions;
using LogGrokCore.Alerts;
using LogGrokCore.Data;
using LogGrokCore.MarkedLines;
using LogGrokCore.Search;
using LogGrokCore.Settings;
using Microsoft.Win32;

namespace LogGrokCore
{
    public class MainWindowViewModel : ViewModelBase, IContentProvider, IDisposable
    {
        private DocumentViewModel? _currentDocument;
        private readonly ApplicationSettings _applicationSettings;
        private readonly SearchAutocompleteCache _searchAutocompleteCache;
        private readonly Dictionary<DocumentViewModel, DocumentContainer> _documentToContainer = new();

        public ObservableCollection<DocumentViewModel> Documents { get; }

        public MarkedLinesViewModel MarkedLinesViewModel { get; }

        public AlertsViewModel AlertsViewModel { get; }

        public SettingsViewModel SettingsViewModel { get; }
        
        public ICommand OpenFileCommand { get; }

        public ICommand DropCommand { get; }

        public MainWindowViewModel(ApplicationSettings applicationSettings, 
            SearchAutocompleteCache searchAutocompleteCache, 
            Func<ObservableCollection<DocumentViewModel>, MarkedLinesViewModel> markedLinesViewModelFactory)
        {
            _applicationSettings = applicationSettings;
            _searchAutocompleteCache = searchAutocompleteCache;
            Documents = new ObservableCollection<DocumentViewModel>();
            Documents.CollectionChanged += OnDocumentsCollectionChanged;
            MarkedLinesViewModel = markedLinesViewModelFactory(Documents);
            AlertsViewModel = new AlertsViewModel(Documents);
            SettingsViewModel = new SettingsViewModel();
            OpenFileCommand = new DelegateCommand(OpenFile);
            DropCommand = new DelegateCommand(
                obj => OpenFiles((IEnumerable<string>)obj),
                o => o is IEnumerable<string>);
            ShowSettingsCommand = new DelegateCommand(() =>
                ShowSettingsRequested?.Invoke(this, EventArgs.Empty));
            ExitCommand = new DelegateCommand(() => Application.Current.Shutdown());

            MarkedLinesViewModel.NavigationRequested += (document, index) =>
            {
                CurrentDocument = document;
                document.NavigateTo(index);
            };

            AlertsViewModel.NavigationRequested += (document, index) =>
            {
                CurrentDocument = document;
                document.NavigateTo(index);
            };
        }

        public DocumentViewModel? CurrentDocument
        {
            get => _currentDocument;
            set
            {
                if (_currentDocument == value) return;
                
                if (_currentDocument != null)
                    _currentDocument.IsCurrentDocument = false;
                
                _currentDocument = value;
                
                if (_currentDocument != null)
                    _currentDocument.IsCurrentDocument = true;
                
                InvokePropertyChanged();
            }
        }

        public ICommand ShowSettingsCommand { get; }

        public ICommand ExitCommand { get; }

        private void OpenFile()
        {
            var dialog = new OpenFileDialog
            {
                DefaultExt = "log",
                Filter = "All Files|*.*|Log files(*.log)|*.log|Text files(*.txt)|*.txt",
                Multiselect = true
            };

            var owner = Application.Current?.MainWindow;
            var dialogResult = owner != null ? dialog.ShowDialog(owner) : dialog.ShowDialog();
            if (dialogResult.GetValueOrDefault())
            {
                foreach (var fileName in dialog.FileNames)
                {
                    Trace.TraceInformation($"Open document {fileName}.");
                    AddDocument(fileName);
                }
            }
            
            ShowScratchPad?.Invoke(this, new EventArgs());
        }
        
        private void OpenFiles(IEnumerable<string> files)
        {
            foreach (var file in files)
            {
                AddDocument(file);
            }
        }

        public void AddDocument(string fileName)
        {
            if (!File.Exists(fileName))
            {
                Trace.TraceError($"File {fileName} is not exists");
                DocumentOpenFailed?.Invoke(this, fileName);
                return;
            }

            DocumentContainer? container = null;
            try
            {
                container = new DocumentContainer(fileName, _applicationSettings, _searchAutocompleteCache);
                CurrentDocument = CreateDocument(container);
            }
            catch (Exception e)
            {
                container?.Dispose();
                Trace.TraceError($"Failed to open document {fileName}: {e.Message}");
                DocumentOpenFailed?.Invoke(this, fileName);
            }
        }

        private DocumentViewModel CreateDocument(DocumentContainer container)
        {
            var viewModel = container.GetDocumentViewModel();
            Documents.Add(viewModel);
            _documentToContainer.Add(viewModel, container);
            return viewModel;
        }

        private void OnDocumentsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            switch (e.Action)
            {
                case NotifyCollectionChangedAction.Remove:
                    DisposeDocuments(e.OldItems);
                    break;
                case NotifyCollectionChangedAction.Reset:
                    foreach (var document in _documentToContainer.Keys.ToArray())
                    {
                        DisposeDocument(document);
                    }
                    break;
            }
        }

        private void DisposeDocuments(IList? removedDocuments)
        {
            if (removedDocuments == null)
                return;
            foreach (var item in removedDocuments)
            {
                if (item is DocumentViewModel document)
                    DisposeDocument(document);
            }
        }

        private void DisposeDocument(DocumentViewModel document)
        {
            if (!_documentToContainer.Remove(document, out var container))
                return;
            document.Dispose();
            container.Dispose();
        }

        public event EventHandler? ShowScratchPad;

        public event EventHandler? ShowSettingsRequested;

        public event EventHandler<string>? DocumentOpenFailed;
        
        public object? GetContent(string contentId)
        {
            if (contentId == AlertsViewModel.ContentId)
                return AlertsViewModel;

            return contentId == Constants.MarkedLinesContentId ? MarkedLinesViewModel : null;
        }

        public void Dispose()
        {
            Documents.Clear();
        }
    }
}
