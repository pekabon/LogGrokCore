using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LogGrokCore.Data.Monikers;

namespace LogGrokCore.Data
{
    public class LineProcessor : ILineDataConsumer
    {
        private const int InitialBufferSize = 64 * 1024;
        private const int ChunkSizeBytes = 256 * 1024;
        private const int MaxLinesPerChunk = 8192;
        private const int MaxQueuedChunksPerWorker = 4;
        private const int TakeTimeoutMilliseconds = 100;
        private static readonly int WorkerCount = Math.Max(2, Environment.ProcessorCount - 1);

        private readonly Encoding _encoding;
        private readonly ILineParser _parser;
        private readonly int _componentCount;
        private readonly StringPool _stringPool;
        private readonly ParsedBufferConsumer _parsedBufferConsumer;

        // Raw chunks: filled by the reader thread, consumed by the parse workers.
        private readonly BlockingCollection<RawChunk> _rawChunks =
            new(MaxQueuedChunksPerWorker * WorkerCount);
        // Parsed buffers: filled by the parse workers, consumed by the delivery task in offset order.
        private readonly BlockingCollection<ParsedBuffer> _parsedBuffers = new();

        private readonly CancellationTokenSource _cancellationTokenSource = new();
        private readonly Task[] _workerTasks;
        private readonly Task _deliveryTask;
        private long _totalBytesRead;
        private Exception? _failure;
        private readonly object _pendingChunksLock = new();
        // Base offsets of the submitted chunks that no worker has moved past yet.
        private readonly SortedSet<long> _pendingChunkBaseOffsets = new();
        // Per chunk: the count of its parsed buffers that are queued and not taken yet by the
        // delivery task. A finished chunk with a not-taken buffer holds back the delivery too.
        private readonly Dictionary<long, int> _chunkUntakenBuffers = new();

        // The staging area of the reader thread: one raw chunk of complete lines.
        private byte[] _chunkBytes = ArrayPool<byte>.Shared.Rent(ChunkSizeBytes);
        private int[] _chunkEntries = ArrayPool<int>.Shared.Rent(MaxLinesPerChunk * 2);
        private int _chunkPosition;
        private int _chunkLineCount;
        private long _chunkBaseOffset;

        public LineProcessor(LogFile logFile,
            LogMetaInformation metaInformation,
            ILineParser parser,
            ParsedBufferConsumer parsedBufferConsumer,
            StringPool stringPool)
        {
            _encoding = logFile.Encoding;
            _componentCount = metaInformation.IndexedFieldNumbers.Length;
            _parsedBufferConsumer = parsedBufferConsumer;
            _stringPool = stringPool;

            _parser = parser;

            _workerTasks = new Task[WorkerCount];
            for (var i = 0; i < _workerTasks.Length; i++)
                _workerTasks[i] = Task.Run(ParseWorkerLoop);
            _deliveryTask = Task.Run(DeliveryLoop);
        }

        public void CompleteAdding(long totalBytesRead)
        {
            ThrowIfFailed();
            SubmitChunk();
            _totalBytesRead = totalBytesRead;
            _rawChunks.CompleteAdding();
            Task.WaitAll(_workerTasks);
            ThrowIfFailed();
            _parsedBuffers.CompleteAdding();
        }

        public void Cancel()
        {
            _cancellationTokenSource.Cancel();
            _parsedBufferConsumer.Cancel();
        }

        // The reader thread: stage the raw bytes of lines into one chunk, then submit it to a worker.
        public void AddLineData(long lineOffset, Span<byte> lineData)
        {
            ThrowIfFailed();
            var lineLength = lineData.Length;

            if (_chunkLineCount > 0
                && (_chunkPosition + lineLength > _chunkBytes.Length
                    || _chunkLineCount == MaxLinesPerChunk))
            {
                SubmitChunk();
            }

            if (_chunkLineCount == 0)
            {
                _chunkBaseOffset = lineOffset;
                if (lineLength > _chunkBytes.Length)
                {
                    var oldChunkBytes = _chunkBytes;
                    _chunkBytes = ArrayPool<byte>.Shared.Rent(lineLength);
                    ArrayPool<byte>.Shared.Return(oldChunkBytes);
                }
            }

            lineData.CopyTo(_chunkBytes.AsSpan(_chunkPosition));
            _chunkEntries[2 * _chunkLineCount] = _chunkPosition;
            _chunkEntries[2 * _chunkLineCount + 1] = lineLength;
            _chunkLineCount++;
            _chunkPosition += lineLength;
        }

        private void SubmitChunk()
        {
            if (_chunkLineCount == 0) return;

            var chunk = new RawChunk(_chunkBytes, _chunkEntries,
                _chunkLineCount, _chunkBaseOffset);
            _chunkBytes = ArrayPool<byte>.Shared.Rent(ChunkSizeBytes);
            _chunkEntries = ArrayPool<int>.Shared.Rent(MaxLinesPerChunk * 2);
            _chunkLineCount = 0;
            _chunkPosition = 0;

            // The chunk holds back the delivery of the smaller offsets until a worker moves past it.
            lock (_pendingChunksLock)
            {
                _pendingChunkBaseOffsets.Add(chunk.BaseOffset);
            }

            try
            {
                _rawChunks.Add(chunk, _cancellationTokenSource.Token);
            }
            catch (OperationCanceledException)
            {
                // the load is cancelled: the chunk is dropped with its buffers
            }
            catch (InvalidOperationException) when (_failure != null)
            {
                throw _failure;
            }
        }

        private void ThrowIfFailed()
        {
            var failure = Volatile.Read(ref _failure);
            if (failure != null) throw failure;
        }

        private void RegisterFailure(Exception failure)
        {
            Volatile.Write(ref _failure, failure);
            _rawChunks.CompleteAdding();
            _cancellationTokenSource.Cancel();
        }

        // One parse worker: decodes and parses chunks into its own pooled string buffers.
        private void ParseWorkerLoop()
        {
            var context = new WorkerContext();
            try
            {
                while (true)
                {
                    RawChunk? chunk;
                    if (_rawChunks.IsCompleted)
                        break; // the input is complete and empty
                    try
                    {
                        if (!_rawChunks.TryTake(out chunk, TakeTimeoutMilliseconds, _cancellationTokenSource.Token))
                            continue;
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                    catch (InvalidOperationException)
                    {
                        break; // the input is complete and empty
                    }

                    try
                    {
                        ParseChunk(context, chunk);
                        // The worker moved past the chunk. The chunk holds back the delivery
                        // only while one of its buffers is queued and not taken yet.
                        lock (_pendingChunksLock)
                        {
                            _pendingChunkBaseOffsets.Remove(chunk.BaseOffset);
                            if (_chunkUntakenBuffers.TryGetValue(chunk.BaseOffset, out var untaken)
                                && untaken == 0)
                            {
                                _chunkUntakenBuffers.Remove(chunk.BaseOffset);
                            }
                        }
                    }
                    finally
                    {
                        ArrayPool<byte>.Shared.Return(chunk.Bytes);
                        ArrayPool<int>.Shared.Return(chunk.Entries);
                    }
                }

                // The input is complete: flush the partial buffer of this worker.
                FlushParsedBuffer(context);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception failure)
            {
                RegisterFailure(failure);
            }
            finally
            {
                if (context.CurrentString != null) _stringPool.Return(context.CurrentString);
            }
        }

        private void ParseChunk(WorkerContext context, RawChunk chunk)
        {
            context.CurrentChunkBase = chunk.BaseOffset;
            for (var i = 0; i < chunk.LineCount; i++)
            {
                var lineOffset = chunk.BaseOffset + chunk.Entries[2 * i];
                var lineData = chunk.Bytes.AsSpan(chunk.Entries[2 * i], chunk.Entries[2 * i + 1]);
                AddLineDataToBuffer(context, lineOffset, lineData);
            }

            // The flush at the chunk boundary keeps every buffer inside one chunk.
            // Then the delivery order by buffer offset stays the stream order of the lines.
            FlushParsedBuffer(context);
        }

        // Packs a parsed line into the buffer of the worker. A line that does not parse is skipped.
        private unsafe void AddLineDataToBuffer(
            WorkerContext context, long lineOffset, ReadOnlySpan<byte> lineData)
        {
            var metaSizeChars =
                LineMetaInformation.GetSizeChars(_componentCount);

            var necessarySpaceChars = metaSizeChars + _encoding.GetMaxCharCount(lineData.Length);

            if (context.CurrentString == null)
            {
                SwitchToNewBuffer(context, necessarySpaceChars, lineOffset);
            }
            else if (context.CurrentString.Length - context.CurrentOffset < necessarySpaceChars)
            {
                FlushParsedBuffer(context);
                SwitchToNewBuffer(context, necessarySpaceChars, lineOffset);
            }

            var currentString = context.CurrentString!;
            fixed (char* stringPointer = currentString.AsSpan(context.CurrentOffset))
            {
                var decodedStringSpan =
                    new Span<char>(stringPointer + metaSizeChars,
                        currentString.Length - context.CurrentOffset);
                var stringLength = _encoding.GetChars(lineData, decodedStringSpan);
                var stringFrom = context.CurrentOffset + metaSizeChars;

                var lineMetaInformation =
                    LineMetaInformation.Get(stringPointer, _componentCount);

                if (_parser.TryParse(currentString, stringFrom, stringLength,
                    lineMetaInformation.ParsedLineComponents))
                {
                    lineMetaInformation.LineOffsetFromBufferStart = (int)(lineOffset - context.BufferOffset);
                    context.CurrentOffset += lineMetaInformation.TotalSizeWithPayloadCharsAligned;
                    context.BufferLineCount++;
                    return;
                }

                if (context.CurrentOffset == 0)
                {
                    context.BufferOffset += lineData.Length;
                }
            }
        }

        private void SwitchToNewBuffer(WorkerContext context,
            int minimumBufferSizeChars, long currentLineOffset)
        {
            context.CurrentOffset = 0;
            context.BufferOffset = currentLineOffset;
            context.BufferLineCount = 0;
            context.CurrentString =
                _stringPool.Rent((minimumBufferSizeChars / InitialBufferSize + 1) * InitialBufferSize);
        }

        // The parsed buffer goes to the delivery task. The task releases it when
        // no chunk can hold back a buffer at or below its start offset.
        private void FlushParsedBuffer(WorkerContext context)
        {
            if (context.CurrentString == null) return;
            // The count is registered before the queue add: a taken buffer
            // always finds its chunk in the untaken-buffers map.
            lock (_pendingChunksLock)
            {
                _chunkUntakenBuffers.TryGetValue(context.CurrentChunkBase, out var untaken);
                _chunkUntakenBuffers[context.CurrentChunkBase] = untaken + 1;
            }
            _parsedBuffers.Add(new ParsedBuffer(
                    context.CurrentChunkBase, context.BufferOffset, context.BufferLineCount,
                    context.CurrentString),
                _cancellationTokenSource.Token);
            context.CurrentString = null;
        }

        // The delivery task: feeds the parsed buffers to the consumer in stream order.
        private void DeliveryLoop()
        {
            var pending = new SortedDictionary<long, Queue<ParsedBuffer>>();
            try
            {
                while (true)
                {
                    ParsedBuffer? buffer;
                    if (_parsedBuffers.IsCompleted)
                        break; // the output is complete and empty
                    try
                    {
                        if (!_parsedBuffers.TryTake(out buffer, TakeTimeoutMilliseconds,
                            _cancellationTokenSource.Token))
                            continue;
                    }
                    catch (OperationCanceledException)
                    {
                        ReturnPending(pending);
                        return;
                    }
                    catch (InvalidOperationException)
                    {
                        break; // the output is complete and empty
                    }

                    // The buffer left the queue: its chunk holds back the delivery one buffer less.
                    lock (_pendingChunksLock)
                    {
                        var untaken = --_chunkUntakenBuffers[buffer.ChunkBase];
                        if (untaken == 0 && !_pendingChunkBaseOffsets.Contains(buffer.ChunkBase))
                            _chunkUntakenBuffers.Remove(buffer.ChunkBase);
                    }

                    Enqueue(pending, buffer);
                    DeliverReady(pending);
                }

                // The output is complete: every chunk is finished, deliver the rest in offset order.
                foreach (var pair in pending)
                    DeliverQueue(pair.Value);
                pending.Clear();

                CompleteDelivery();
            }
            catch (Exception failure)
            {
                ReturnPending(pending);
                RegisterFailure(failure);
                _parsedBufferConsumer.Cancel();
            }
        }

        private void DeliverReady(SortedDictionary<long, Queue<ParsedBuffer>> pending)
        {
            while (pending.Count > 0)
            {
                var first = pending.First();
                // The buffer is final when no chunk can hold back a buffer at or below its offset.
                if (first.Key > GetMinHoldingChunkBaseOffset()) break;
                pending.Remove(first.Key);
                DeliverQueue(first.Value);
            }
        }

        // The smallest base offset of the chunks that can still hold back a parsed buffer:
        // a chunk that a worker has not moved past yet, or a chunk with a queued buffer
        // that the delivery task has not taken yet. A buffer at or below this offset can
        // not be overtaken: every not-taken buffer and every future buffer of the next
        // chunks starts at or above it.
        private long GetMinHoldingChunkBaseOffset()
        {
            lock (_pendingChunksLock)
            {
                var min = _pendingChunkBaseOffsets.Count > 0
                    ? _pendingChunkBaseOffsets.Min
                    : long.MaxValue;
                foreach (var baseOffset in _chunkUntakenBuffers.Keys)
                    if (baseOffset < min) min = baseOffset;
                return min;
            }
        }

        private void DeliverQueue(Queue<ParsedBuffer> queue)
        {
            while (queue.Count > 0)
            {
                var buffer = queue.Dequeue();
                _parsedBufferConsumer.AddParsedBuffer(buffer.StartOffset, buffer.LineCount, buffer.Buffer);
            }
        }

        private void CompleteDelivery()
        {
            try
            {
                _parsedBufferConsumer.CompleteAdding(_totalBytesRead);
            }
            catch (InvalidOperationException)
            {
                // the consumer was cancelled concurrently
            }
        }

        private void ReturnPending(SortedDictionary<long, Queue<ParsedBuffer>> pending)
        {
            foreach (var queue in pending.Values)
                foreach (var buffer in queue)
                    _stringPool.Return(buffer.Buffer);
        }

        private static void Enqueue(SortedDictionary<long, Queue<ParsedBuffer>> pending, ParsedBuffer buffer)
        {
            if (!pending.TryGetValue(buffer.StartOffset, out var queue))
                pending[buffer.StartOffset] = queue = new Queue<ParsedBuffer>();
            queue.Enqueue(buffer);
        }

        private sealed class WorkerContext
        {
            public string? CurrentString;
            public int CurrentOffset;
            public int BufferLineCount;
            public long BufferOffset;
            public long CurrentChunkBase;
        }

        private sealed class RawChunk
        {
            public RawChunk(byte[] bytes, int[] entries, int lineCount, long baseOffset)
            {
                Bytes = bytes;
                Entries = entries;
                LineCount = lineCount;
                BaseOffset = baseOffset;
            }

            public byte[] Bytes { get; }
            public int[] Entries { get; }
            public int LineCount { get; }
            public long BaseOffset { get; }
        }

        private sealed class ParsedBuffer
        {
            public ParsedBuffer(long chunkBase, long startOffset, int lineCount, string buffer)
            {
                ChunkBase = chunkBase;
                StartOffset = startOffset;
                LineCount = lineCount;
                Buffer = buffer;
            }

            public long ChunkBase { get; }
            public long StartOffset { get; }
            public int LineCount { get; }
            public string Buffer { get; }
        }
    }
}
