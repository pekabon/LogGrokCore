using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using LogGrokCore.Data;
using LogGrokCore.Data.Index;
using LogGrokCore.Data.Monikers;
using LogGrokCore.Data.Search;
using Progress = LogGrokCore.Data.Search.Search.Progress;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Data.Tests
{
    [TestClass]
    public class LoaderTests
    {
        private const int LineSize = 16;
        private const int LoadLineCount = 100000;
        private const int SearchLineCount = 500000;
        private const string SearchPattern = "ERROR";
        private static readonly TimeSpan CompletionTimeout = TimeSpan.FromSeconds(30);

        // The positive anchor: a load without errors
        // calls CompleteAdding with the total count of bytes and the offsets of all lines.
        [TestMethod]
        public void LoadCompletesAndCallsCompleteAddingWithTotalBytes()
        {
            var content = CreateLoadContent(LoadLineCount);
            var path = CreateTempFile(content);
            try
            {
                var (facade, _) = CreateFacade(path);
                var consumer = new LineDataConsumerMock(new LineIndexMock());
                using (var loader = new Loader(facade.LogFile, consumer, NullLogger.Instance, facade))
                {
                    Assert.IsTrue(SpinUntil(() => consumer.TotalBytesRead.HasValue, CompletionTimeout),
                        "The load did not complete in time.");
                }

                Assert.AreEqual((long)content.Length, consumer.TotalBytesRead.GetValueOrDefault());
                Assert.AreEqual(LoadLineCount, consumer.AddLineDataCalls);
                Assert.AreEqual(0L, consumer.LineOffsets[0]);
                Assert.AreEqual((long)LineSize, consumer.LineOffsets[1]);
                Assert.IsFalse(facade.IsLoadFailed);
                Assert.IsNull(facade.LoadException);
            }
            finally
            {
                File.Delete(path);
            }
        }

        // A dispose during a load cancels the consumer and returns in bounded time.
        [TestMethod]
        public void DisposeDuringLoadCancelsTheConsumer()
        {
            var content = CreateLoadContent(LoadLineCount * 8);
            var path = CreateTempFile(content);
            try
            {
                var (facade, _) = CreateFacade(path);
                var consumer = new LineDataConsumerMock(new LineIndexMock());
                var loader = new Loader(facade.LogFile, consumer, NullLogger.Instance, facade);
                try
                {
                    var stopwatch = Stopwatch.StartNew();
                    loader.Dispose();
                    stopwatch.Stop();

                    Assert.IsFalse(loader.IsLoading);
                    Assert.IsTrue(consumer.IsCancelled);
                    Assert.IsTrue(stopwatch.Elapsed < TimeSpan.FromSeconds(10),
                        $"Dispose took too long: {stopwatch.Elapsed}.");
                }
                finally
                {
                    loader.Dispose();
                }
            }
            finally
            {
                File.Delete(path);
            }
        }

        // A read error during a load sets LoadException and cancels the consumer.
        // IsLoaded stays false.
        [TestMethod]
        public void ReadErrorDuringLoadSetsLoadException()
        {
            var path = CreateTempFile(CreateLoadContent(LoadLineCount));
            try
            {
                var (facade, _) = CreateFacade(path);
                var consumer = new LineDataConsumerMock(new LineIndexMock());
                using var lockHandle = new FileStream(
                    path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                lockHandle.Lock(0, facade.LogFile.FileSize);
                using (var loader = new Loader(facade.LogFile, consumer, NullLogger.Instance, facade))
                {
                    Assert.IsTrue(SpinUntil(() => facade.IsLoadFailed, CompletionTimeout),
                        "The load did not fail in time.");

                    Assert.IsInstanceOfType(facade.LoadException, typeof(IOException));
                    Assert.IsFalse(facade.IsLoaded);
                    Assert.IsTrue(consumer.IsCancelled);
                }
            }
            finally
            {
                File.Delete(path);
            }
        }

        // The positive anchor: the search without a cancel and without a failure
        // completes and finds every second line.
        [TestMethod]
        public async Task SearchCompletesAndFindsMatches()
        {
            var content = CreateSearchContent(SearchLineCount, out var lineOffsets, out var expectedMatches);
            var path = CreateTempFile(content);
            try
            {
                var (facade, lineIndex) = CreateSearchFacade(path, lineOffsets, populateIndexerKeys: true);
                var searchLineIndex = await RunSearchToEnd(facade, lineIndex);
                Assert.AreEqual(expectedMatches, searchLineIndex.Count);
            }
            finally
            {
                File.Delete(path);
            }
        }

        // A cancel of the search completes the task and stops the search results.
        [TestMethod]
        public async Task SearchCancelCompletesTheTask()
        {
            var content = CreateSearchContent(SearchLineCount, out var lineOffsets, out var expectedMatches);
            var path = CreateTempFile(content);
            try
            {
                var (facade, lineIndex) = CreateSearchFacade(path, lineOffsets, populateIndexerKeys: true);
                var searchLineIndex = new SearchLineIndex(lineIndex);
                var subIndexer = facade.Indexer.CreateSubIndexer();
                var pipeline = new Pipeline(new Regex(SearchPattern), facade);
                using var cancellationTokenSource = new CancellationTokenSource();
                var task = pipeline.StartSearch(subIndexer, searchLineIndex, new Progress(),
                    cancellationTokenSource.Token);

                // cancel when the consumer of the search results is running
                Assert.IsTrue(SpinUntil(() => searchLineIndex.Count > 0, CompletionTimeout),
                    "The search did not produce results in time.");
                cancellationTokenSource.Cancel();

                var completed = await Task.WhenAny(task, Task.Delay(CompletionTimeout));
                Assert.AreSame(task, completed, "StartSearch did not complete after the cancel.");
                await task;
                Assert.IsTrue(searchLineIndex.Count < expectedMatches, "The cancel did not stop the search.");
            }
            finally
            {
                File.Delete(path);
            }
        }

        // A failure in a worker of the search completes the task.
        // The source indexer has no keys, so ProcessSearchResultsWorker fails on the first result.
        [TestMethod]
        public async Task SearchWorkerFailureCompletesTheTask()
        {
            var content = CreateSearchContent(SearchLineCount, out var lineOffsets, out var expectedMatches);
            var path = CreateTempFile(content);
            try
            {
                var (facade, lineIndex) = CreateSearchFacade(path, lineOffsets, populateIndexerKeys: false);
                var searchLineIndex = await RunSearchToEnd(facade, lineIndex);
                Assert.IsTrue(searchLineIndex.Count < expectedMatches, "The failure did not stop the search.");
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static async Task<SearchLineIndex> RunSearchToEnd(LogModelFacade facade, LineIndex lineIndex)
        {
            var searchLineIndex = new SearchLineIndex(lineIndex);
            var subIndexer = facade.Indexer.CreateSubIndexer();
            var pipeline = new Pipeline(new Regex(SearchPattern), facade);
            var task = pipeline.StartSearch(subIndexer, searchLineIndex, new Progress(), CancellationToken.None);
            var completed = await Task.WhenAny(task, Task.Delay(CompletionTimeout));
            Assert.AreSame(task, completed, "StartSearch did not complete in time.");
            await task;
            return searchLineIndex;
        }

        private static (LogModelFacade facade, LineIndex lineIndex) CreateFacade(string path)
        {
            var logFile = new LogFile(path, 0);
            var lineIndex = new LineIndex();
            var metaInformation = LogMetaInformation.CreateTextFileMetaInformation();
            var lineProvider = new LineProvider(lineIndex, logFile);
            var lineParser = new RegexBasedLineParser(metaInformation);
            var indexer = new Indexer();
            var facade = new LogModelFacade(logFile, lineIndex, lineProvider, lineParser, indexer, metaInformation);
            return (facade, lineIndex);
        }

        private static (LogModelFacade facade, LineIndex lineIndex) CreateSearchFacade(
            string path, long[] lineOffsets, bool populateIndexerKeys)
        {
            var (facade, lineIndex) = CreateFacade(path);
            for (var i = 0; i < lineOffsets.Length; i++)
                lineIndex.Add(lineOffsets[i]);
            lineIndex.Finish((int)(facade.LogFile.FileSize - lineOffsets[lineOffsets.Length - 1]));

            if (populateIndexerKeys)
            {
                // one key for each line: ProcessSearchResultsWorker reads a key by the line number
                for (var i = 0; i < lineOffsets.Length; i++)
                    facade.Indexer.Add(CreateIndexKey(), i);
            }

            return (facade, lineIndex);
        }

        private static IndexKey CreateIndexKey()
        {
            // the key buffer holds the line header of one component, then the payload
            const int componentCount = 1;
            var component = "keys";
            var headerChars = new char[LineMetaInformation.GetSizeChars(componentCount)];
            // the int values overlay the char pairs: line offset 0, start 0, length of the component
            headerChars[4] = (char)component.Length;
            var buffer = new string(headerChars) + component;
            return new IndexKey(buffer, 0, componentCount);
        }

        private static byte[] CreateSearchContent(int lineCount, out long[] lineOffsets, out int expectedMatches)
        {
            expectedMatches = (lineCount + 1) / 2;
            lineOffsets = new long[lineCount];
            var builder = new StringBuilder();
            var offset = 0L;
            for (var i = 0; i < lineCount; i++)
            {
                lineOffsets[i] = offset;
                builder.Append("line ").Append(i.ToString("D7"));
                offset += 12;
                if (i % 2 == 0)
                {
                    builder.Append(' ').Append(SearchPattern);
                    offset += 6;
                }

                builder.Append("\r\n");
                offset += 2;
            }

            return Encoding.UTF8.GetBytes(builder.ToString());
        }

        private static byte[] CreateLoadContent(int lineCount)
        {
            var builder = new StringBuilder();
            for (var i = 0; i < lineCount; i++)
            {
                builder.Append(i.ToString("D14")).Append("\r\n");
            }

            return Encoding.UTF8.GetBytes(builder.ToString());
        }

        private static string CreateTempFile(byte[] content)
        {
            var path = Path.Combine(Path.GetTempPath(),
                "LogGrokCoreTests_" + Guid.NewGuid().ToString("N") + ".log");
            File.WriteAllBytes(path, content);
            return path;
        }

        private static bool SpinUntil(Func<bool> condition, TimeSpan timeout)
        {
            var stopwatch = Stopwatch.StartNew();
            while (stopwatch.Elapsed < timeout)
            {
                if (condition())
                    return true;
                Thread.Sleep(10);
            }

            return condition();
        }
    }
}
