using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Text;
using LogGrokCore.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Tests
{
    [TestClass]
    public class LogMetaInformationProviderTests
    {
        private static readonly LogFormat DefaultLogFormat = new()
        {
            Regex = @"^(?<Time>\d{4}-\d{2}-\d{2}\s[^\s]+)\s+(?<Level>[^\s]+)\s+(?<Thread>[^\s]+)\s+(?<Component>[^\s]+)\s+(?<Message>.*)",
            IndexedFields = new[] { "Level", "Thread", "Component" }
        };

        private static readonly LogFormat KlLogFormat = new()
        {
            Regex = @"^(?'Time'\d{2}\:\d{2}\:\d{2}\.\d{3})\t(?'Thread'0x[0-9a-fA-F]+)\t(?'Severity'\w+)\t(?:(?'Component'[^\t]+)?\t)?(?'Message'.*)",
            IndexedFields = new[] { "Thread", "Severity", "Component" }
        };

        private static readonly LogFormat LogGrokLogFormat = new()
        {
            Regex = @"^(?'Time'\d{2}\:\d{2}\:\d{2}\.\d{3})\t(?'Process'\d+)\t(?'Thread'0x[0-9a-fA-F]+)\t(?'Severity'\w+)\t(?'Component'[^\t]+\t)?(?'Message'.*)",
            IndexedFields = new[] { "Process", "Thread", "Severity", "Component" }
        };

        private readonly List<string> _tempFiles = new();

        [TestCleanup]
        public void Cleanup()
        {
            foreach (var file in _tempFiles)
            {
                if (File.Exists(file))
                {
                    File.Delete(file);
                }
            }

            _tempFiles.Clear();
        }

        [TestMethod]
        public void GetLogMetaInformation_MatchingLinesOnlyAfterLine100_ReturnsDefaultTextFormat()
        {
            var lines = new List<string>(300);
            for (var i = 0; i < 100; i++)
            {
                lines.Add($"plain header line {i}");
            }

            for (var i = 0; i < 200; i++)
            {
                lines.Add($"2024-01-01 12:00:00.000 INFO 1001 Worker message {i}");
            }

            var fileName = CreateTempFile(lines);

            var meta = LogMetaInformationProvider.GetLogMetaInformation(fileName, new[] { DefaultLogFormat });

            Assert.AreEqual(LogMetaInformation.CreateTextFileMetaInformation().LineRegex, meta.LineRegex);
        }

        [TestMethod]
        public void GetLogMetaInformation_MatchingLinesWithinFirst100Lines_Uses100LineProbeDenominator()
        {
            var lines = new List<string>(300);
            for (var i = 0; i < 6; i++)
            {
                lines.Add($"2024-01-01 12:00:00.000 INFO 1001 Worker message {i}");
            }

            for (var i = 0; i < 294; i++)
            {
                lines.Add($"plain continuation line {i}");
            }

            var fileName = CreateTempFile(lines);

            var meta = LogMetaInformationProvider.GetLogMetaInformation(fileName, new[] { DefaultLogFormat });

            Assert.AreEqual(DefaultLogFormat.Regex, meta.LineRegex);
        }

        [TestMethod]
        public void GetLogMetaInformation_MatchingLinesOnlyAfter64Kilobytes_ReturnsDefaultTextFormat()
        {
            var lines = new List<string>(60);
            var longPlainLine = new string('x', 8 * 1024);
            for (var i = 0; i < 10; i++)
            {
                lines.Add(longPlainLine);
            }

            for (var i = 0; i < 50; i++)
            {
                lines.Add($"2024-01-01 12:00:00.000 INFO 1001 Worker message {i}");
            }

            var fileName = CreateTempFile(lines);

            var meta = LogMetaInformationProvider.GetLogMetaInformation(fileName, new[] { DefaultLogFormat });

            Assert.AreEqual(LogMetaInformation.CreateTextFileMetaInformation().LineRegex, meta.LineRegex);
        }

        [TestMethod]
        public void GetLogMetaInformation_FileSmallerThanProbe_DetectsMatchingFormat()
        {
            var lines = new[]
            {
                "2024-01-01 12:00:00.000 INFO 1001 Worker startup",
                "2024-01-01 12:00:01.000 WARN 1001 Worker retrying",
                "2024-01-01 12:00:02.000 INFO 1001 Worker ready"
            };
            var fileName = CreateTempFile(lines);

            var meta = LogMetaInformationProvider.GetLogMetaInformation(fileName, new[] { DefaultLogFormat });

            Assert.AreEqual(DefaultLogFormat.Regex, meta.LineRegex);
        }

        [TestMethod]
        public void GetLogMetaInformation_EmptyFile_ReturnsDefaultTextFormat()
        {
            var fileName = CreateTempFile(Array.Empty<string>());

            var meta = LogMetaInformationProvider.GetLogMetaInformation(fileName, new[] { DefaultLogFormat });

            Assert.AreEqual(LogMetaInformation.CreateTextFileMetaInformation().LineRegex, meta.LineRegex);
        }

        [TestMethod]
        public void GetLogMetaInformation_DefaultLogFormatLines_DetectsDefaultFormat()
        {
            var lines = new List<string>(20);
            for (var i = 0; i < 20; i++)
            {
                lines.Add($"2024-01-01 12:00:{i:D2}.000 INFO 4242 Engine processed item {i}");
            }

            var fileName = CreateTempFile(lines);
            var formats = new[] { KlLogFormat, DefaultLogFormat, LogGrokLogFormat };

            var meta = LogMetaInformationProvider.GetLogMetaInformation(fileName, formats);

            Assert.AreEqual(DefaultLogFormat.Regex, meta.LineRegex);
            CollectionAssert.AreEqual(DefaultLogFormat.FieldNames, meta.FieldNames);
        }

        [TestMethod]
        public void GetLogMetaInformation_PlainTextFile_FallsBackToDefaultTextFormat()
        {
            var lines = new[]
            {
                "just some plain text",
                "without any structured log columns",
                "third plain line"
            };
            var fileName = CreateTempFile(lines);
            var formats = new[] { DefaultLogFormat, KlLogFormat, LogGrokLogFormat };

            var meta = LogMetaInformationProvider.GetLogMetaInformation(fileName, formats);

            var expected = LogMetaInformation.CreateTextFileMetaInformation();
            Assert.AreEqual(expected.LineRegex, meta.LineRegex);
            CollectionAssert.AreEqual(expected.FieldNames, meta.FieldNames);
        }

        [TestMethod]
        public void GetLogMetaInformation_FileExceedsProbeLines_ReturnsRentedBufferToPool()
        {
            var lines = new List<string>(300);
            for (var i = 0; i < 300; i++)
            {
                lines.Add($"2024-01-01 12:00:00.000 INFO 1001 Worker message {i}");
            }

            var fileName = CreateTempFile(lines);
            var pool = new TrackingArrayPool();

            var meta = LogMetaInformationProvider.GetLogMetaInformation(fileName, new[] { DefaultLogFormat }, pool);

            Assert.AreEqual(DefaultLogFormat.Regex, meta.LineRegex);
            Assert.AreEqual(1, pool.RentCount);
            Assert.AreEqual(1, pool.ReturnCount);
            Assert.AreEqual(0, pool.OutstandingCount);
            Assert.AreEqual(64 * 1024, pool.LastRequestedLength);
        }

        [TestMethod]
        public void GetLogMetaInformation_FileSmallerThanProbe_ReturnsRentedBufferToPool()
        {
            var lines = new[]
            {
                "2024-01-01 12:00:00.000 INFO 1001 Worker startup",
                "2024-01-01 12:00:01.000 INFO 1001 Worker ready"
            };
            var fileName = CreateTempFile(lines);
            var pool = new TrackingArrayPool();

            var meta = LogMetaInformationProvider.GetLogMetaInformation(fileName, new[] { DefaultLogFormat }, pool);

            Assert.AreEqual(DefaultLogFormat.Regex, meta.LineRegex);
            Assert.AreEqual(1, pool.RentCount);
            Assert.AreEqual(1, pool.ReturnCount);
            Assert.AreEqual(0, pool.OutstandingCount);
            Assert.AreEqual(64 * 1024, pool.LastRequestedLength);
        }

        [TestMethod]
        public void GetLogMetaInformation_MultipleXorMasks_ReturnsEveryRentedBufferToPool()
        {
            var lines = new List<string>(200);
            for (var i = 0; i < 200; i++)
            {
                lines.Add($"2024-01-01 12:00:00.000 INFO 1001 Worker message {i}");
            }

            var fileName = CreateTempFile(lines);
            var xoredFormat = new LogFormat
            {
                Regex = KlLogFormat.Regex,
                IndexedFields = KlLogFormat.IndexedFields,
                XorMask = 0xef
            };
            var pool = new TrackingArrayPool();

            var meta = LogMetaInformationProvider.GetLogMetaInformation(
                fileName,
                new[] { DefaultLogFormat, xoredFormat },
                pool);

            Assert.AreEqual(DefaultLogFormat.Regex, meta.LineRegex);
            Assert.AreEqual(2, pool.RentCount);
            Assert.AreEqual(2, pool.ReturnCount);
            Assert.AreEqual(0, pool.OutstandingCount);
        }

        [TestMethod]
        public void GetLogMetaInformation_PoolReturnsLargerBuffer_StillRespects64KilobyteLimit()
        {
            var lines = new List<string>(60);
            var longPlainLine = new string('x', 8 * 1024);
            for (var i = 0; i < 10; i++)
            {
                lines.Add(longPlainLine);
            }

            for (var i = 0; i < 50; i++)
            {
                lines.Add($"2024-01-01 12:00:00.000 INFO 1001 Worker message {i}");
            }

            var fileName = CreateTempFile(lines);
            var pool = new TrackingArrayPool(bufferSizeOverride: 128 * 1024);

            var meta = LogMetaInformationProvider.GetLogMetaInformation(fileName, new[] { DefaultLogFormat }, pool);

            Assert.AreEqual(LogMetaInformation.CreateTextFileMetaInformation().LineRegex, meta.LineRegex);
            Assert.AreEqual(0, pool.OutstandingCount);
        }

        private string CreateTempFile(IEnumerable<string> lines)
        {
            var path = Path.Combine(Path.GetTempPath(), $"LogGrokCore.Probe.{Guid.NewGuid():N}.log");
            _tempFiles.Add(path);

            using var writer = new StreamWriter(path, append: false, Encoding.UTF8);
            foreach (var line in lines)
            {
                writer.WriteLine(line);
            }

            return path;
        }

        private sealed class TrackingArrayPool : ArrayPool<byte>
        {
            private readonly int? _bufferSizeOverride;
            private readonly HashSet<byte[]> _rented = new(ReferenceEqualityComparer.Instance);

            public TrackingArrayPool(int? bufferSizeOverride = null)
            {
                _bufferSizeOverride = bufferSizeOverride;
            }

            public int RentCount { get; private set; }
            public int ReturnCount { get; private set; }
            public int OutstandingCount => _rented.Count;
            public int LastRequestedLength { get; private set; }

            public override byte[] Rent(int minimumLength)
            {
                RentCount++;
                LastRequestedLength = minimumLength;
                var length = _bufferSizeOverride is int size && size >= minimumLength
                    ? size
                    : minimumLength;
                var buffer = new byte[length];
                _rented.Add(buffer);
                return buffer;
            }

            public override void Return(byte[] array, bool clearArray = false)
            {
                if (!_rented.Remove(array))
                {
                    throw new InvalidOperationException("Returned a buffer that was not rented from this pool.");
                }

                ReturnCount++;
            }
        }
    }
}
