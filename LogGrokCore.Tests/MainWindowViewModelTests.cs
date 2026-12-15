using System;
using System.IO;
using System.IO.Packaging;
using System.Threading;
using LogGrokCore.MarkedLines;
using LogGrokCore.Search;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Tests
{
    [TestClass]
    public class MainWindowViewModelTests
    {
        private static string CreateTempLogFile()
        {
            var directory = Path.Combine(Path.GetTempPath(), "LogGrokCoreTests");
            Directory.CreateDirectory(directory);
            var fileName = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".log");
            File.WriteAllText(fileName, "Log line one.\nLog line two.\nLog line three.\n");
            return fileName;
        }

        private static MainWindowViewModel CreateViewModel()
        {
            EnsurePackUriSchemeIsRegistered();
            // ApplicationSettings has a private parameterless constructor.
            var applicationSettings =
                (ApplicationSettings)Activator.CreateInstance(typeof(ApplicationSettings), true)!;
            return new MainWindowViewModel(
                applicationSettings,
                new SearchAutocompleteCache(),
                documents => new MarkedLinesViewModel(documents));
        }

        // The settings view model reads the theme dictionary of App with pack URIs.
        // The pack scheme parser registers itself on the first use of the packaging API.
        private static void EnsurePackUriSchemeIsRegistered()
        {
            PackUriHelper.CreatePartUri(new Uri("/setup", UriKind.Relative));
        }

        private static void WaitUntilFileIsNotLocked(string fileName)
        {
            for (var attempt = 0; attempt < 100; ++attempt)
            {
                try
                {
                    File.Delete(fileName);
                    return;
                }
                catch (IOException)
                {
                    Thread.Sleep(50);
                }
            }

            Assert.Fail($"File {fileName} is still locked, the document is not disposed.");
        }

        [TestMethod]
        public void RemovingDocumentDisposesIt()
        {
            var fileName = CreateTempLogFile();
            try
            {
                using var viewModel = CreateViewModel();
                viewModel.AddDocument(fileName);
                Assert.AreEqual(1, viewModel.Documents.Count);

                viewModel.Documents.RemoveAt(0);
                Assert.AreEqual(0, viewModel.Documents.Count);

                WaitUntilFileIsNotLocked(fileName);
            }
            finally
            {
                if (File.Exists(fileName)) File.Delete(fileName);
            }
        }

        [TestMethod]
        public void DisposeDisposesAllDocuments()
        {
            var firstFileName = CreateTempLogFile();
            var secondFileName = CreateTempLogFile();
            try
            {
                using var viewModel = CreateViewModel();
                viewModel.AddDocument(firstFileName);
                viewModel.AddDocument(secondFileName);
                Assert.AreEqual(2, viewModel.Documents.Count);

                viewModel.Dispose();
                Assert.AreEqual(0, viewModel.Documents.Count);

                WaitUntilFileIsNotLocked(firstFileName);
                WaitUntilFileIsNotLocked(secondFileName);
            }
            finally
            {
                if (File.Exists(firstFileName)) File.Delete(firstFileName);
                if (File.Exists(secondFileName)) File.Delete(secondFileName);
            }
        }

        [TestMethod]
        public void DisposedDocumentIsNotDisposedAgainAtExit()
        {
            var fileName = CreateTempLogFile();
            try
            {
                using var viewModel = CreateViewModel();
                viewModel.AddDocument(fileName);

                viewModel.Documents.RemoveAt(0);
                viewModel.Dispose();

                WaitUntilFileIsNotLocked(fileName);
            }
            finally
            {
                if (File.Exists(fileName)) File.Delete(fileName);
            }
        }

        [TestMethod]
        public void ShowSettingsCommandRaisesShowSettingsRequestedOnce()
        {
            using var viewModel = CreateViewModel();
            var callCount = 0;
            viewModel.ShowSettingsRequested += (_, _) => ++callCount;

            viewModel.ShowSettingsCommand.Execute(null);

            Assert.AreEqual(1, callCount);
        }

        [TestMethod]
        public void SettingsViewModelIsNotNull()
        {
            using var viewModel = CreateViewModel();

            Assert.IsNotNull(viewModel.SettingsViewModel);
        }
    }
}
