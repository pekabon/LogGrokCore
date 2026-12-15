using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Data.Tests
{
    [TestClass]
    public class LogFileHandleTests
    {
        [TestMethod]
        public void CanReadAfterFileIsRenamedAndDeleted()
        {
            var expectedText = string.Concat(
                Enumerable.Range(0, 500).Select(i => $"Line {i:D4}: payload data for handle persistence test\r\n"));
            var expectedBytes = Encoding.UTF8.GetBytes(expectedText);
            var originalPath = CreateTempFile(expectedBytes);
            var renamedPath = originalPath + ".renamed";

            try
            {
                using var logFile = new LogFile(originalPath, 0);
                Assert.AreEqual(expectedBytes.Length, logFile.FileSize);

                File.Move(originalPath, renamedPath);
                File.Delete(renamedPath);
                Assert.IsFalse(File.Exists(originalPath));
                Assert.IsFalse(File.Exists(renamedPath));

                // Encoding detection must also read through the owned handle.
                Assert.AreEqual("utf-8", logFile.Encoding.WebName);

                var sequentialBytes = ReadAll(logFile.OpenForSequentialRead());
                CollectionAssert.AreEqual(expectedBytes, sequentialBytes);
            }
            finally
            {
                DeleteIfExists(originalPath);
                DeleteIfExists(renamedPath);
            }
        }

        [TestMethod]
        public void CanReadMaskedFileAfterRenameAndDelete()
        {
            const byte mask = 0x5A;
            var expectedText = string.Concat(
                Enumerable.Range(0, 300).Select(i => $"Masked line {i:D3}: abcdefghijklmnopqrstuvwxyz\r\n"));
            var expectedBytes = Encoding.UTF8.GetBytes(expectedText);
            var maskedBytes = expectedBytes.Select(b => (byte)(b ^ mask)).ToArray();

            var originalPath = CreateTempFile(maskedBytes);
            var renamedPath = originalPath + ".renamed";

            try
            {
                using var logFile = new LogFile(originalPath, mask);
                File.Move(originalPath, renamedPath);
                File.Delete(renamedPath);

                Assert.AreEqual("utf-8", logFile.Encoding.WebName);

                var arrayRead = ReadAll(logFile.OpenForSequentialRead());
                CollectionAssert.AreEqual(expectedBytes, arrayRead);

                // Exercise Read(Span<byte>) with unaligned slices.
                using var spanStream = logFile.OpenForSequentialRead();
                var buffer = new byte[expectedBytes.Length + 7];
                var totalRead = 0;
                while (totalRead < expectedBytes.Length)
                {
                    var chunkSize = Math.Min(37, expectedBytes.Length - totalRead);
                    var slice = buffer.AsSpan(3 + totalRead, chunkSize);
                    var read = spanStream.Read(slice);
                    Assert.IsTrue(read > 0);
                    totalRead += read;
                }

                Assert.AreEqual(0, spanStream.Read(buffer.AsSpan(0, 16)));
                CollectionAssert.AreEqual(expectedBytes, buffer.AsSpan(3, expectedBytes.Length).ToArray());
            }
            finally
            {
                DeleteIfExists(originalPath);
                DeleteIfExists(renamedPath);
            }
        }

        [TestMethod]
        public void InterleavedReadersKeepIndependentPositions()
        {
            var data = CreatePatternBytes(16384);
            var path = CreateTempFile(data);

            try
            {
                using var logFile = new LogFile(path, 0);
                using var first = logFile.OpenForSequentialRead();
                using var second = logFile.OpenForSequentialRead();

                Assert.AreEqual(100, first.Seek(100, SeekOrigin.Begin));
                Assert.AreEqual(5000, second.Seek(5000, SeekOrigin.Begin));

                var firstPart1 = new byte[50];
                var secondPart1 = new byte[75];
                Assert.AreEqual(50, first.Read(firstPart1, 0, firstPart1.Length));
                Assert.AreEqual(75, second.Read(secondPart1, 0, secondPart1.Length));

                Assert.AreEqual(150, first.Position);
                Assert.AreEqual(5075, second.Position);

                var firstPart2 = new byte[50];
                var secondPart2 = new byte[75];
                Assert.AreEqual(50, first.Read(firstPart2.AsSpan()));
                Assert.AreEqual(75, second.Read(secondPart2.AsSpan()));

                CollectionAssert.AreEqual(data.AsSpan(100, 50).ToArray(), firstPart1);
                CollectionAssert.AreEqual(data.AsSpan(150, 50).ToArray(), firstPart2);
                CollectionAssert.AreEqual(data.AsSpan(5000, 75).ToArray(), secondPart1);
                CollectionAssert.AreEqual(data.AsSpan(5075, 75).ToArray(), secondPart2);
            }
            finally
            {
                DeleteIfExists(path);
            }
        }

        [TestMethod]
        public void ConcurrentReadersDoNotInterfereWithEachOther()
        {
            RunConcurrentReadersCheck(xorMask: 0);
            RunConcurrentReadersCheck(xorMask: 0xA5);
        }

        [TestMethod]
        public void DisposeReleasesFileHandle()
        {
            var data = Encoding.UTF8.GetBytes("hello\r\nworld\r\n");
            var path = CreateTempFile(data);

            try
            {
                var logFile = new LogFile(path, 0);

                // While LogFile is open, an exclusive open must fail due to the active handle.
                Assert.ThrowsException<IOException>(() =>
                {
                    using var _ = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                });

                logFile.Dispose();
                logFile.Dispose(); // Idempotent.

                // After Dispose, no handle remains: exclusive open, delete, and recreate all succeed.
                using (var exclusive = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    Assert.AreEqual(data.Length, exclusive.Length);
                }

                File.Delete(path);
                Assert.IsFalse(File.Exists(path));

                File.WriteAllBytes(path, data);
                Assert.IsTrue(File.Exists(path));
            }
            finally
            {
                DeleteIfExists(path);
            }
        }

        [TestMethod]
        public void DisposingReaderStreamDoesNotReleaseOwnedHandle()
        {
            var data = Encoding.UTF8.GetBytes("still open after reader dispose\r\n");
            var path = CreateTempFile(data);

            try
            {
                using var logFile = new LogFile(path, 0);
                using (var s1 = logFile.OpenForSequentialRead())
                {
                    Assert.AreEqual(data.Length, s1.Length);
                }

                using (var s2 = logFile.OpenForSequentialRead())
                {
                    Assert.AreEqual(data.Length, s2.Length);
                }

                Assert.ThrowsException<IOException>(() =>
                {
                    using var _ = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                });

                File.Delete(path);
                CollectionAssert.AreEqual(data, ReadAll(logFile.OpenForSequentialRead()));
            }
            finally
            {
                DeleteIfExists(path);
            }
        }

        [TestMethod]
        public void DisposedLogFileThrowsObjectDisposedException()
        {
            var data = Encoding.UTF8.GetBytes("dispose check\r\n");
            var path = CreateTempFile(data);

            try
            {
                var logFile = new LogFile(path, 0);
                using var existingStream = logFile.OpenForSequentialRead();
                logFile.Dispose();

                Assert.ThrowsException<ObjectDisposedException>(() => logFile.OpenForSequentialRead());

                var buffer = new byte[16];
                Assert.ThrowsException<ObjectDisposedException>(() => existingStream.Read(buffer, 0, buffer.Length));
                Assert.ThrowsException<ObjectDisposedException>(() => existingStream.Read(buffer.AsSpan()));
            }
            finally
            {
                DeleteIfExists(path);
            }
        }

        [TestMethod]
        public void SeekAndPositionSemanticsMatchReadOnlyStream()
        {
            var data = CreatePatternBytes(1024);
            var path = CreateTempFile(data);

            try
            {
                using var logFile = new LogFile(path, 0);
                using var stream = logFile.OpenForSequentialRead();

                Assert.IsTrue(stream.CanRead);
                Assert.IsTrue(stream.CanSeek);
                Assert.IsFalse(stream.CanWrite);
                Assert.AreEqual(data.Length, stream.Length);
                Assert.AreEqual(0, stream.Position);
                Assert.AreEqual(data[0], stream.ReadByte());
                Assert.AreEqual(1, stream.Position);

                Assert.AreEqual(100, stream.Seek(100, SeekOrigin.Begin));
                Assert.AreEqual(120, stream.Seek(20, SeekOrigin.Current));
                Assert.AreEqual(data.Length - 10, stream.Seek(-10, SeekOrigin.End));

                var tail = new byte[32];
                Assert.AreEqual(10, stream.Read(tail, 0, tail.Length));
                CollectionAssert.AreEqual(data.AsSpan(data.Length - 10, 10).ToArray(), tail.AsSpan(0, 10).ToArray());

                Assert.AreEqual(0, stream.Read(tail, 0, tail.Length));
                Assert.AreEqual(-1, stream.ReadByte());

                stream.Position = data.Length + 100;
                Assert.AreEqual(0, stream.Read(tail.AsSpan()));

                Assert.ThrowsException<IOException>(() => stream.Seek(-1, SeekOrigin.Begin));
                Assert.ThrowsException<ArgumentOutOfRangeException>(() => stream.Position = -1);
                Assert.ThrowsException<NotSupportedException>(() => stream.Write(tail, 0, 1));
                Assert.ThrowsException<NotSupportedException>(() => stream.SetLength(0));
            }
            finally
            {
                DeleteIfExists(path);
            }
        }

        private static void RunConcurrentReadersCheck(byte xorMask)
        {
            var plain = CreatePatternBytes(65536);
            var diskBytes = xorMask == 0 ? plain : plain.Select(b => (byte)(b ^ xorMask)).ToArray();
            var path = CreateTempFile(diskBytes);

            try
            {
                using var logFile = new LogFile(path, xorMask);
                const int readerCount = 8;
                const int iterations = 200;
                using var barrier = new Barrier(readerCount);

                var tasks = Enumerable.Range(0, readerCount).Select(readerIndex => Task.Run(() =>
                {
                    using var stream = logFile.OpenForSequentialRead();
                    var buffer = new byte[257];
                    barrier.SignalAndWait();

                    for (var i = 0; i < iterations; i++)
                    {
                        var offset = ((readerIndex * 7919) + (i * 313)) % (plain.Length - buffer.Length);
                        Assert.AreEqual(offset, stream.Seek(offset, SeekOrigin.Begin));
                        var read = stream.Read(buffer.AsSpan());
                        Assert.AreEqual(buffer.Length, read);
                        Assert.AreEqual(offset + read, stream.Position);

                        var expected = plain.AsSpan(offset, read);
                        if (!buffer.AsSpan(0, read).SequenceEqual(expected))
                        {
                            Assert.Fail($"Reader {readerIndex} mismatch at iteration {i}, offset {offset}.");
                        }
                    }
                })).ToArray();

                Task.WaitAll(tasks);
            }
            finally
            {
                DeleteIfExists(path);
            }
        }

        private static byte[] CreatePatternBytes(int length)
        {
            var bytes = new byte[length];
            for (var i = 0; i < length; i++)
            {
                bytes[i] = (byte)((i * 31 + 17) & 0xFF);
            }

            return bytes;
        }

        private static byte[] ReadAll(Stream stream)
        {
            using (stream)
            {
                using var memory = new MemoryStream();
                stream.CopyTo(memory);
                return memory.ToArray();
            }
        }

        private static string CreateTempFile(byte[] content)
        {
            var path = Path.Combine(Path.GetTempPath(),
                "LogGrokCoreHandleTests_" + Guid.NewGuid().ToString("N") + ".log");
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
    }
}
