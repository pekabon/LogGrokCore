using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using LogGrokCore.Colors;
using LogGrokCore.Controls;
using LogGrokCore.Data;
using LogGrokCore.Data.Virtualization;
using LogGrokCore.Search;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Tests
{
    [TestClass]
    public class MarkedLineRangesTests
    {
        [TestMethod]
        public void ContiguousMarkedLinesCostOneFetchCall()
        {
            var lineProvider = new FetchCountingLineProviderStub(lineCount: 200);
            var markedLines = new Selection();
            foreach (var lineNumber in Enumerable.Range(50, 100))
                markedLines.Add(lineNumber);

            var target = new ObservableCollection<(int number, string text)>();
            DocumentViewModel.RebuildMarkedLineViewModels(
                target, markedLines, lineProvider, CreateTransformationPerformer());

            Assert.AreEqual(1, lineProvider.FetchCallCount);
            Assert.AreEqual(100, target.Count);
            Assert.AreEqual((50, "Line 50"), target[0]);
            Assert.AreEqual((149, "Line 149"), target[99]);
        }

        [TestMethod]
        public void DisjointMarkedLinesCostOneFetchCallPerRange()
        {
            var lineProvider = new FetchCountingLineProviderStub(lineCount: 300);
            var markedLines = new Selection();
            foreach (var lineNumber in new[] { 10, 2, 0, 1, 200, 201, 100 })
                markedLines.Add(lineNumber);

            var target = new ObservableCollection<(int number, string text)>();
            DocumentViewModel.RebuildMarkedLineViewModels(
                target, markedLines, lineProvider, CreateTransformationPerformer());

            // Sorted lines 0, 1, 2, 10, 100, 200, 201 merge into ranges 0..2, 10, 100, 200..201.
            Assert.AreEqual(4, lineProvider.FetchCallCount);
            Assert.AreEqual(7, target.Count);
            Assert.AreEqual((10, "Line 10"), target[3]);
            Assert.AreEqual((100, "Line 100"), target[4]);
            Assert.AreEqual((201, "Line 201"), target[6]);
        }

        [TestMethod]
        public void NoMarkedLinesProduceEmptyCollectionWithoutFetch()
        {
            var lineProvider = new FetchCountingLineProviderStub(lineCount: 100);
            var markedLines = new Selection();

            var target = new ObservableCollection<(int number, string text)>();
            DocumentViewModel.RebuildMarkedLineViewModels(
                target, markedLines, lineProvider, CreateTransformationPerformer());

            Assert.AreEqual(0, lineProvider.FetchCallCount);
            Assert.AreEqual(0, target.Count);
        }

        [TestMethod]
        public void AccessBetweenMarkingChangesPerformsNoRead()
        {
            var lines = Enumerable.Range(0, 200).Select(i => $"Line {i:D3}").ToArray();
            var content = string.Join("\r\n", lines) + "\r\n";
            var path = CreateTempLogFile(content);
            var streamOpenCount = 0;
            try
            {
                using var logFile = new LogFile(path, 0);
                using var documentViewModel = CreateDocumentViewModel(
                    logFile,
                    lines,
                    () => { ++streamOpenCount; return new MemoryStream(Encoding.UTF8.GetBytes(content)); });

                for (var lineNumber = 50; lineNumber < 150; lineNumber++)
                    documentViewModel.MarkedLines.Add(lineNumber);

                var models = documentViewModel.MarkedLineViewModels;
                Assert.AreEqual(100, models.Count);
                Assert.AreEqual((50, "Line 050"), models[0]);

                // The rebuild merges 100 contiguous lines into one range: one read, not 100.
                Assert.AreEqual(1, streamOpenCount);

                _ = documentViewModel.MarkedLineViewModels;
                _ = documentViewModel.MarkedLineViewModels;

                // Accesses between marking changes reuse the collection: no new read.
                Assert.AreEqual(1, streamOpenCount);
            }
            finally
            {
                DeleteIfExists(path);
            }
        }

        private static TransformationPerformer CreateTransformationPerformer()
        {
            return new TransformationPerformer(Array.Empty<string>());
        }

        private static DocumentViewModel CreateDocumentViewModel(
            LogFile logFile,
            string[] lines,
            Func<Stream> streamFactory)
        {
            var encoding = Encoding.UTF8;
            var lineIndex = BuildLineIndex(lines, encoding);
            var lineProvider = LineProvider.CreateForStream(lineIndex, streamFactory, encoding);
            // The facade is a parameter bag: the constructor of DocumentViewModel
            // reads only LogFile.FilePath, the line index stays null.
            var logModelFacade = new LogModelFacade(
                logFile, lineIndex: null!, lineProvider, lineParser: null!, indexer: null!, metaInformation: null!);
            var searchViewModel = new SearchViewModel(
                pattern => throw new NotSupportedException(), new SearchAutocompleteCache());

            // LogViewModel stays null: the constructor only stores it,
            // the marked lines logic does not touch it.
            return new DocumentViewModel(
                lineProvider,
                logModelFacade,
                logViewModel: null!,
                searchViewModel,
                new Selection(),
                new ColorSettings(new LogGrokCore.Colors.Configuration.ColorSettings()),
                CreateTransformationPerformer());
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

        private sealed class FetchCountingLineProviderStub : IItemProvider<(int, string)>
        {
            private readonly int _lineCount;

            public FetchCountingLineProviderStub(int lineCount)
            {
                _lineCount = lineCount;
            }

            public int FetchCallCount { get; private set; }

            public int Count => _lineCount;

            public void Fetch(int start, Span<(int, string)> values)
            {
                ++FetchCallCount;
                for (var index = 0; index < values.Length; index++)
                {
                    values[index] = (start + index, $"Line {start + index}");
                }
            }
        }
    }
}
