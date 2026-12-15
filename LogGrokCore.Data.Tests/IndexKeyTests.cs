using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using LogGrokCore.Data.Index;
using LogGrokCore.Data.Monikers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Data.Tests
{
    [TestClass]
    public class IndexKeyTests
    {
        private static IndexKey CreateKey(params string[] components)
        {
            var buffer = BuildRecord(0, components);
            return new IndexKey(buffer, 0, components.Length);
        }

        private static string BuildRecord(int lineOffset, params string[] components)
        {
            var headerChars = LineMetaInformation.GetSizeChars(components.Length);
            var payloadLength = components.Sum(c => c.Length);
            var totalChars = headerChars + payloadLength;
            var chars = new char[totalChars];

            var headerInts = MemoryMarshal.Cast<char, int>(chars.AsSpan(0, headerChars));
            headerInts[0] = lineOffset;

            var payloadPos = 0;
            for (var i = 0; i < components.Length; i++)
            {
                headerInts[1 + i * 2] = payloadPos;
                headerInts[2 + i * 2] = components[i].Length;
                components[i].AsSpan().CopyTo(chars.AsSpan(headerChars + payloadPos));
                payloadPos += components[i].Length;
            }

            return new string(chars);
        }

        private static (string Buffer, int SecondOffset) BuildPackedBuffer(string[] first, string[] second)
        {
            var record1 = BuildRecord(0, first);
            var alignedRecord1Len = Align.Get(record1.Length, 2);
            var record2 = BuildRecord(100, second);
            var combined = record1.PadRight(alignedRecord1Len, '\0') + record2;
            return (combined, alignedRecord1Len);
        }

        [TestMethod]
        public void Equals_SatisfiesReflexiveSymmetricTransitiveAndNullContracts()
        {
            var a = CreateKey("INF", "0x1", "ComponentA");
            var b = CreateKey("INF", "0x1", "ComponentA");
            var c = CreateKey("INF", "0x1", "ComponentA");
            var different = CreateKey("ERR", "0x1", "ComponentA");

            Assert.IsTrue(a.Equals(a));
            Assert.IsTrue(a.Equals(b));
            Assert.IsTrue(b.Equals(a));
            Assert.IsTrue(b.Equals(c));
            Assert.IsTrue(a.Equals(c));
            Assert.IsTrue(a.Equals((object)b));

            Assert.IsFalse(a.Equals(different));
            Assert.IsFalse(different.Equals(a));
            Assert.IsFalse(a.Equals((IndexKey?)null));
            Assert.IsFalse(a.Equals((object?)null));
            Assert.IsFalse(a.Equals("not-a-key"));

            Assert.AreEqual(a.GetHashCode(), b.GetHashCode());
            Assert.AreEqual(b.GetHashCode(), c.GetHashCode());
        }

        [TestMethod]
        public void Equals_DifferentComponentCounts_ReturnsFalse()
        {
            var one = CreateKey("INF");
            var two = CreateKey("INF", "0x1");

            Assert.IsFalse(one.Equals(two));
            Assert.IsFalse(two.Equals(one));
        }

        [TestMethod]
        public void GetHashCode_CapsEachComponentAt16Chars_WhileEqualsStaysExact()
        {
            const string prefix16 = "0123456789abcdef";
            var keyA = CreateKey(prefix16 + "_ALPHA");
            var keyB = CreateKey(prefix16 + "_BETA_LONGER");
            var keyC = CreateKey(prefix16 + "_GAMMA");
            var keyExact16 = CreateKey(prefix16);

            Assert.AreEqual(keyA.GetHashCode(), keyB.GetHashCode());
            Assert.AreEqual(keyA.GetHashCode(), keyC.GetHashCode());
            Assert.AreEqual(keyA.GetHashCode(), keyExact16.GetHashCode());

            Assert.IsFalse(keyA.Equals(keyB));
            Assert.IsFalse(keyB.Equals(keyA));
            Assert.IsFalse(keyA.Equals(keyC));
            Assert.IsFalse(keyA.Equals(keyExact16));
            Assert.IsFalse(keyExact16.Equals(keyA));

            var keyACopy = CreateKey(prefix16 + "_ALPHA");
            Assert.IsTrue(keyA.Equals(keyACopy));
            Assert.AreEqual(keyA.GetHashCode(), keyACopy.GetHashCode());
        }

        [TestMethod]
        public void GetHashCode_MultiComponentLongValues_CapsEachComponentAt16CharsAndEqualsStaysExact()
        {
            const string longPrefix = "KL.KsnMock.Clien";
            var key1 = CreateKey("INF", "0x1", longPrefix + "t.Responses.HandlerA");
            var key2 = CreateKey("INF", "0x1", longPrefix + "t.Responses.HandlerB");
            var key3 = CreateKey("INF", "0x1", longPrefix + "t.Responses.HandlerA");

            Assert.AreEqual(key1.GetHashCode(), key2.GetHashCode());
            Assert.AreEqual(key1.GetHashCode(), key3.GetHashCode());
            Assert.IsFalse(key1.Equals(key2));
            Assert.IsFalse(key2.Equals(key1));
            Assert.IsTrue(key1.Equals(key3));
        }

        [TestMethod]
        public void DictionaryLookup_WithCappedEqualHashes_DistinguishesAllKeys()
        {
            const string prefix16 = "ABCDEFGHIJKLMNOP";
            var key1 = CreateKey("INF", prefix16 + "_one");
            var key2 = CreateKey("INF", prefix16 + "_two");
            var key3 = CreateKey("INF", prefix16 + "_three_extra");
            var keyExact = CreateKey("INF", prefix16);

            Assert.AreEqual(key1.GetHashCode(), key2.GetHashCode());
            Assert.AreEqual(key1.GetHashCode(), key3.GetHashCode());
            Assert.AreEqual(key1.GetHashCode(), keyExact.GetHashCode());

            var map = new ConcurrentDictionary<IndexKey, int>();
            Assert.IsTrue(map.TryAdd(key1, 1));
            Assert.IsTrue(map.TryAdd(key2, 2));
            Assert.IsTrue(map.TryAdd(key3, 3));
            Assert.IsTrue(map.TryAdd(keyExact, 4));
            Assert.AreEqual(4, map.Count);

            Assert.AreEqual(1, map[CreateKey("INF", prefix16 + "_one")]);
            Assert.AreEqual(2, map[CreateKey("INF", prefix16 + "_two")]);
            Assert.AreEqual(3, map[CreateKey("INF", prefix16 + "_three_extra")]);
            Assert.AreEqual(4, map[CreateKey("INF", prefix16)]);
            Assert.IsFalse(map.ContainsKey(CreateKey("INF", prefix16 + "_missing")));
        }

        [TestMethod]
        public void MakeLocalCopy_PreservesComponentsEqualsHashCodeAndToStringForNonZeroStart()
        {
            var (buffer, secondOffset) = BuildPackedBuffer(
                new[] { "ERR", "0x1", "First" },
                new[] { "INF", "0x2", "SecondOddLen!" });

            var key = new IndexKey(buffer, secondOffset, 3);
            var expectedKey = CreateKey("INF", "0x2", "SecondOddLen!");

            Assert.IsFalse(key.HasLocalBuffer);
            Assert.AreEqual(3, key.ComponentCount);
            Assert.AreEqual("INF", key.GetComponent(0).ToString());
            Assert.AreEqual("0x2", key.GetComponent(1).ToString());
            Assert.AreEqual("SecondOddLen!", key.GetComponent(2).ToString());
            Assert.AreEqual("{INF,0x2,SecondOddLen!}", key.ToString());

            var hashBefore = key.GetHashCode();
            Assert.IsTrue(key.Equals(expectedKey));

            key.MakeLocalCopy();

            Assert.IsTrue(key.HasLocalBuffer);
            Assert.AreEqual(hashBefore, key.GetHashCode());
            Assert.AreEqual("INF", key.GetComponent(0).ToString());
            Assert.AreEqual("0x2", key.GetComponent(1).ToString());
            Assert.AreEqual("SecondOddLen!", key.GetComponent(2).ToString());
            Assert.AreEqual("{INF,0x2,SecondOddLen!}", key.ToString());
            Assert.IsTrue(key.Equals(expectedKey));
            Assert.IsTrue(expectedKey.Equals(key));

            // Idempotent second call
            key.MakeLocalCopy();
            Assert.IsTrue(key.HasLocalBuffer);
            Assert.AreEqual("SecondOddLen!", key.GetComponent(2).ToString());
        }

        [TestMethod]
        public void IndexKey_SupportsZeroEmptyAndMoreThanFourComponents()
        {
            var zeroA = CreateKey();
            var zeroB = CreateKey();
            Assert.AreEqual(0, zeroA.ComponentCount);
            Assert.IsTrue(zeroA.Equals(zeroB));
            Assert.AreEqual(zeroA.GetHashCode(), zeroB.GetHashCode());
            Assert.AreEqual("{}", zeroA.ToString());
            zeroA.MakeLocalCopy();
            Assert.IsTrue(zeroA.HasLocalBuffer);
            Assert.IsTrue(zeroA.Equals(zeroB));

            var emptyComponents = CreateKey("", "mid", "");
            Assert.AreEqual("", emptyComponents.GetComponent(0).ToString());
            Assert.AreEqual("mid", emptyComponents.GetComponent(1).ToString());
            Assert.AreEqual("", emptyComponents.GetComponent(2).ToString());
            emptyComponents.MakeLocalCopy();
            Assert.AreEqual("", emptyComponents.GetComponent(0).ToString());
            Assert.AreEqual("mid", emptyComponents.GetComponent(1).ToString());
            Assert.AreEqual("", emptyComponents.GetComponent(2).ToString());

            var sixA = CreateKey("c0", "c1", "c2", "c3", "c4", "0123456789abcdef_TAIL1");
            var sixB = CreateKey("c0", "c1", "c2", "c3", "c4", "0123456789abcdef_TAIL2");
            var sixACopy = CreateKey("c0", "c1", "c2", "c3", "c4", "0123456789abcdef_TAIL1");

            Assert.AreEqual(6, sixA.ComponentCount);
            Assert.AreEqual(sixA.GetHashCode(), sixB.GetHashCode());
            Assert.IsFalse(sixA.Equals(sixB));
            Assert.IsTrue(sixA.Equals(sixACopy));

            sixA.MakeLocalCopy();
            Assert.IsTrue(sixA.HasLocalBuffer);
            Assert.AreEqual("c4", sixA.GetComponent(4).ToString());
            Assert.AreEqual("0123456789abcdef_TAIL1", sixA.GetComponent(5).ToString());
            Assert.IsTrue(sixA.Equals(sixACopy));
            Assert.IsFalse(sixA.Equals(sixB));
        }

        [TestMethod]
        public void Indexer_WithCappedEqualHashKeys_TracksDistinctKeysAndComponents()
        {
            const string prefix16 = "ServiceComponent";
            var compA = prefix16 + "_Alpha";
            var compB = prefix16 + "_BetaLonger";

            var indexer = new Indexer();
            var addedComponents = new List<(int componentNumber, string value)>();
            indexer.NewComponentAdded += item =>
                addedComponents.Add((item.compnentNumber, item.key.GetComponent(item.compnentNumber).ToString()));

            var keyA1 = CreateKey("INF", compA);
            var keyB1 = CreateKey("INF", compB);
            var keyA2 = CreateKey("INF", compA);

            Assert.AreEqual(keyA1.GetHashCode(), keyB1.GetHashCode());

            indexer.Add(keyA1, 0);
            indexer.Add(keyB1, 1);
            indexer.Add(keyA2, 2);

            Assert.IsTrue(keyA1.HasLocalBuffer);
            Assert.IsTrue(keyB1.HasLocalBuffer);
            Assert.IsFalse(keyA2.HasLocalBuffer);

            var num0 = indexer.GetIndexKeyNum(0);
            var num1 = indexer.GetIndexKeyNum(1);
            var num2 = indexer.GetIndexKeyNum(2);

            Assert.AreNotEqual(num0, num1);
            Assert.AreEqual(num0, num2);

            var levelComponents = indexer.GetAllComponents(0).ToList();
            CollectionAssert.AreEquivalent(new[] { "INF" }, levelComponents);

            var nameComponents = indexer.GetAllComponents(1).ToList();
            CollectionAssert.AreEquivalent(new[] { compA, compB }, nameComponents);

            Assert.AreEqual(2, indexer.GetIndexCountForComponent(1, compA));
            Assert.AreEqual(1, indexer.GetIndexCountForComponent(1, compB));
            Assert.AreEqual(3, indexer.GetIndexCountForComponent(0, "INF"));

            var treeA = indexer.GetIndex(num0);
            Assert.AreEqual(2, treeA.Count);
            Assert.AreEqual(0, treeA[0]);
            Assert.AreEqual(2, treeA[1]);

            var treeB = indexer.GetIndex(num1);
            Assert.AreEqual(1, treeB.Count);
            Assert.AreEqual(1, treeB[0]);

            CollectionAssert.AreEquivalent(new[] { compA, compB },
                addedComponents.Where(x => x.componentNumber == 1).Select(x => x.value).ToList());
        }
    }
}
