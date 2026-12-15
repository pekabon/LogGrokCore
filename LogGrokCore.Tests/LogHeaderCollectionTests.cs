using Microsoft.VisualStudio.TestTools.UnitTesting;
using LogGrokCore.Data;
using System;
using System.IO;
using System.Text;

namespace LogGrokCore.Tests
{
    [TestClass]
    public class LogHeaderCollectionTests
    {
        [TestMethod]
        public void ReturnsHeaderWhenHeaderIsShort()
        {
            var headerBytes = Encoding.UTF8.GetBytes("HEADER LINE\r\n");
            var content = Encoding.UTF8.GetBytes("HEADER LINE\r\nfirst line\r\n");
            var path = CreateTempFile(content);
            try
            {
                using var logFile = new LogFile(path, 0);
                var lineIndex = new LineIndex();
                lineIndex.Add(headerBytes.Length);
                lineIndex.Add(content.Length);
                lineIndex.Finish(0);

                var collection = new LogHeaderCollection(lineIndex, logFile);

                Assert.AreEqual(1, collection.Count);
                Assert.AreEqual("HEADER LINE", collection[0].ToString());
            }
            finally
            {
                File.Delete(path);
            }
        }

        [TestMethod]
        public void ThrowsWhenHeaderIsLongerThanMaxInt()
        {
            var path = CreateTempFile(Encoding.UTF8.GetBytes("data"));
            try
            {
                using var logFile = new LogFile(path, 0);
                var lineIndex = new LineIndex();
                // The cast of the header offset to int truncates silently, so the collection
                // refuses an offset above int.MaxValue.
                var headerOffset = (long)int.MaxValue * 2 + 100;
                lineIndex.Add(headerOffset);
                lineIndex.Add(headerOffset + 1);
                lineIndex.Finish(1);

                var collection = new LogHeaderCollection(lineIndex, logFile);

                Assert.ThrowsException<InvalidOperationException>(() => collection.Count);
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static string CreateTempFile(byte[] content)
        {
            var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            File.WriteAllBytes(path, content);
            return path;
        }
    }
}
