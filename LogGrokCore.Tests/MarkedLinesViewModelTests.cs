using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using LogGrokCore.Colors;
using LogGrokCore.Controls;
using LogGrokCore.Data;
using LogGrokCore.Data.Virtualization;
using LogGrokCore.MarkedLines;
using LogGrokCore.Search;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Tests
{
    [TestClass]
    public class MarkedLinesViewModelTests
    {
        [TestMethod]
        public void MarkUnmarkAndRemoveDocumentKeepsFlatCollectionConsistent()
        {
            var linesA = Enumerable.Range(0, 20).Select(i => $"DocA Line {i:D2}").ToArray();
            var linesB = Enumerable.Range(0, 20).Select(i => $"DocB Line {i:D2}").ToArray();
            var contentA = string.Join("\r\n", linesA) + "\r\n";
            var contentB = string.Join("\r\n", linesB) + "\r\n";
            var pathA = CreateTempLogFile(contentA);
            var pathB = CreateTempLogFile(contentB);

            try
            {
                using var logFileA = new LogFile(pathA, 0);
                using var logFileB = new LogFile(pathB, 0);
                using var docA = CreateDocumentViewModel(
                    logFileA,
                    linesA,
                    () => new MemoryStream(Encoding.UTF8.GetBytes(contentA)));
                using var docB = CreateDocumentViewModel(
                    logFileB,
                    linesB,
                    () => new MemoryStream(Encoding.UTF8.GetBytes(contentB)));

                var documents = new ObservableCollection<DocumentViewModel> { docA, docB };
                var viewModel = new MarkedLinesViewModel(documents);

                Assert.IsFalse(viewModel.HaveMarkedLines);
                Assert.AreEqual(0, viewModel.MarkedLines.Count);

                // Mark lines in docA only.
                docA.MarkedLines.Add(5);
                docA.MarkedLines.Add(2);
                docA.MarkedLines.Add(10);

                Assert.IsTrue(viewModel.HaveMarkedLines);
                CollectionAssert.AreEqual(
                    new[] { (docA, 2), (docA, 5), (docA, 10) },
                    viewModel.MarkedLines.Select(m => (m.Document, m.Index)).ToArray());

                // Mark lines in docB and verify per-document grouping order.
                docB.MarkedLines.Add(7);
                docB.MarkedLines.Add(1);

                CollectionAssert.AreEqual(
                    new[] { (docA, 2), (docA, 5), (docA, 10), (docB, 1), (docB, 7) },
                    viewModel.MarkedLines.Select(m => (m.Document, m.Index)).ToArray());

                // Unmark one line in docA.
                docA.MarkedLines.Remove(5);

                CollectionAssert.AreEqual(
                    new[] { (docA, 2), (docA, 10), (docB, 1), (docB, 7) },
                    viewModel.MarkedLines.Select(m => (m.Document, m.Index)).ToArray());

                // Remove docA from documents collection; its entries must be pruned.
                documents.Remove(docA);

                Assert.IsTrue(viewModel.HaveMarkedLines);
                CollectionAssert.AreEqual(
                    new[] { (docB, 1), (docB, 7) },
                    viewModel.MarkedLines.Select(m => (m.Document, m.Index)).ToArray());

                // Remove docB; flat collection becomes empty.
                documents.Remove(docB);

                Assert.IsFalse(viewModel.HaveMarkedLines);
                Assert.AreEqual(0, viewModel.MarkedLines.Count);
            }
            finally
            {
                DeleteIfExists(pathA);
                DeleteIfExists(pathB);
            }
        }

        [TestMethod]
        public void MarkingInOneDocumentDoesNotReadOtherDocument()
        {
            var linesA = Enumerable.Range(0, 20).Select(i => $"DocA Line {i:D2}").ToArray();
            var linesB = Enumerable.Range(0, 20).Select(i => $"DocB Line {i:D2}").ToArray();
            var contentA = string.Join("\r\n", linesA) + "\r\n";
            var contentB = string.Join("\r\n", linesB) + "\r\n";
            var pathA = CreateTempLogFile(contentA);
            var pathB = CreateTempLogFile(contentB);
            var docBStreamOpens = 0;

            try
            {
                using var logFileA = new LogFile(pathA, 0);
                using var logFileB = new LogFile(pathB, 0);
                using var docA = CreateDocumentViewModel(
                    logFileA,
                    linesA,
                    () => new MemoryStream(Encoding.UTF8.GetBytes(contentA)));
                using var docB = CreateDocumentViewModel(
                    logFileB,
                    linesB,
                    () => { ++docBStreamOpens; return new MemoryStream(Encoding.UTF8.GetBytes(contentB)); });

                var documents = new ObservableCollection<DocumentViewModel> { docA, docB };
                var viewModel = new MarkedLinesViewModel(documents);

                docA.MarkedLines.Add(1);
                docA.MarkedLines.Add(3);
                docA.MarkedLines.Remove(1);

                Assert.AreEqual(0, docBStreamOpens);
                CollectionAssert.AreEqual(
                    new[] { (docA, 3) },
                    viewModel.MarkedLines.Select(m => (m.Document, m.Index)).ToArray());
            }
            finally
            {
                DeleteIfExists(pathA);
                DeleteIfExists(pathB);
            }
        }

        private static DocumentViewModel CreateDocumentViewModel(
            LogFile logFile,
            string[] lines,
            Func<Stream> streamFactory)
        {
            var encoding = Encoding.UTF8;
            var lineIndex = BuildLineIndex(lines, encoding);
            var lineProvider = LineProvider.CreateForStream(lineIndex, streamFactory, encoding);
            var logModelFacade = new LogModelFacade(
                logFile, lineIndex: null!, lineProvider, lineParser: null!, indexer: null!, metaInformation: null!);
            var searchViewModel = new SearchViewModel(
                pattern => throw new NotSupportedException(), new SearchAutocompleteCache());

            return new DocumentViewModel(
                lineProvider,
                logModelFacade,
                logViewModel: null!,
                searchViewModel,
                new Selection(),
                new ColorSettings(new LogGrokCore.Colors.Configuration.ColorSettings()),
                new TransformationPerformer(Array.Empty<string>()));
        }

        private static ArrayLineIndex BuildLineIndex(string[] lines, Encoding encoding)
        {
            var entries = new (long offset, int length)[lines.Length];
            long offset = 0;
            for (var i = 0; i < lines.Length; i++)
            {
                var length = encoding.GetByteCount(lines[i]);
                entries[i] = (offset, length);
                offset += length + encoding.GetByteCount("\r\n");
            }

            return new ArrayLineIndex(entries);
        }

        private static string CreateTempLogFile(string content)
        {
            var directory = Path.Combine(Path.GetTempPath(), "LogGrokCoreTests");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".log");
            File.WriteAllText(path, content);
            return path;
        }

        private static void DeleteIfExists(string path)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        private sealed class ArrayLineIndex : ILineIndex
        {
            private readonly (long offset, int length)[] _entries;

            public ArrayLineIndex((long offset, int length)[] entries)
            {
                _entries = entries;
            }

            public int Count => _entries.Length;

            public (long offset, int length) GetLine(int index) => _entries[index];

            public void Fetch(int start, Span<(long offset, int length)> values)
            {
                _entries.AsSpan(start, values.Length).CopyTo(values);
            }
        }
    }
}
