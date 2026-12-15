using System;
using System.Buffers;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace LogGrokCore.Data
{
    public class LoaderImpl
    {
        private readonly int _bufferSize;
        private readonly ILineDataConsumer _lineDataConsumer;

        public LoaderImpl(int bufferSize, ILineDataConsumer lineDataConsumer)
        {
            _bufferSize = bufferSize;
            _lineDataConsumer = lineDataConsumer;
        }

        public void Load(Stream stream, ReadOnlySpan<byte> cr, ReadOnlySpan<byte> lf, CancellationToken cancellationToken)
        {
            var isInCrLfs = false;
            var crLength = cr.Length;

            var searchValues = SearchValues.Create(stackalloc byte[] { cr[0], lf[0] });
            var isIsSingleByteCrLf = cr.Length == 1 && lf.Length == 1; 
            
            var lineStartFromCurrentDataOffset = 0;

            var buffer = ArrayPool<byte>.Shared.Rent(_bufferSize);
            var bufferSize = _bufferSize;
            
            try
            {
                var dataOffsetFromBufferStart = 0;
                long streamPosition = stream.Position;
                long bufferStartPosition;
                while (!cancellationToken.IsCancellationRequested)
                {
                    bufferStartPosition = streamPosition - dataOffsetFromBufferStart;
                    var data = buffer.AsSpan(dataOffsetFromBufferStart,
                        bufferSize - dataOffsetFromBufferStart);
                    var (bytesRead, isEndOfStream) = ReadToEndOrFull(data);
                    streamPosition += bytesRead;

                    while (true)
                    {
                        var i = 0;
                        while (i < bytesRead)
                        {
                            if (!isInCrLfs)
                            {
                                var crlfPosition = data.Slice(i).IndexOfAny(searchValues);
                                if (crlfPosition < 0)
                                {
                                    break;
                                }

                                i += crlfPosition;
                            }

                            if (i >= bytesRead) break;
                            
                            var current = data.Slice(i, crLength);
                            if ((!isInCrLfs && isIsSingleByteCrLf) || current.SequenceEqual(cr) || current.SequenceEqual(lf))
                            {
                                isInCrLfs = true;
                            }
                            else if (isInCrLfs)
                            {
                                isInCrLfs = false;

                                var lineStartInBuffer =
                                    dataOffsetFromBufferStart
                                    + lineStartFromCurrentDataOffset;
                             
                                _lineDataConsumer.AddLineData(
                                    bufferStartPosition + lineStartInBuffer,
                                    buffer.AsSpan().Slice(
                                        lineStartInBuffer, i + dataOffsetFromBufferStart - lineStartInBuffer));
                                lineStartFromCurrentDataOffset = i;
                            }
                            i += crLength;
                        }
                        
                        var lineOffsetFromBufferStart =
                            dataOffsetFromBufferStart + lineStartFromCurrentDataOffset;

                        if (isEndOfStream)
                        {
                            var bufferEndOffset = bytesRead + dataOffsetFromBufferStart;
                            FinishProcessing(lineOffsetFromBufferStart, bufferEndOffset, stream.Position);
                            return;
                        }

                        if (lineOffsetFromBufferStart > 0)
                        {
                            // found line(s) inside the buffer
                            // copy tail of buffer to new one
                            dataOffsetFromBufferStart = bufferSize - lineOffsetFromBufferStart;
                            lineStartFromCurrentDataOffset = - dataOffsetFromBufferStart;

                            var bufferSpan = buffer.AsSpan();
                            var rest = bufferSpan.Slice(lineOffsetFromBufferStart);

                            if (bufferSize <= _bufferSize || rest.Length >= _bufferSize)
                            {
                                rest.CopyTo(bufferSpan);
                            }
                            else
                            {
                                var oldBuffer = buffer;
                                buffer = ArrayPool<byte>.Shared.Rent(_bufferSize);
                                bufferSize = _bufferSize;
                                bufferSpan = buffer.AsSpan();
                                rest.CopyTo(bufferSpan);
                                ArrayPool<byte>.Shared.Return(oldBuffer);
                            }
                            break;
                        }

                        // did not found next line start, grow buffer
                        var newBuffer = ArrayPool<byte>.Shared.Rent(bufferSize * 2);
                        buffer.CopyTo(newBuffer.AsSpan());
                        ArrayPool<byte>.Shared.Return(buffer);

                        var lineOffsetFromBufferStart_ =
                            dataOffsetFromBufferStart + lineStartFromCurrentDataOffset;

                        dataOffsetFromBufferStart = bufferSize;

                        lineStartFromCurrentDataOffset =
                            lineOffsetFromBufferStart_ - dataOffsetFromBufferStart;

                        data = newBuffer.AsSpan(dataOffsetFromBufferStart, bufferSize);
                        (bytesRead, isEndOfStream) = ReadToEndOrFull(data);
                        streamPosition += bytesRead;

                        bufferSize *= 2;
                        buffer = newBuffer;
                    }
                }
            
                // A stream can return fewer bytes than requested at each read.
                // Read until the requested range is full or the stream ends.
                (int bytesRead, bool isEndOfStream) ReadToEndOrFull(Span<byte> span)
                {
                    var totalBytesRead = 0;
                    while (span.Length > 0)
                    {
                        var read = stream.Read(span);
                        if (read == 0)
                            return (totalBytesRead, true);
                        totalBytesRead += read;
                        span = span.Slice(read);
                    }

                    return (totalBytesRead, false);
                }

                void FinishProcessing(int lastLineOffsetFromBufferStart, int bufferEndOffset, long totalBytesRead)
                {
                    _lineDataConsumer.AddLineData(
                        bufferStartPosition + lastLineOffsetFromBufferStart,
                        buffer.AsSpan().Slice(
                            lastLineOffsetFromBufferStart,
                            bufferEndOffset - lastLineOffsetFromBufferStart));
                    _lineDataConsumer.CompleteAdding(totalBytesRead);
                }
            }

            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
    }
}