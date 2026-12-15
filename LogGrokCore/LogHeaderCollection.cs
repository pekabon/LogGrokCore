using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using LogGrokCore.Data;

namespace LogGrokCore
{
    public class LogHeaderCollection : IReadOnlyList<ItemViewModel>
    {
        private readonly LineIndex _lineIndex;
        private readonly LogFile _logFile;

        public LogHeaderCollection(
            LineIndex lineIndex,
            LogFile logFile)
        {
            _lineIndex = lineIndex;
            _logFile = logFile;
        }

        public IEnumerator<ItemViewModel> GetEnumerator()
        {
            return Source.Cast<ItemViewModel>().GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }

        public int Count => Source.Length;

        public ItemViewModel this[int index] => Source[index];

        private ItemViewModel[] Source
        {
            get
            {
                _source ??= TryGetHeader();
                return _source ?? Array.Empty<ItemViewModel>();
            }
        }

        private ItemViewModel[]? _source; 
            
        private ItemViewModel[]? TryGetHeader()
        {
            if (_lineIndex.Count == 0)
                return null;
            
            var (offset, _) = _lineIndex.GetLine(0);
            if (offset == 0)
            {
                return Array.Empty<ItemViewModel>();
            }

            if (offset > int.MaxValue)
                throw new InvalidOperationException(
                    $"The header of the log file is too long: {offset} bytes.");

            var headerLength = (int)offset;
            using var stream = _logFile.OpenForSequentialRead();
            var buffer = new byte[headerLength];
            var bytesRead = stream.Read(buffer.AsSpan());
            if (bytesRead < headerLength)
                throw new InvalidOperationException(
                    $"The header of the log file is incomplete: {bytesRead} of {headerLength} bytes.");
            // The BOM is not a header line: the header starts after the preamble of the file.
            var preamble = _logFile.Encoding.Preamble;
            var preambleLength = buffer.AsSpan().StartsWith(preamble) ? preamble.Length : 0;
            if (preambleLength == headerLength)
            {
                return Array.Empty<ItemViewModel>();
            }

            var headerString = _logFile.Encoding.GetString(buffer.AsSpan(preambleLength)).TrimEnd();
            return new ItemViewModel[] {new LogHeaderViewModel(headerString)};
        }
    }
}