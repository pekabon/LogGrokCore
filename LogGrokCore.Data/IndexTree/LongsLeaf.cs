using System.Collections;
using System.Collections.Generic;

namespace LogGrokCore.Data.IndexTree
{
    public sealed class LongsLeaf
        : LeafOrNode<long, LongsLeaf>,
            ILeaf<long, LongsLeaf>
    {
        private const int Capacity = 64*1024;
        private readonly long _firstValue;
        private readonly int _firstIndex;
        private readonly List<int> _storage;
        
        public LongsLeaf(long firstValue, int valueIndex)
        {
            _storage = new List<int>(Capacity) {0};
            _firstIndex = valueIndex;
            _firstValue = firstValue;
        }

        public LongsLeaf? Add(long value, int valueIndex)
        {
            if (Next == null && _storage.Count < Capacity && TryGetDelta(value, out var delta))
            {
                _storage.Add(delta);
                return null;
            }

            if (Next == null && _storage.Count < Capacity)
            {
                _storage.TrimExcess();
            }

            Next = new LongsLeaf(value, valueIndex);
            return Next;
        }

        public long this[int index] => _firstValue +_storage[index];

        public int Count => _storage.Count;
        public LongsLeaf? Next { get; private set; }
        
        public override long FirstValue => _firstValue;
        public override int MinIndex => _firstIndex;
        
        public override IEnumerable<long> GetEnumerableFromIndex(int index)
        {
            return this.GetEnumerableFromIndex<long, LongsLeaf>(index);
        }

        public override long GetValue(int index)
        {
            return this.GetValue<long, LongsLeaf>(index);
        }

        public override (int index, LongsLeaf leaf) FindByValue(long value)
        {
            if (!TryGetDelta(value, out var delta))
            {
                return value < _firstValue
                    ? (_firstIndex, this)
                    : (_firstIndex + _storage.Count, this);
            }

            var index = _storage.BinarySearch(delta);
            return (_firstIndex + (index >= 0 ? index : ~index), this);
        }

        public IEnumerator<long> GetEnumerator()
        {
            foreach (var value in _storage)
            {
                yield return _firstValue + value;
            }
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }

        private bool TryGetDelta(long value, out int delta)
        {
            if (value >= _firstValue)
            {
                var diff = unchecked((ulong)value - (ulong)_firstValue);
                if (diff <= int.MaxValue)
                {
                    delta = (int)diff;
                    return true;
                }

                delta = 0;
                return false;
            }

            var negativeDiff = unchecked((ulong)_firstValue - (ulong)value);
            if (negativeDiff <= (ulong)int.MaxValue + 1UL)
            {
                delta = unchecked((int)(0UL - negativeDiff));
                return true;
            }

            delta = 0;
            return false;
        }
    }
}