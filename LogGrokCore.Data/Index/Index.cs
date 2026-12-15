using System.Collections.Generic;

namespace LogGrokCore.Data.Index
{
    public interface IIndex<T>
    {
        void Add(T value);

        int Count { get; }

        IEnumerable<T> GetEnumerableFromValue(T value);
    }
}
