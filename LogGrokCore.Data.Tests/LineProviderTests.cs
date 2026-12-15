using System;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Data.Tests
{
    [TestClass]
    public class LineProviderTests
    {
        [TestMethod]
        public void FetchReadsRangesAfterFileIsRenamedAndDeleted()
        {
            var lines = Enumerable.Range(0, 100)
                .Select(i => $"Line {i:D3}: payload for rename and delete test")
                .ToArray();
            var content = string.Join("\r\n", lines) + "\r\n";
            var bytes = Encoding.UTF8.GetBytes(content);
            var originalPath = CreateTempFile(bytes);
            var renamedPath = originalPath + ".renamed";

            try
            {
                using var logFile = new LogFile(originalPath, 0);
                var lineIndex = BuildLineIndex(lines, Encoding.UTF8, "\r\n");
                var provider = new LineProvider(lineIndex, logFile);

                File.Move(originalPath, renamedPath);
                File.Delete(renamedPath);
                Assert.IsFalse(File.Exists(originalPath));
                Assert.IsFalse(File.Exists(renamedPath));

                var firstRange = new (int, string)[10];
                provider.Fetch(0, firstRange);
                Assert.IsFalse(provider.IsReadFailed);
                Assert.IsNull(provider.ReadException);
                for (var i = 0; i < firstRange.Length; i++)
                {
                    Assert.AreEqual((i, lines[i]), firstRange[i]);
                }

                var middleRange = new (int, string)[15];
                provider.Fetch(50, middleRange);
                Assert.IsFalse(provider.IsReadFailed);
                for (var i = 0; i < middleRange.Length; i++)
                {
                    Assert.AreEqual((50 + i, lines[50 + i]), middleRange[i]);
                }
            }
            finally
            {
                DeleteIfExists(originalPath);
                DeleteIfExists(renamedPath);
            }
        }

        [TestMethod]
        public void FetchPageDoesNotOpenFile()
        {
            var lines = Enumerable.Range(0, 50)
                .Select(i => $"Page line {i:D2}: content")
                .ToArray();
            var content = string.Join("\r\n", lines) + "\r\n";
            var bytes = Encoding.UTF8.GetBytes(content);
            var path = CreateTempFile(bytes);

            try
            {
                using var logFile = new LogFile(path, 0);
                var lineIndex = BuildLineIndex(lines, Encoding.UTF8, "\r\n");
                var provider = new LineProvider(lineIndex, logFile);

                // Delete the file so any open-by-path during Fetch would fail with FileNotFoundException.
                File.Delete(path);
                Assert.IsFalse(File.Exists(path));

                var page = new (int, string)[20];
                provider.Fetch(10, page);

                Assert.IsFalse(provider.IsReadFailed);
                Assert.IsNull(provider.ReadException);
                for (var i = 0; i < page.Length; i++)
                {
                    Assert.AreEqual((10 + i, lines[10 + i]), page[i]);
                }
            }
            finally
            {
                DeleteIfExists(path);
            }
        }

        [TestMethod]
        public void FetchHandlesShortReadsUntilRequestedRangeIsComplete()
        {
            var lines = new[]
            {
                "First line with enough bytes to require multiple short reads",
                "Second line also split across several short read calls",
                "Third line at the end of the requested range"
            };
            var content = string.Join("\n", lines) + "\n";
            var bytes = Encoding.UTF8.GetBytes(content);
            var lineIndex = BuildLineIndex(lines, Encoding.UTF8, "\n");

            var provider = LineProvider.CreateForStream(
                lineIndex,
                () => new ShortReadStream(bytes, maxBytesPerRead: 3),
                Encoding.UTF8);

            var values = new (int, string)[lines.Length];
            provider.Fetch(0, values);

            Assert.IsFalse(provider.IsReadFailed);
            Assert.IsNull(provider.ReadException);
            for (var i = 0; i < lines.Length; i++)
            {
                Assert.AreEqual((i, lines[i]), values[i]);
            }
        }

        [TestMethod]
        public void FetchSetsReadErrorWhenRangeSizeOverflowsInt()
        {
            var entries = new (long offset, int length)[]
            {
                (0, 10),
                ((long)int.MaxValue + 100, 10)
            };
            var lineIndex = new ArrayLineIndex(entries);
            var provider = LineProvider.CreateForStream(
                lineIndex,
                () => new MemoryStream(Array.Empty<byte>()),
                Encoding.UTF8);

            var values = new (int, string)[2];
            provider.Fetch(0, values);

            Assert.IsTrue(provider.IsReadFailed);
            Assert.IsInstanceOfType(provider.ReadException, typeof(OverflowException));
            Assert.AreEqual((0, string.Empty), values[0]);
            Assert.AreEqual((1, string.Empty), values[1]);
        }

        [TestMethod]
        public void FetchSetsReadErrorInsteadOfThrowingOnLockedFile()
        {
            var lines = Enumerable.Range(0, 10)
                .Select(i => $"Locked line {i:D2}: data")
                .ToArray();
            var content = string.Join("\r\n", lines) + "\r\n";
            var bytes = Encoding.UTF8.GetBytes(content);
            var path = CreateTempFile(bytes);

            try
            {
                using var logFile = new LogFile(path, 0);
                var lineIndex = BuildLineIndex(lines, Encoding.UTF8, "\r\n");
                var provider = new LineProvider(lineIndex, logFile);

                using var lockStream = new FileStream(
                    path,
                    FileMode.Open,
                    FileAccess.ReadWrite,
                    FileShare.ReadWrite | FileShare.Delete);
                lockStream.Lock(0, bytes.Length);
                try
                {
                    var values = new (int, string)[5];
                    provider.Fetch(0, values);

                    Assert.IsTrue(provider.IsReadFailed);
                    Assert.IsInstanceOfType(provider.ReadException, typeof(IOException));
                    for (var i = 0; i < values.Length; i++)
                    {
                        Assert.AreEqual((i, string.Empty), values[i]);
                    }
                }
                finally
                {
                    lockStream.Unlock(0, bytes.Length);
                }
            }
            finally
            {
                DeleteIfExists(path);
            }
        }

        [TestMethod]
        public void FetchSetsReadErrorInsteadOfThrowingOnDisposedLogFile()
        {
            var lines = new[] { "Line 0", "Line 1" };
            var content = string.Join("\r\n", lines) + "\r\n";
            var bytes = Encoding.UTF8.GetBytes(content);
            var path = CreateTempFile(bytes);

            try
            {
                var logFile = new LogFile(path, 0);
                var lineIndex = BuildLineIndex(lines, Encoding.UTF8, "\r\n");
                var provider = new LineProvider(lineIndex, logFile);
                logFile.Dispose();

                var values = new (int, string)[2];
                provider.Fetch(0, values);

                Assert.IsTrue(provider.IsReadFailed);
                Assert.IsInstanceOfType(provider.ReadException, typeof(ObjectDisposedException));
                Assert.AreEqual((0, string.Empty), values[0]);
                Assert.AreEqual((1, string.Empty), values[1]);
            }
            finally
            {
                DeleteIfExists(path);
            }
        }

        private static ArrayLineIndex BuildLineIndex(string[] lines, Encoding encoding, string separator)
        {
            var entries = new (long offset, int length)[lines.Length];
            var separatorLength = encoding.GetByteCount(separator);
            long offset = 0;
            for (var i = 0; i < lines.Length; i++)
            {
                var length = encoding.GetByteCount(lines[i]);
                entries[i] = (offset, length);
                offset += length + separatorLength;
            }

            return new ArrayLineIndex(entries);
        }

        private static string CreateTempFile(byte[] content)
        {
            var path = Path.Combine(Path.GetTempPath(),
                "LogGrokCoreLineProviderTests_" + Guid.NewGuid().ToString("N") + ".log");
            File.WriteAllBytes(path, content);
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

        private sealed class ShortReadStream : MemoryStream
        {
            private readonly int _maxBytesPerRead;

            public ShortReadStream(byte[] buffer, int maxBytesPerRead)
                : base(buffer, writable: false)
            {
                _maxBytesPerRead = maxBytesPerRead;
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                return base.Read(buffer, offset, Math.Min(count, _maxBytesPerRead));
            }

            public override int Read(Span<byte> buffer)
            {
                var limited = buffer.Length > _maxBytesPerRead
                    ? buffer.Slice(0, _maxBytesPerRead)
                    : buffer;
                return base.Read(limited);
            }
        }
    }
}
