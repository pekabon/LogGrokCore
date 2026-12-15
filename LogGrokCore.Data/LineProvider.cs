using LogGrokCore.Data.Virtualization;
using System;
using System.Buffers;
using System.IO;
using System.Text;
using System.Threading;

namespace LogGrokCore.Data
{
    public class LineProvider : IItemProvider<(int, string)>
    {
        private readonly LogFile? _logFile;
        private readonly Func<Stream>? _streamFactory;
        private readonly ILineIndex _lineIndex;
        private readonly Encoding _encoding;
        private volatile Exception? _readException;

        public LineProvider(ILineIndex lineIndex, LogFile logFile)
        {
            _logFile = logFile;
            _encoding = logFile.Encoding;
            _lineIndex = lineIndex;
        }

        private LineProvider(ILineIndex lineIndex, Func<Stream> streamFactory, Encoding encoding)
        {
            _streamFactory = streamFactory;
            _encoding = encoding;
            _lineIndex = lineIndex;
        }

        public static LineProvider CreateForStream(ILineIndex lineIndex, Func<Stream> streamFactory, Encoding encoding)
        {
            return new LineProvider(lineIndex, streamFactory, encoding);
        }

        public int Count => _lineIndex.Count;

        public Exception? ReadException => _readException;

        public bool IsReadFailed => _readException != null;

        public void Fetch(int start, Span<(int, string)> values)
        {
            var count = values.Length;
            if (count == 0)
            {
                return;
            }

            try
            {
                var (startOffset, _) = _lineIndex.GetLine(start);
                var (lastLineOffset, lastLineLength) = _lineIndex.GetLine(start + count - 1);

                var totalSize = checked(lastLineOffset + lastLineLength - startOffset);
                if (totalSize < 0 || totalSize > int.MaxValue)
                {
                    throw new OverflowException($"Requested range size {totalSize} does not fit in Int32.");
                }

                var size = (int)totalSize;

                using var owner = MemoryPool<byte>.Shared.Rent(size);

                var span = owner.Memory.Span.Slice(0, size);

                int totalRead;
                if (_logFile != null)
                {
                    totalRead = _logFile.ReadAt(startOffset, span);
                }
                else
                {
                    using var stream = _streamFactory!();
                    stream.Seek(startOffset, SeekOrigin.Begin);

                    totalRead = 0;
                    while (totalRead < size)
                    {
                        var read = stream.Read(span.Slice(totalRead));
                        if (read == 0)
                        {
                            break;
                        }

                        totalRead += read;
                    }
                }

                using var poolOwner = MemoryPool<(long, int)>.Shared.Rent(count);
                var lineIndices = poolOwner.Memory.Span.Slice(0, count);
                _lineIndex.Fetch(start, lineIndices);

                for (var i = 0; i < count; i++)
                {
                    var (offset, len) = lineIndices[i];
                    var relativeOffsetLong = checked(offset - startOffset);
                    if (relativeOffsetLong < 0 || relativeOffsetLong > totalRead)
                    {
                        values[i] = (start + i, string.Empty);
                        continue;
                    }

                    var relativeOffset = (int)relativeOffsetLong;
                    var availableLen = Math.Min(len, totalRead - relativeOffset);
                    var lineSpan = span.Slice(relativeOffset, availableLen);
                    values[i] = (start + i, _encoding.GetString(lineSpan));
                }
            }
            catch (Exception ex)
            {
                // Write once: the first error stays.
                Interlocked.CompareExchange(ref _readException, ex, null);
                for (var i = 0; i < count; i++)
                {
                    values[i] = (start + i, string.Empty);
                }
            }
        }
    }
}