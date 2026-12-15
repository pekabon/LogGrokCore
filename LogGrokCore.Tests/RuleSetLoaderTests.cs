using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using LogGrokCore;
using LogGrokCore.Correlation;
using LogGrokCore.Correlator.Sigma;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Tests
{
    [TestClass]
    public class RuleSetLoaderTests
    {
        private const string BaseRuleYaml =
            @"title: Test Rule One
id: tr-one
detection:
  condition: selection
  selection:
    EventID: 4625
";

        private const string SecondRuleYaml =
            @"title: Test Rule Two
id: tr-two
detection:
  keywords:
    - failed
  condition: keywords
";

        private const string ThirdRuleYaml =
            @"title: Test Rule Three
id: tr-three
detection:
  condition: selection
  selection:
    EventID: 4625
";

        private const string BrokenRuleYaml =
            @"title: Broken Rule
";

        private const string CorrelationSettingsYaml =
            @"Settings:
  CorrelationSettings:
    RulesFolder: sigma-rules-folder
";

        private static readonly List<string> TempFolders = new();

        [TestCleanup]
        public void Cleanup()
        {
            ResetInstance();
        }

        [ClassCleanup]
        public static void CleanupTempFolders()
        {
            foreach (var folder in TempFolders)
            {
                try
                {
                    Directory.Delete(folder, true);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                }
            }

            TempFolders.Clear();
        }

        [TestMethod]
        public void RulesFolderIsEmptyByDefault()
        {
            Assert.AreEqual(string.Empty, new CorrelationSettings().RulesFolder);
        }

        [TestMethod]
        public void CorrelationSettingsSectionBindsToApplicationSettings()
        {
            File.WriteAllText(ApplicationSettings.SettingsFileName, CorrelationSettingsYaml);

            var settings = ApplicationSettings.Instance();

            Assert.IsNotNull(settings.CorrelationSettings);
            Assert.AreEqual("sigma-rules-folder", settings.CorrelationSettings.RulesFolder);
        }

        [TestMethod]
        public void MissingCorrelationSettingsSectionKeepsDefaultRulesFolder()
        {
            File.WriteAllText(ApplicationSettings.SettingsFileName, "Settings:\n  ViewSettings:\n    Theme: Light\n");

            var settings = ApplicationSettings.Instance();

            Assert.IsNotNull(settings.CorrelationSettings);
            Assert.AreEqual(string.Empty, settings.CorrelationSettings.RulesFolder);
        }

        [TestMethod]
        public void LoadWithEmptyRulesFolderCreatesRulesFolderInApplicationDataDirectory()
        {
            var expected = HomeDirectoryPathProvider.GetDirectoryFullPath("rules");
            var applicationFolder = CreateTempFolder();

            RuleSetLoader.Load(null, out _, applicationFolder);
            RuleSetLoader.Load(string.Empty, out _, applicationFolder);

            Assert.IsTrue(Directory.Exists(expected));
        }

        // An empty folder of the user and a folder of the application with a file:
        // the rules of that folder load and the load used that folder.
        [TestMethod]
        public void LoadWithEmptyUserFolderUsesApplicationRulesFolder()
        {
            var userFolder = CreateTempFolder();
            var applicationFolder = CreateTempFolder();
            File.WriteAllText(Path.Combine(applicationFolder, "a.yaml"), BaseRuleYaml);
            File.WriteAllText(Path.Combine(applicationFolder, "b.yml"), SecondRuleYaml);

            var ruleSet = RuleSetLoader.LoadUserFolder(userFolder, applicationFolder, out var resolved);

            Assert.AreEqual(applicationFolder, resolved);
            Assert.AreEqual(2, ruleSet.Rules.Count);
            Assert.AreEqual(0, ruleSet.Errors.Count);
            Assert.IsNotNull(ruleSet.FindRule("tr-one"));
            Assert.IsNotNull(ruleSet.FindRule("tr-two"));
        }

        // A file in the folder of the user wins: the loader does not read the folder of the application.
        [TestMethod]
        public void LoadWithRuleFileInUserFolderDoesNotReadApplicationRulesFolder()
        {
            var userFolder = CreateTempFolder();
            var applicationFolder = CreateTempFolder();
            File.WriteAllText(Path.Combine(userFolder, "a.yaml"), BaseRuleYaml);
            File.WriteAllText(Path.Combine(applicationFolder, "b.yaml"), SecondRuleYaml);

            var ruleSet = RuleSetLoader.LoadUserFolder(userFolder, applicationFolder, out var resolved);

            Assert.AreEqual(userFolder, resolved);
            Assert.AreEqual(1, ruleSet.Rules.Count);
            Assert.AreEqual(0, ruleSet.Errors.Count);
            Assert.IsNotNull(ruleSet.FindRule("tr-one"));
            Assert.IsNull(ruleSet.FindRule("tr-two"));
        }

        // No file in the two folders: one error line that names the two folders.
        [TestMethod]
        public void LoadWithNoRuleFileInUserFolderAndApplicationFolderGivesOneLineWithTheTwoFolders()
        {
            var userFolder = CreateTempFolder();
            var applicationFolder = CreateTempFolder();

            var ruleSet = RuleSetLoader.LoadUserFolder(userFolder, applicationFolder, out var resolved);

            Assert.AreEqual(applicationFolder, resolved);
            Assert.AreEqual(0, ruleSet.Rules.Count);
            Assert.AreEqual(0, ruleSet.CorrelationRules.Count);
            Assert.AreEqual(1, ruleSet.Errors.Count);
            StringAssert.Contains(ruleSet.Errors[0], userFolder);
            StringAssert.Contains(ruleSet.Errors[0], applicationFolder);
        }

        [TestMethod]
        public void LoadWithRelativeRulesFolderResolvesAgainstApplicationDirectory()
        {
            const string relative = "TestRuleSets\\relative-rules";
            TempFolders.Add(PathHelpers.GetLocalFilePath(relative));

            var ruleSet = RuleSetLoader.Load(relative, out var resolved);

            Assert.AreEqual(PathHelpers.GetLocalFilePath(relative), resolved);
            Assert.IsTrue(Directory.Exists(resolved));
            Assert.AreEqual(1, ruleSet.Errors.Count);
        }

        [TestMethod]
        public void LoadReadsYamlAndYmlFilesIncludingSubfolders()
        {
            var folder = CreateTempFolder();
            File.WriteAllText(Path.Combine(folder, "a.yaml"), BaseRuleYaml);
            File.WriteAllText(Path.Combine(folder, "b.yml"), SecondRuleYaml);
            var subfolder = Directory.CreateDirectory(Path.Combine(folder, "sub"));
            File.WriteAllText(Path.Combine(subfolder.FullName, "c.yaml"), ThirdRuleYaml);
            File.WriteAllText(Path.Combine(folder, "ignored.txt"), "not a rule");

            var ruleSet = RuleSetLoader.Load(folder, out var resolved);

            Assert.AreEqual(folder, resolved);
            Assert.AreEqual(3, ruleSet.Rules.Count);
            Assert.AreEqual(0, ruleSet.Errors.Count);
            Assert.IsNotNull(ruleSet.FindRule("tr-one"));
            Assert.IsNotNull(ruleSet.FindRule("tr-two"));
            Assert.IsNotNull(ruleSet.FindRule("tr-three"));
        }

        [TestMethod]
        public void LoadReportsDefectsWithTheNameOfTheFile()
        {
            var folder = CreateTempFolder();
            File.WriteAllText(Path.Combine(folder, "good.yaml"), BaseRuleYaml);
            File.WriteAllText(Path.Combine(folder, "bad.yaml"), BrokenRuleYaml);

            var ruleSet = RuleSetLoader.Load(folder, out _);

            Assert.AreEqual(1, ruleSet.Rules.Count);
            Assert.AreEqual(1, ruleSet.Errors.Count);
            StringAssert.Contains(ruleSet.Errors[0], "bad.yaml");
        }

        [TestMethod]
        public void LoadReportsUnreadableFileAndLoadsTheOtherFiles()
        {
            var folder = CreateTempFolder();
            var lockedPath = Path.Combine(folder, "locked.yaml");
            File.WriteAllText(lockedPath, BaseRuleYaml);
            File.WriteAllText(Path.Combine(folder, "good.yaml"), SecondRuleYaml);

            using (File.Open(lockedPath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var ruleSet = RuleSetLoader.Load(folder, out _);

                Assert.AreEqual(1, ruleSet.Rules.Count);
                Assert.AreEqual(1, ruleSet.Errors.Count);
                StringAssert.Contains(ruleSet.Errors[0], "locked.yaml");
            }
        }

        [TestMethod]
        public void LoadOnFolderWithoutRuleFilesGivesEmptyRuleSetAndOneLine()
        {
            var folder = CreateTempFolder();

            SigmaRuleSet ruleSet = RuleSetLoader.Load(folder, out var resolved);

            Assert.AreEqual(folder, resolved);
            Assert.AreEqual(0, ruleSet.Rules.Count);
            Assert.AreEqual(0, ruleSet.CorrelationRules.Count);
            Assert.AreEqual(1, ruleSet.Errors.Count);
            StringAssert.Contains(ruleSet.Errors[0], resolved);
        }

        [TestMethod]
        public void LoadCreatesMissingFolder()
        {
            var folder = Path.Combine(
                Path.GetTempPath(), "LogGrokCoreTests", "RuleSetLoader_" + Guid.NewGuid().ToString("N"));
            TempFolders.Add(folder);
            Assert.IsFalse(Directory.Exists(folder));

            var ruleSet = RuleSetLoader.Load(folder, out var resolved);

            Assert.AreEqual(folder, resolved);
            Assert.IsTrue(Directory.Exists(resolved));
            Assert.AreEqual(1, ruleSet.Errors.Count);
        }

        [TestMethod]
        public void LoadWithInvalidCharacterInFolderNameGivesErrorLineInsteadOfException()
        {
            var folder = CreateTempFolder();
            var badFolder = Path.Combine(folder, "bad|name");

            SigmaRuleSet ruleSet = RuleSetLoader.Load(badFolder, out _);

            Assert.AreEqual(0, ruleSet.Rules.Count);
            Assert.AreEqual(1, ruleSet.Errors.Count);
            StringAssert.Contains(ruleSet.Errors[0], badFolder);
        }

        [TestMethod]
        public void LoadOnFileInsteadOfFolderGivesErrorLineInsteadOfException()
        {
            var folder = CreateTempFolder();
            var filePath = Path.Combine(folder, "placeholder.txt");
            File.WriteAllText(filePath, "not a folder");

            SigmaRuleSet ruleSet = RuleSetLoader.Load(filePath, out _);

            Assert.AreEqual(0, ruleSet.Rules.Count);
            Assert.AreEqual(1, ruleSet.Errors.Count);
            StringAssert.Contains(ruleSet.Errors[0], filePath);
        }

        [TestMethod]
        public void LoadWithUnsupportedPathFormatGivesErrorLineInsteadOfException()
        {
            var badPath = Path.Combine(Path.GetTempPath(), "LogGrokCoreTests", "bad\0path");

            SigmaRuleSet ruleSet = RuleSetLoader.Load(badPath, out _);

            Assert.AreEqual(0, ruleSet.Rules.Count);
            Assert.AreEqual(1, ruleSet.Errors.Count);
            StringAssert.Contains(ruleSet.Errors[0], "bad\0path");
        }

        private static string CreateTempFolder()
        {
            var folder = Path.Combine(
                Path.GetTempPath(), "LogGrokCoreTests", "RuleSetLoader_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            TempFolders.Add(folder);
            return folder;
        }

        private static void ResetInstance()
        {
            var instanceField = typeof(ApplicationSettings).GetField(
                "instance",
                BindingFlags.NonPublic | BindingFlags.Static);
            instanceField!.SetValue(null, null);
        }
    }
}
