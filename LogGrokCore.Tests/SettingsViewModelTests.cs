using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Packaging;
using System.Linq;
using System.Reflection;
using System.Text;
using LogGrokCore;
using LogGrokCore.Bootstrap;
using LogGrokCore.Colors;
using LogGrokCore.Settings;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Tests
{
    [TestClass]
    public class SettingsViewModelTests
    {
        private const string SettingsYamlWithRules =
            @"Settings:
  ColorSettings:
    Rules:
      - RegexString: '^ERROR'
        ForegroundColor: Red
        BackgroundColor: White
        DarkForegroundColor: OrangeRed
        DarkBackgroundColor: DarkRed
      - RegexString: WARNING
        ForegroundColor: Yellow
        BackgroundColor: Black
        DarkForegroundColor: Gold
        DarkBackgroundColor: DarkOrange
  ViewSettings:
    Theme: Light
  CorrelationSettings:
    Enabled: true
    RulesFolder: rules
  LogFormats:
    - Regex: RuleRegex
";

        private const string SettingsYamlForCorrelation =
            @"Settings:
  ViewSettings:
    Theme: Light
  CorrelationSettings:
    Enabled: true
    RulesFolder: rules
  LogFormats:
    - Regex: RuleRegex
";

        // A rule file with two YAML documents: the base rule, then the correlation rule that counts its matches.
        private const string ErrorStormRuleYaml =
            @"title: Message contains error
id: tr-error-base
detection:
  selection:
    Message|contains: error
  condition: selection
---
title: Error storm in a component
id: tr-error-storm
correlation:
  type: event_count
  rules:
    - tr-error-base
  group-by:
    - Component
  timespan: 1m
  condition: gte 20
";

        private const string TimeoutStormRuleYaml =
            @"title: Message contains timeout
id: tr-timeout-base
detection:
  selection:
    Message|contains: timeout
  condition: selection
---
title: Timeout storm in a component
id: tr-timeout-storm
correlation:
  type: event_count
  rules:
    - tr-timeout-base
  group-by:
    - Component
  timespan: 1m
  condition: gte 20
";

        [TestCleanup]
        public void Cleanup()
        {
            ResetInstance();
        }

        [TestMethod]
        public void SectionsHaveTwoItemsWithTitleAndDescription()
        {
            var viewModel = CreateViewModel();

            Assert.AreEqual(2, viewModel.Sections.Count, "The settings must have two sections.");
            Assert.AreEqual("Appearance", viewModel.Sections[0].Title, "The first section has the wrong title.");
            Assert.AreEqual(
                "Theme and line colors",
                viewModel.Sections[0].Description,
                "The first section has the wrong description.");
            Assert.AreEqual("Correlation rules", viewModel.Sections[1].Title, "The second section has the wrong title.");
            Assert.AreEqual(
                "Auto-run, the folder, and the active rules",
                viewModel.Sections[1].Description,
                "The second section has the wrong description.");
            Assert.AreEqual(0, viewModel.SelectedSectionIndex, "The first section is not selected at the start.");
        }

        [TestMethod]
        public void ThemesContainLightAndDark()
        {
            var viewModel = CreateViewModel();

            CollectionAssert.Contains(viewModel.Themes.ToArray(), "Light", "The Light theme is absent.");
            CollectionAssert.Contains(viewModel.Themes.ToArray(), "Dark", "The Dark theme is absent.");
            Assert.AreEqual(App.ResolvedTheme.Name, viewModel.SelectedTheme, "The resolved theme is not selected at the start.");
        }

        [TestMethod]
        public void SelectedThemeSetterRaisesThemeChangeRequestedOnceWithNewNameAndNotForSameName()
        {
            var viewModel = CreateViewModel();
            var otherThemeName = string.Equals(viewModel.SelectedTheme, "Dark", StringComparison.OrdinalIgnoreCase)
                ? "Light"
                : "Dark";
            var requestedThemes = new List<string>();
            viewModel.ThemeChangeRequested += requestedThemes.Add;

            viewModel.SelectedTheme = otherThemeName;
            viewModel.SelectedTheme = otherThemeName;

            CollectionAssert.AreEqual(
                new[] { otherThemeName },
                requestedThemes,
                "The event must fire once with the new name only.");
        }

        [TestMethod]
        public void ColorRulesMirrorTheRulesOfTheSettings()
        {
            File.WriteAllText(ApplicationSettings.SettingsFileName, SettingsYamlWithRules);

            var viewModel = CreateViewModel();
            var rules = ApplicationSettings.Instance().ColorSettings.Rules;

            Assert.AreEqual(rules.Length, viewModel.ColorRules.Count, "The rule count does not match the settings.");
            for (var i = 0; i < rules.Length; i++)
            {
                var item = viewModel.ColorRules[i];
                Assert.AreEqual(rules[i].RegexString, item.RegexString, $"Rule {i}: RegexString does not match.");
                Assert.AreEqual(rules[i].ForegroundColor, item.ForegroundColor, $"Rule {i}: ForegroundColor does not match.");
                Assert.AreEqual(rules[i].BackgroundColor, item.BackgroundColor, $"Rule {i}: BackgroundColor does not match.");
                Assert.AreEqual(rules[i].DarkForegroundColor, item.DarkForegroundColor, $"Rule {i}: DarkForegroundColor does not match.");
                Assert.AreEqual(rules[i].DarkBackgroundColor, item.DarkBackgroundColor, $"Rule {i}: DarkBackgroundColor does not match.");
            }
        }

        [TestMethod]
        public void ToggleRuleEnabledWritesTheFileAndRebuildsTheRows()
        {
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                File.WriteAllText(ApplicationSettings.SettingsFileName, SettingsYamlWithRules);

                var viewModel = CreateViewModel();
                var changeCount = 0;
                EventHandler handler = (sender, args) => changeCount++;
                ColorSettings.ThemeRulesChanged += handler;
                try
                {
                    Assert.IsTrue(viewModel.ColorRules[0].Enabled, "The rules of the file start enabled.");

                    viewModel.ToggleRuleEnabledCommand.Execute(viewModel.ColorRules[0]);

                    var fileText = File.ReadAllText(ApplicationSettings.SettingsFileName);
                    StringAssert.Contains(fileText, "Enabled: false", "The toggle must write the flag of the rule.");
                    var rules = ApplicationSettings.Instance().ColorSettings.Rules;
                    Assert.IsFalse(rules[0].Enabled, "The toggle must turn the first rule off.");
                    Assert.IsTrue(rules[1].Enabled, "The toggle must keep the other rule enabled.");
                    Assert.IsFalse(viewModel.ColorRules[0].Enabled, "The rows must show the new flag.");
                    Assert.AreEqual(1, changeCount, "The toggle must fire ThemeRulesChanged once.");
                }
                finally
                {
                    ColorSettings.ThemeRulesChanged -= handler;
                }
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        [TestMethod]
        public void CorrelationEnabledChangePersistsTheSettingAtOnce()
        {
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                File.WriteAllText(ApplicationSettings.SettingsFileName, SettingsYamlForCorrelation);

                var viewModel = CreateViewModel();
                var saveCount = 0;
                viewModel.CorrelationSettingsSaved += () => saveCount++;

                viewModel.CorrelationEnabled = false;

                var expectedYaml = SettingsYamlForCorrelation.Replace("Enabled: true", "Enabled: false");
                CollectionAssert.AreEqual(
                    Encoding.UTF8.GetBytes(expectedYaml),
                    File.ReadAllBytes(ApplicationSettings.SettingsFileName),
                    "The change of the switch changed bytes outside of the Enabled line.");
                Assert.AreEqual("rules", viewModel.RulesFolder, "The change of the switch must not change the folder.");
                Assert.AreEqual(1, saveCount, "The CorrelationSettingsSaved event must fire once per change.");
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        [TestMethod]
        public void CorrelationAutoRunChangePersistsTheSettingAtOnce()
        {
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                File.WriteAllText(ApplicationSettings.SettingsFileName, SettingsYamlForCorrelation);

                var viewModel = CreateViewModel();
                var saveCount = 0;
                viewModel.CorrelationSettingsSaved += () => saveCount++;

                viewModel.CorrelationAutoRun = true;

                var expectedYaml = SettingsYamlForCorrelation.Replace(
                    "    RulesFolder: rules",
                    "    RulesFolder: rules" + "\r\n    AutoRun: true");
                CollectionAssert.AreEqual(
                    Encoding.UTF8.GetBytes(expectedYaml),
                    File.ReadAllBytes(ApplicationSettings.SettingsFileName),
                    "The change of the switch changed bytes outside of the new AutoRun line.");
                Assert.AreEqual("rules", viewModel.RulesFolder, "The change of the switch must not change the folder.");
                Assert.AreEqual(1, saveCount, "The CorrelationSettingsSaved event must fire once per change.");
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        [TestMethod]
        public void NewViewModelReadsAutoRunFromTheSettings()
        {
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                var settingsYamlWithAutoRun = SettingsYamlForCorrelation.Replace(
                    "    RulesFolder: rules",
                    "    RulesFolder: rules" + "\r\n    AutoRun: true");
                File.WriteAllText(ApplicationSettings.SettingsFileName, settingsYamlWithAutoRun);

                var viewModel = CreateViewModel();

                Assert.AreEqual(true, viewModel.CorrelationAutoRun, "The view model must read AutoRun from the settings.");
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        [TestMethod]
        public void RulesFolderChangePersistsTheSettingAndRaisesTheEvent()
        {
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                File.WriteAllText(ApplicationSettings.SettingsFileName, SettingsYamlForCorrelation);

                var viewModel = CreateViewModel();
                var saveCount = 0;
                viewModel.CorrelationSettingsSaved += () => saveCount++;

                viewModel.SetRulesFolder("myrules");

                var expectedYaml = SettingsYamlForCorrelation.Replace("RulesFolder: rules", "RulesFolder: myrules");
                CollectionAssert.AreEqual(
                    Encoding.UTF8.GetBytes(expectedYaml),
                    File.ReadAllBytes(ApplicationSettings.SettingsFileName),
                    "The change of the folder changed bytes outside of the RulesFolder line.");
                Assert.AreEqual(true, viewModel.CorrelationEnabled, "The change of the folder must not change the switch.");
                Assert.AreEqual(1, saveCount, "The CorrelationSettingsSaved event must fire once per change.");
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        [TestMethod]
        public void EffectiveRulesFolderIsTheDefaultFolderWhenRulesFolderIsEmpty()
        {
            File.WriteAllText(ApplicationSettings.SettingsFileName, SettingsYamlForCorrelation);

            var viewModel = CreateViewModel();
            Assert.AreEqual("rules", viewModel.EffectiveRulesFolder, "The effective folder must be the user folder when the user folder is set.");

            viewModel.SetRulesFolder(string.Empty);

            Assert.AreEqual(string.Empty, viewModel.RulesFolder, "The user folder must be empty after the reset.");
            Assert.AreEqual(
                HomeDirectoryPathProvider.GetDirectoryFullPath("rules"),
                viewModel.EffectiveRulesFolder,
                "The effective folder must be the default folder when the user folder is empty.");
        }

        [TestMethod]
        public void BrowseRulesFolderCommandRaisesRulesFolderBrowseRequestedOnce()
        {
            var viewModel = CreateViewModel();
            var browseCount = 0;
            viewModel.RulesFolderBrowseRequested += () => browseCount++;

            viewModel.BrowseRulesFolderCommand.Execute(null);

            Assert.AreEqual(1, browseCount, "The event must fire once per command execution.");
        }

        [TestMethod]
        public void RuleCheckBoxChangeWritesKeyIntoDisabledRulesAndANewViewModelShowsTheRowInactive()
        {
            var rulesFolder = CreateRulesFolder();
            try
            {
                // The folder goes into the settings file before the first view model: a new view
                // model reads the folder from the settings singleton, which keeps the value of its first load.
                File.WriteAllText(
                    ApplicationSettings.SettingsFileName,
                    SettingsYamlForCorrelation.Replace("RulesFolder: rules", "RulesFolder: " + rulesFolder));

                var viewModel = CreateViewModel();

                var ruleItem = viewModel.CorrelationRules[0];
                ruleItem.IsActive = false;

                Assert.AreNotEqual(string.Empty, ruleItem.Key, "The row must have a key.");
                CollectionAssert.Contains(
                    ApplicationSettings.Instance().CorrelationSettings.DisabledRules,
                    ruleItem.Key,
                    "The change of the check box must write the key into the settings.");
                StringAssert.Contains(
                    File.ReadAllText(ApplicationSettings.SettingsFileName),
                    ruleItem.Key,
                    "The settings file must contain the key of the disabled rule.");

                var newViewModel = CreateViewModel();
                Assert.IsFalse(
                    newViewModel.CorrelationRules.Single(item => item.Key == ruleItem.Key).IsActive,
                    "A new view model must show the disabled rule as inactive.");
                Assert.AreEqual("2 rules loaded, 1 inactive.", viewModel.LoadedRulesSummary, "The summary must count the inactive rule.");
            }
            finally
            {
                Directory.Delete(rulesFolder, true);
            }
        }

        [TestMethod]
        public void ReloadRulesCommandShowsARuleFileThatWasAddedToTheFolder()
        {
            File.WriteAllText(ApplicationSettings.SettingsFileName, SettingsYamlForCorrelation);
            var addedRulesFolder = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
            Directory.CreateDirectory(addedRulesFolder);
            try
            {
                var viewModel = CreateViewModel();
                viewModel.SetRulesFolder(addedRulesFolder);
                Assert.AreEqual(0, viewModel.CorrelationRules.Count, "The empty folder must give no rows.");

                File.WriteAllText(Path.Combine(addedRulesFolder, "error-storm.yaml"), ErrorStormRuleYaml);
                viewModel.ReloadRulesCommand.Execute(null);

                Assert.AreEqual(1, viewModel.CorrelationRules.Count, "The reload must show the rule of the added file.");
                Assert.AreEqual(
                    "Error storm in a component",
                    viewModel.CorrelationRules[0].Title,
                    "The reload must show the rule of the added file.");
            }
            finally
            {
                Directory.Delete(addedRulesFolder, true);
            }
        }

        // A temp folder with one file per rule text of the tests of the loaded rules.
        private static string CreateRulesFolder()
        {
            var folder = Path.Combine(
                Path.GetTempPath(), "LogGrokCoreTests", "SettingsViewModel_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "error-storm.yaml"), ErrorStormRuleYaml);
            File.WriteAllText(Path.Combine(folder, "timeout-storm.yaml"), TimeoutStormRuleYaml);
            return folder;
        }

        [TestMethod]
        public void AddRuleAndSaveRuleWriteTheRuleToTheFileAndFireThemeRulesChangedOnce()
        {
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                File.WriteAllText(ApplicationSettings.SettingsFileName, SettingsYamlWithRules);

                var viewModel = CreateViewModel();
                var changeCount = 0;
                EventHandler handler = (sender, args) => changeCount++;
                ColorSettings.ThemeRulesChanged += handler;
                try
                {
                    var rulesBefore = viewModel.ColorRules.Count;
                    viewModel.AddRuleCommand.Execute(null);
                    Assert.IsTrue(viewModel.IsEditing, "The add command must open the form.");
                    Assert.IsTrue(viewModel.IsNewRule, "The add command must open the form for a new rule.");

                    viewModel.EditPattern = "timeout";
                    viewModel.EditForegroundColor = "#FF00AA00";
                    viewModel.SaveRuleCommand.Execute(null);

                    var fileText = File.ReadAllText(ApplicationSettings.SettingsFileName);
                    StringAssert.Contains(fileText, "timeout", "The settings file must contain the pattern of the new rule.");
                    StringAssert.Contains(fileText, "#FF00AA00", "The settings file must contain the color of the new rule.");
                    var rules = ApplicationSettings.Instance().ColorSettings.Rules;
                    Assert.AreEqual(rulesBefore + 1, rules.Length, "The save must add one rule.");
                    Assert.AreEqual("timeout", rules[rules.Length - 1].RegexString, "The last rule must be the new rule.");
                    Assert.AreEqual("#FF00AA00", rules[rules.Length - 1].ForegroundColor, "The last rule must carry the new color.");
                    Assert.AreEqual(rulesBefore + 1, viewModel.ColorRules.Count, "The rows must show the new rule.");
                    Assert.AreEqual(1, changeCount, "The save must fire ThemeRulesChanged once.");
                    Assert.IsFalse(viewModel.IsEditing, "The save must close the form.");
                    Assert.AreEqual(string.Empty, viewModel.RuleError, "A successful save must leave no error.");
                }
                finally
                {
                    ColorSettings.ThemeRulesChanged -= handler;
                }
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        [TestMethod]
        public void SaveWithABadPatternSetsRuleErrorAndChangesNothing()
        {
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                File.WriteAllText(ApplicationSettings.SettingsFileName, SettingsYamlWithRules);

                var viewModel = CreateViewModel();
                var changeCount = 0;
                EventHandler handler = (sender, args) => changeCount++;
                ColorSettings.ThemeRulesChanged += handler;
                try
                {
                    var fileBytesBefore = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
                    viewModel.AddRuleCommand.Execute(null);
                    viewModel.EditPattern = "(non-closed";
                    viewModel.EditForegroundColor = "#FF00AA00";

                    viewModel.SaveRuleCommand.Execute(null);

                    Assert.AreNotEqual(string.Empty, viewModel.RuleError, "The failed check must set the error.");
                    Assert.IsTrue(viewModel.IsEditing, "A failed save must keep the form open.");
                    CollectionAssert.AreEqual(
                        fileBytesBefore,
                        File.ReadAllBytes(ApplicationSettings.SettingsFileName),
                        "A failed check must not change the settings file.");
                    Assert.AreEqual(2, viewModel.ColorRules.Count, "A failed check must not change the rows.");
                    Assert.AreEqual(0, changeCount, "A failed check must not fire ThemeRulesChanged.");
                }
                finally
                {
                    ColorSettings.ThemeRulesChanged -= handler;
                }
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        [TestMethod]
        public void SaveWithABadColorSetsRuleErrorAndChangesNothing()
        {
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                File.WriteAllText(ApplicationSettings.SettingsFileName, SettingsYamlWithRules);

                var viewModel = CreateViewModel();
                var changeCount = 0;
                EventHandler handler = (sender, args) => changeCount++;
                ColorSettings.ThemeRulesChanged += handler;
                try
                {
                    var fileBytesBefore = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
                    viewModel.AddRuleCommand.Execute(null);
                    viewModel.EditPattern = "timeout";
                    viewModel.EditForegroundColor = "NotAColor";

                    viewModel.SaveRuleCommand.Execute(null);

                    Assert.AreNotEqual(string.Empty, viewModel.RuleError, "The failed check must set the error.");
                    Assert.IsTrue(viewModel.IsEditing, "A failed save must keep the form open.");
                    CollectionAssert.AreEqual(
                        fileBytesBefore,
                        File.ReadAllBytes(ApplicationSettings.SettingsFileName),
                        "A failed check must not change the settings file.");
                    Assert.AreEqual(0, changeCount, "A failed check must not fire ThemeRulesChanged.");
                }
                finally
                {
                    ColorSettings.ThemeRulesChanged -= handler;
                }
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        [TestMethod]
        public void EditRuleChangesTheValuesOfTheRowInTheFile()
        {
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                File.WriteAllText(ApplicationSettings.SettingsFileName, SettingsYamlWithRules);

                var viewModel = CreateViewModel();
                var changeCount = 0;
                EventHandler handler = (sender, args) => changeCount++;
                ColorSettings.ThemeRulesChanged += handler;
                try
                {
                    viewModel.EditRuleCommand.Execute(viewModel.ColorRules[0]);
                    Assert.IsTrue(viewModel.IsEditing, "The edit command must open the form.");
                    Assert.IsFalse(viewModel.IsNewRule, "The edit command must open the form for the row.");
                    Assert.AreEqual("^ERROR", viewModel.EditPattern, "The form must show the pattern of the row.");
                    Assert.AreEqual("Red", viewModel.EditForegroundColor, "The form must show the foreground of the row.");

                    viewModel.EditPattern = "^FATAL";
                    viewModel.EditForegroundColor = "Crimson";
                    viewModel.SaveRuleCommand.Execute(null);

                    var fileText = File.ReadAllText(ApplicationSettings.SettingsFileName);
                    StringAssert.Contains(fileText, "^FATAL", "The settings file must contain the new pattern.");
                    StringAssert.Contains(fileText, "Crimson", "The settings file must contain the new foreground.");
                    Assert.IsFalse(fileText.Contains("^ERROR"), "The settings file must not keep the old pattern.");
                    var rules = ApplicationSettings.Instance().ColorSettings.Rules;
                    Assert.AreEqual(2, rules.Length, "The edit must keep the rule count.");
                    Assert.AreEqual("^FATAL", rules[0].RegexString, "The first rule must carry the new pattern.");
                    Assert.AreEqual("Crimson", rules[0].ForegroundColor, "The first rule must carry the new foreground.");
                    Assert.AreEqual(1, changeCount, "The save must fire ThemeRulesChanged once.");
                }
                finally
                {
                    ColorSettings.ThemeRulesChanged -= handler;
                }
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        [TestMethod]
        public void DeleteRuleRemovesTheRowFromTheFile()
        {
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                File.WriteAllText(ApplicationSettings.SettingsFileName, SettingsYamlWithRules);

                var viewModel = CreateViewModel();
                var changeCount = 0;
                EventHandler handler = (sender, args) => changeCount++;
                ColorSettings.ThemeRulesChanged += handler;
                try
                {
                    viewModel.DeleteRuleCommand.Execute(viewModel.ColorRules[0]);

                    var fileText = File.ReadAllText(ApplicationSettings.SettingsFileName);
                    Assert.IsFalse(fileText.Contains("^ERROR"), "The settings file must not keep the deleted rule.");
                    var rules = ApplicationSettings.Instance().ColorSettings.Rules;
                    Assert.AreEqual(1, rules.Length, "The delete must remove one rule.");
                    Assert.AreEqual("WARNING", rules[0].RegexString, "The delete must keep the other rule.");
                    Assert.AreEqual(1, viewModel.ColorRules.Count, "The rows must show one row less.");
                    Assert.AreEqual(1, changeCount, "The delete must fire ThemeRulesChanged once.");
                }
                finally
                {
                    ColorSettings.ThemeRulesChanged -= handler;
                }
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        private static SettingsViewModel CreateViewModel()
        {
            EnsurePackUriSchemeIsRegistered();
            return new SettingsViewModel();
        }

        // The Themes dictionary of App uses pack URIs. The pack scheme parser registers
        // itself on the first use of the packaging API. The test runner has no WPF application.
        private static void EnsurePackUriSchemeIsRegistered()
        {
            PackUriHelper.CreatePartUri(new Uri("/setup", UriKind.Relative));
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
