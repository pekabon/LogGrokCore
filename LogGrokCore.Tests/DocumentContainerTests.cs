using System;
using System.IO;
using System.Linq;
using LogGrokCore.Data;
using LogGrokCore.Search;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Tests
{
    [TestClass]
    public class DocumentContainerTests
    {
        [TestMethod]
        public void DisposeReleasesLogFileHandle()
        {
            var fileName = CreateTempLogFile(lineCount: 10);
            try
            {
                var container = new DocumentContainer(
                    fileName,
                    CreateApplicationSettings(),
                    new SearchAutocompleteCache());
                _ = container.GetDocumentViewModel();

                Assert.ThrowsException<IOException>(() =>
                {
                    using var _ = new FileStream(fileName, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                });

                container.Dispose();

                using (var exclusive = new FileStream(fileName, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    Assert.IsTrue(exclusive.Length > 0);
                }

                File.Delete(fileName);
                File.WriteAllText(fileName, "recreated\n");
                Assert.IsTrue(File.Exists(fileName));
            }
            finally
            {
                DeleteIfExists(fileName);
            }
        }

        [TestMethod]
        public void DisposeWithoutDocumentViewModelReleasesLogFileHandle()
        {
            var fileName = CreateTempLogFile(lineCount: 10);
            try
            {
                var container = new DocumentContainer(
                    fileName,
                    CreateApplicationSettings(),
                    new SearchAutocompleteCache());

                Assert.ThrowsException<IOException>(() =>
                {
                    using var _ = new FileStream(fileName, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                });

                container.Dispose();

                using (var exclusive = new FileStream(fileName, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    Assert.IsTrue(exclusive.Length > 0);
                }

                File.Delete(fileName);
                Assert.IsFalse(File.Exists(fileName));
            }
            finally
            {
                DeleteIfExists(fileName);
            }
        }

        [TestMethod]
        public void FileCanBeRenamedAndDeletedWhileDocumentContainerIsOpen()
        {
            var fileName = CreateTempLogFile(lineCount: 50);
            var renamedPath = fileName + ".rotated";
            try
            {
                using var container = new DocumentContainer(
                    fileName,
                    CreateApplicationSettings(),
                    new SearchAutocompleteCache());
                _ = container.GetDocumentViewModel();

                File.Move(fileName, renamedPath);
                File.Delete(renamedPath);
                Assert.IsFalse(File.Exists(fileName));
                Assert.IsFalse(File.Exists(renamedPath));
            }
            finally
            {
                DeleteIfExists(fileName);
                DeleteIfExists(renamedPath);
            }
        }

        [TestMethod]
        public void LogMetaInformationProviderReleasesTransientLogFileHandle()
        {
            // More than 256 lines so Take(ProbeSizeLines) terminates the iterator early.
            var fileName = CreateTempLogFile(lineCount: 400);
            try
            {
                var formats = new[]
                {
                    new LogFormat
                    {
                        Regex = @"^(?'Date'\S+) (?'Level'\S+) (?'Text'.*)",
                        IndexedFields = new[] { "Level" }
                    }
                };

                var meta = LogMetaInformationProvider.GetLogMetaInformation(fileName, formats);
                Assert.AreEqual(formats[0].Regex, meta.LineRegex);

                // No handle may remain open after sniffing metadata.
                using (var exclusive = new FileStream(fileName, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    Assert.IsTrue(exclusive.Length > 0);
                }

                File.Delete(fileName);
                File.WriteAllText(fileName, "recreated\n");
                Assert.IsTrue(File.Exists(fileName));
            }
            finally
            {
                DeleteIfExists(fileName);
            }
        }

        [TestMethod]
        public void DisposeWhileLoadingDoesNotFaultLoaderAndReleasesHandle()
        {
            // Large enough that Loader is still reading when Dispose runs.
            var fileName = CreateTempLogFile(lineCount: 400_000);
            try
            {
                var container = new DocumentContainer(
                    fileName,
                    CreateApplicationSettings(),
                    new SearchAutocompleteCache());
                var viewModel = container.GetDocumentViewModel();

                container.Dispose();

                Assert.IsNull(viewModel.LogViewModel.LoadError,
                    $"Unexpected load error during dispose: {viewModel.LogViewModel.LoadError}");

                using (var exclusive = new FileStream(fileName, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    Assert.IsTrue(exclusive.Length > 0);
                }

                File.Delete(fileName);
                Assert.IsFalse(File.Exists(fileName));
            }
            finally
            {
                DeleteIfExists(fileName);
            }
        }

        private static ApplicationSettings CreateApplicationSettings()
        {
            return (ApplicationSettings)Activator.CreateInstance(typeof(ApplicationSettings), true)!;
        }

        private static string CreateTempLogFile(int lineCount)
        {
            var directory = Path.Combine(Path.GetTempPath(), "LogGrokCoreTests");
            Directory.CreateDirectory(directory);
            var fileName = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".log");
            var lines = Enumerable.Range(0, lineCount).Select(i => $"2024-06-01 INFO Log line {i}");
            File.WriteAllLines(fileName, lines);
            return fileName;
        }

        private static void DeleteIfExists(string path)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
