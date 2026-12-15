using System;
using System.IO;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Data.Tests
{
    [TestClass]
    public class LogFileTests
    {
        // An empty file gives the default UTF-8 encoding.
        [TestMethod]
        public void EmptyFileDetectionGivesUtf8()
        {
            CheckDetection("utf-8", Array.Empty<byte>());
        }

        // The UTF-8 BOM is detected on the read part of the buffer only.
        [TestMethod]
        public void Utf8BomIsDetected()
        {
            CheckDetection("utf-8", CreateText(Encoding.UTF8.GetPreamble(), Encoding.UTF8, "hello\r\nworld\r\n"));
        }

        // The UTF-16 LE BOM is detected.
        [TestMethod]
        public void Utf16LeBomIsDetected()
        {
            CheckDetection("utf-16", CreateText(Encoding.Unicode.GetPreamble(), Encoding.Unicode, "hello\r\nworld\r\n"));
        }

        // The UTF-16 BE BOM is detected.
        [TestMethod]
        public void Utf16BeBomIsDetected()
        {
            CheckDetection("utf-16BE",
                CreateText(Encoding.BigEndianUnicode.GetPreamble(), Encoding.BigEndianUnicode, "hello\r\nworld\r\n"));
        }

        // The BOM-less UTF-16 LE is detected by the CRLF byte pairs.
        [TestMethod]
        public void BomLessUtf16LeIsDetectedByCrlfs()
        {
            CheckDetection("utf-16", CreateText(Array.Empty<byte>(), Encoding.Unicode, "hello\r\nworld\r\n"));
        }

        // The BOM-less UTF-16 BE is detected by the CRLF byte pairs.
        [TestMethod]
        public void BomLessUtf16BeIsDetectedByCrlfs()
        {
            CheckDetection("utf-16BE", CreateText(Array.Empty<byte>(), Encoding.BigEndianUnicode, "hello\r\nworld\r\n"));
        }

        // The positive anchor: plain ASCII text gives the default UTF-8 encoding.
        [TestMethod]
        public void PlainAsciiTextGivesUtf8()
        {
            CheckDetection("utf-8", CreateText(Array.Empty<byte>(), Encoding.UTF8, "hello\r\nworld\r\n"));
        }

        // After the detection and the reads no handle remains and the file can be deleted.
        [TestMethod]
        public void LogFileReleasesTheFileSoItCanBeDeleted()
        {
            var content = CreateText(Array.Empty<byte>(), Encoding.UTF8, "hello\r\nworld\r\n");
            var path = CreateTempFile(content);
            try
            {
                var logFile = new LogFile(path, 0);
                Assert.AreEqual(content.Length, logFile.FileSize);
                _ = logFile.Encoding; // the detector reads the file and closes its stream
                using (logFile.OpenForSequentialRead())
                {
                }

                File.Delete(path);
                Assert.IsFalse(File.Exists(path));
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

        private static byte[] CreateText(byte[] preamble, Encoding encoding, string text)
        {
            var body = encoding.GetBytes(text);
            var content = new byte[preamble.Length + body.Length];
            preamble.CopyTo(content, 0);
            body.CopyTo(content, preamble.Length);
            return content;
        }

        private static void CheckDetection(string expectedWebName, byte[] content)
        {
            var path = CreateTempFile(content);
            try
            {
                var logFile = new LogFile(path, 0);
                Assert.AreEqual(expectedWebName, logFile.Encoding.WebName);
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static string CreateTempFile(byte[] content)
        {
            var path = Path.Combine(Path.GetTempPath(),
                "LogGrokCoreTests_" + Guid.NewGuid().ToString("N") + ".log");
            File.WriteAllBytes(path, content);
            return path;
        }
    }
}
