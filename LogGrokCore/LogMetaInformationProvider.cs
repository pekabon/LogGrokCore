using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using LogGrokCore.Data;

namespace LogGrokCore
{
    internal static class LogMetaInformationProvider
    {
        private const int ProbeSizeLines = 100;
        private const int ProbeSizeBytes = 64 * 1024;
        private const double DetectThreshold = 0.05;

        public static LogMetaInformation GetLogMetaInformation(string fileName,
            IEnumerable<LogFormat> logFormats) =>
            GetLogMetaInformation(fileName, logFormats, ArrayPool<byte>.Shared);

        internal static LogMetaInformation GetLogMetaInformation(string fileName,
            IEnumerable<LogFormat> logFormats, ArrayPool<byte> arrayPool)
        {
            var metas = logFormats
                .Select(m => new LogMetaInformation(m));   

            Dictionary<(string fileName, byte mask), IReadOnlyList<string>> cache = new();
            var bestFitter = metas
                .Select(meta => (meta, ratio: GetRatio(meta, fileName, cache, arrayPool)))
                .OrderByDescending(m => m.ratio)
                .Where(m => m.ratio > DetectThreshold)
                .Select(m => m.meta)
                .FirstOrDefault();

            return bestFitter ?? LogMetaInformation.CreateTextFileMetaInformation();                
        }

        private static double GetRatio(LogMetaInformation logMetaInformation, string fileName, 
            Dictionary<(string fileName, byte mask), IReadOnlyList<string>> cache,
            ArrayPool<byte> arrayPool)
        {
            var regex = new Regex(logMetaInformation.LineRegex);

            var fileAndMask = (fileName, logMetaInformation.XorMask);
            if (!cache.TryGetValue(fileAndMask, out var sourceLines))
            {
                sourceLines = ReadLines(fileAndMask.fileName, fileAndMask.XorMask, arrayPool);
                cache.Add(fileAndMask, sourceLines);
            }

            var lineGroups = sourceLines
                .GroupBy(line => regex.IsMatch(line)).ToList();

            var matched = lineGroups.FirstOrDefault(g => g.Key)?.Count() ?? 0;
            var unmatched = lineGroups.FirstOrDefault(g => !g.Key)?.Count() ?? 0;

            if (matched + unmatched == 0) return 0;
            return (double) matched / (matched + unmatched);
        }

        private static IReadOnlyList<string> ReadLines(string file, byte xorMask, ArrayPool<byte> arrayPool)
        {
            using var logFile = new LogFile(file, xorMask);
            using var fileStream = logFile.OpenForSequentialRead();
            var buffer = arrayPool.Rent(ProbeSizeBytes);
            try
            {
                var bytesRead = fileStream.Read(buffer.AsSpan(0, ProbeSizeBytes));
                using var memoryStream = new MemoryStream(buffer, 0, bytesRead);
                using var streamReader = new StreamReader(memoryStream);
                var lines = new List<string>(ProbeSizeLines);
                for (var i = 0; i < ProbeSizeLines; i++)
                {
                    var line = streamReader.ReadLine();
                    if (line == null)
                    {
                        break;
                    }

                    lines.Add(line);
                }

                return lines;
            }
            finally
            {
                arrayPool.Return(buffer);
            }
        }
    }
}