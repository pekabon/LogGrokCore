using System;
using System.Collections.Generic;

namespace LogGrokCore.Data.Tests
{
    public class LineDataConsumerMock : ILineDataConsumer
    {
        private readonly  LineIndexMock _lineIndexMock;
        public LineDataConsumerMock(LineIndexMock lineIndexMock)
        {
            _lineIndexMock = lineIndexMock;
        }

        public List<long> LineOffsets { get; } = new List<long>();

        public int AddLineDataCalls { get; private set; }

        public long? TotalBytesRead { get; private set; }

        public bool IsCancelled { get; private set; }

        public void AddLineData(long lineOffset, Span<byte> lineData)
        {
            AddLineDataCalls++;
            LineOffsets.Add(lineOffset);
            var parsed = lineData[0] == 0;
            if (parsed)
            {
                _lineIndexMock.Add(lineOffset);
            }
        }

        public void CompleteAdding(long totalBytesRead)
        {
            TotalBytesRead = totalBytesRead;
        }

        public void Cancel()
        {
            IsCancelled = true;
        }
   }
}
