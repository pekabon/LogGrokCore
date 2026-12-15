using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using LogGrokCore.Data;
using LogGrokCore.Data.Index;
using LogGrokCore.Data.Search;

namespace LogGrokCore.Data.Tests
{
    [TestClass]
    public class ShortReadTests
    {
        private const int BufferSize = 256;

        /// <summary>
        /// A stream that returns fewer bytes than requested at each read.
        /// </summary>
        private sealed class ShortReadStream : Stream
        {
            private readonly Stream _inner;
            private readonly int _maxBytesPerRead;

            public ShortReadStream(Stream inner, int maxBytesPerRead)
            {
                _inner = inner;
                _maxBytesPerRead = maxBytesPerRead;
            }

            public override bool CanRead => _inner.CanRead;

            public override bool CanSeek => _inner.CanSeek;

            public override bool CanWrite => _inner.CanWrite;

            public override long Length => _inner.Length;

            public override long Position
            {
                get => _inner.Position;
                set => _inner.Position = value;
            }

            public override void Flush()
            {
                _inner.Flush();
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                return _inner.Read(buffer, offset, Math.Min(count, _maxBytesPerRead));
            }

            public override long Seek(long offset, SeekOrigin origin)
            {
                return _inner.Seek(offset, origin);
            }

            public override void SetLength(long value)
            {
                _inner.SetLength(value);
            }

            public override void Write(byte[] buffer, int offset, int count)
            {
                _inner.Write(buffer, offset, count);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                    _inner.Dispose();
                base.Dispose(disposing);
            }
        }

        private sealed class TestTraceListener : TraceListener
        {
            public List<string> Messages { get; } = new();

            public override void Write(string? message)
            {
                if (message != null)
                    Messages.Add(message);
            }

            public override void WriteLine(string? message)
            {
                if (message != null)
                    Messages.Add(message);
            }
        }

        [TestMethod]
        public void LoadReadsWholeRangeWhenStreamReturnsOneBytePerRead()
        {
            CheckLoaderWithShortReads(1);
        }

        [TestMethod]
        public void LoadReadsWholeRangeWhenStreamReturnsSevenBytesPerRead()
        {
            CheckLoaderWithShortReads(7);
        }

        [TestMethod]
        public void LoadReadsWholeRangeWhenLongLineSpansGrownBuffers()
        {
            var header = Encoding.ASCII.GetBytes("header line\r\n");
            var longLine = Encoding.ASCII.GetBytes(new string('x', 1000) + "\r\n");
            var lastLine = Encoding.ASCII.GetBytes("last data line");
            var content = header.Concat(longLine).Concat(lastLine).ToArray();
            CheckLoader(content, 3, new long[] { 0, 13, 1015 });
        }

        private void CheckLoaderWithShortReads(int maxBytesPerRead)
        {
            var header = Encoding.ASCII.GetBytes("header line\r\n");
            var firstLine = Encoding.ASCII.GetBytes("first data line\r\n");
            var secondLine = Encoding.ASCII.GetBytes("second data line\r\n");
            var lastLine = Encoding.ASCII.GetBytes("last data line");
            var content = header.Concat(firstLine).Concat(secondLine).Concat(lastLine).ToArray();
            CheckLoader(content, maxBytesPerRead, new long[] { 0, 13, 30, 48 });
        }

        private void CheckLoader(byte[] content, int maxBytesPerRead, long[] expectedLineOffsets)
        {
            var lineIndex = new LineIndexMock();
            var dataConsumer = new LineDataConsumerMock(lineIndex);
            var loader = new LoaderImpl(BufferSize, dataConsumer);
            using var stream = new ShortReadStream(new MemoryStream(content), maxBytesPerRead);

            loader.Load(stream, Encoding.ASCII.GetBytes("\r").AsSpan(),
                Encoding.ASCII.GetBytes("\n").AsSpan(), CancellationToken.None);

            // The loader reads the whole requested range in spite of the short reads.
            Assert.AreEqual(content.Length, dataConsumer.TotalBytesRead);
            CollectionAssert.AreEqual(expectedLineOffsets, dataConsumer.LineOffsets);
        }

        [TestMethod]
        public async Task PipelineFailsWhenSearchChunkIsTooLarge()
        {
            var content = Encoding.ASCII.GetBytes("first line\r\nsecond line\r\n");
            var path = CreateTempFile(content);
            try
            {
                var lineIndex = new LineIndex();
                // The line offsets stay exact in the line index (the delta from the first
                // value of the leaf fits an int). The chunk size is int.MaxValue + 11
                // bytes: it does not fit an int.
                lineIndex.Add(0);
                lineIndex.Add(int.MaxValue);
                lineIndex.Finish(11);

                using var logFile = new LogFile(path, 0);
                var metaInformation = LogMetaInformation.CreateTextFileMetaInformation();
                var logModelFacade = new LogModelFacade(
                    logFile,
                    lineIndex,
                    new LineProvider(lineIndex, logFile),
                    new RegexBasedLineParser(metaInformation),
                    new Indexer(),
                    metaInformation);
                var pipeline = new Pipeline(new Regex("first"), logModelFacade);
                var searchIndexer = new SubIndexer(
                    new ConcurrentDictionary<IndexKey, IndexKeyNum>(),
                    new ConcurrentDictionary<IndexKeyNum, IndexKey>());

                var listener = new TestTraceListener();
                Trace.Listeners.Add(listener);
                try
                {
                    var progress = new LogGrokCore.Data.Search.Search.Progress();
                    await pipeline.StartSearch(searchIndexer, new SearchLineIndex(lineIndex),
                        progress, CancellationToken.None);
                }
                finally
                {
                    Trace.Listeners.Remove(listener);
                }

                // The chunk that does not fit an int stops the search. No silent truncation.
                Assert.IsTrue(
                    listener.Messages.Any(m => m.Contains("is too large")),
                    "The search pipeline gave no error for the too large chunk.");
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static string CreateTempFile(byte[] content)
        {
            var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            File.WriteAllBytes(path, content);
            return path;
        }
    }
}
