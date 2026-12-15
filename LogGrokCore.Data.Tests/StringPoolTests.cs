using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Data.Tests;

[TestClass]
public class StringPoolTests
{
    [TestMethod]
    public void RentAndReturn_SameSizeTwice_ReturnsRetainedString()
    {
        var pool = new StringPool();

        var first = pool.Rent(64);
        pool.Return(first);

        var second = pool.Rent(64);
        pool.Return(second);

        Assert.AreSame(first, second);
    }

    [TestMethod]
    public void Rent_ExistingBucket_DoesNotAllocateNewBucket()
    {
        var pool = new StringPool();

        var warmup = pool.Rent(64);
        pool.Return(warmup);

        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            var rented = pool.Rent(64);
            pool.Return(rented);
        }
        var allocatedAfter = GC.GetAllocatedBytesForCurrentThread();

        Assert.AreEqual(0, allocatedAfter - allocatedBefore);
    }

    [TestMethod]
    public void RentAndReturn_AboveCap_IsNotRetained()
    {
        var pool = new StringPool();
        const int giantSize = StringPool.MaxStringLength + 1;

        var first = pool.Rent(giantSize);
        pool.Return(first);

        var second = pool.Rent(giantSize);
        pool.Return(second);

        Assert.IsTrue(first.Length >= giantSize);
        Assert.IsTrue(second.Length >= giantSize);
        Assert.AreNotSame(first, second);
    }

    [TestMethod]
    public void RentAndReturn_AtCap_IsRetained()
    {
        var pool = new StringPool();

        var first = pool.Rent(StringPool.MaxStringLength);
        pool.Return(first);

        var second = pool.Rent(StringPool.MaxStringLength);
        pool.Return(second);

        Assert.AreEqual(StringPool.MaxStringLength, first.Length);
        Assert.AreSame(first, second);
    }

    [TestMethod]
    public void RentAndReturn_ExceedingBucketCap_DoesNotRetainExcessStrings()
    {
        var pool = new StringPool();
        const int cap = StringPool.MaxStringsPerBucket;
        var rented = new List<string>(cap + 1);

        for (var i = 0; i < cap + 1; i++)
        {
            rented.Add(pool.Rent(64));
        }

        foreach (var s in rented)
        {
            pool.Return(s);
        }

        var retainedCount = 0;
        for (var i = 0; i < cap + 1; i++)
        {
            var next = pool.Rent(64);
            if (rented.Exists(original => ReferenceEquals(original, next)))
            {
                retainedCount++;
            }
        }

        Assert.AreEqual(cap, retainedCount);
    }

    [TestMethod]
    public void Return_UnpooledString_ThrowsInvalidOperationException()
    {
        var pool = new StringPool();

        Assert.ThrowsException<InvalidOperationException>(() => pool.Return("abc"));
    }
}
