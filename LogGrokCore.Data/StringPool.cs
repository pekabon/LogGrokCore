using System;
using System.Collections.Concurrent;
using System.Threading;

namespace LogGrokCore.Data
{
    public class StringPool
    {
        public const int MaxStringLength = 1024 * 1024;
        public const int MaxStringsPerBucket = 32;

        private class StringPoolBucket
        {
            private readonly int _stringSize;
            private readonly int _maxCount;
            private readonly ConcurrentBag<string> _pool = new();
            private int _count;

            public StringPoolBucket(int stringSize, int maxCount)
            {
                _stringSize = stringSize;
                _maxCount = maxCount;
            }

            public string Rent()
            {
                if (_pool.TryTake(out var result))
                {
                    Interlocked.Decrement(ref _count);
                    return result;
                }

                return new string('\0', _stringSize);
            }

            public void Return(string returned)
            {
                if (Interlocked.Increment(ref _count) <= _maxCount)
                {
                    _pool.Add(returned);
                    return;
                }

                Interlocked.Decrement(ref _count);
            }
        }

        private readonly ConcurrentDictionary<int, StringPoolBucket> _buckets = new();

        private readonly Func<int, StringPoolBucket> _bucketFactory =
            size => new StringPoolBucket(size, MaxStringsPerBucket);

        public string Rent(int size)
        {
            if (size > MaxStringLength)
                return new string('\0', size);

            var pooledStringSize = size < 32 ? 32 : Pow2Roundup(size);
            var bucket = _buckets.GetOrAdd(pooledStringSize, _bucketFactory);
            return bucket.Rent();
        }

        public void Return(string returned)
        {
            if (returned.Length > MaxStringLength)
                return;

            if (!_buckets.TryGetValue(returned.Length, out var bucket))
                throw new InvalidOperationException();

            bucket.Return(returned);
        }
        
        private static int Pow2Roundup (int x)
        {
            if (x < 0)
                return 0;
            --x;
            x |= x >> 1;
            x |= x >> 2;
            x |= x >> 4;
            x |= x >> 8;
            x |= x >> 16;
            return x+1;
        }
    }
}