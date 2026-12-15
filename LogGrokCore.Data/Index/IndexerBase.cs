using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using LogGrokCore.Data.IndexTree;

namespace LogGrokCore.Data.Index;

public abstract class IndexerBase : IDisposable
{
    protected readonly ConcurrentDictionary<IndexKeyNum, IndexTree<int, SimpleLeaf<int>>> Indices =
        new(1, 16384);

    protected readonly CountIndex<IndexTree<int, SimpleLeaf<int>>> CountIndex;

    protected readonly ConcurrentDictionary<IndexKey, IndexKeyNum> KeysToNumbers;
    protected readonly ConcurrentDictionary<IndexKeyNum, IndexKey> NumbersToKeys;

    private readonly ConcurrentDictionary<int, ConcurrentDictionary<string, ConcurrentBag<IndexKeyNum>>> _keyNumbersByComponentValue = new();

    public IndexerBase(ConcurrentDictionary<IndexKey, IndexKeyNum> keysToNumbers,
        ConcurrentDictionary<IndexKeyNum, IndexKey> numbersToKeys)
    {
        KeysToNumbers = keysToNumbers;
        NumbersToKeys = numbersToKeys;
        
        CountIndex = new CountIndex<IndexTree<int, SimpleLeaf<int>>>(Indices);
    }

    public IIndexedLinesProvider GetIndexedLinesProvider(
        IReadOnlyDictionary<int, IEnumerable<string>> excludedComponents)
    {
        var updatableCounts =
            UpdatableValue.Create(() => CountIndex.Counts);
        
        return new IndexedLinesProvider(this, updatableCounts,
            CountIndex<IndexTree<int, SimpleLeaf<int>>>.Granularity, excludedComponents, NumbersToKeys);
    }

    public IndexTree<int, SimpleLeaf<int>> GetIndex(IndexKeyNum key) => Indices[key];
    
    
    public int GetIndexCountForComponent(int componentIndex, string componentValue)
    {
        if (!_keyNumbersByComponentValue.TryGetValue(componentIndex, out var keyNumbersByValue))
            return 0;

        if (!keyNumbersByValue.TryGetValue(componentValue, out var keyNumbers))
            return 0;

        return keyNumbers.Sum(keyNumber => Indices[keyNumber].Count);
    }

    protected void RegisterComponentKeyNumber(int componentIndex, string componentValue, IndexKeyNum keyNumber)
    {
        var keyNumbersByValue = _keyNumbersByComponentValue.GetOrAdd(
            componentIndex, static _ => new ConcurrentDictionary<string, ConcurrentBag<IndexKeyNum>>());
        keyNumbersByValue.GetOrAdd(componentValue, static _ => new ConcurrentBag<IndexKeyNum>()).Add(keyNumber);
    }

    private protected static IndexTree<int, SimpleLeaf<int>> CreateIndexTree()
    {
        return new IndexTree<int, SimpleLeaf<int>>(16,
            static value => new SimpleLeaf<int>(value, 0));
    }

    public void Dispose()
    {
        Indices.Clear();
        _keyNumbersByComponentValue.Clear();
    }

    public void Finish()
    {
        CountIndex.Finish(Indices);
    }
}