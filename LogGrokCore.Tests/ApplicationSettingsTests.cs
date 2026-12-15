using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using LogGrokCore;
using LogGrokCore.Colors;
using LogGrokCore.Colors.Configuration;
using LogGrokCore.Controls;
using LogGrokCore.Data;
using LogGrokCore.Data.Virtualization;
using LogGrokCore.Search;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NLog;
using NLog.Config;
using NLog.Targets;

namespace LogGrokCore.Tests
{
    [TestClass]
    public class ApplicationSettingsTests
    {
        private const string ValidSettingsYaml =
            @"Settings:
  ColorSettings:
    Rules:
      - RegexString: RuleBeforeReload
";

        private const string DamagedSettingsYaml = "{ not: [ valid: yaml";

        private const int ReloadTimeoutMilliseconds = 10000;

        [TestCleanup]
        public void Cleanup()
        {
            RestoreDefaultLogConfiguration();
            ResetInstance();
        }

        [TestMethod]
        public void InstanceDamagedFileStartsWithDefaultsAndLogsError()
        {
            File.WriteAllText(ApplicationSettings.SettingsFileName, DamagedSettingsYaml);
            var errorRecords = CaptureErrorRecords();

            var settings = ApplicationSettings.Instance();

            Assert.IsNotNull(settings);
            Assert.AreEqual(0, settings.LogFormats.Length);
            Assert.IsNotNull(settings.ColorSettings);
            Assert.AreEqual(0, settings.ColorSettings.Rules.Length);
            Assert.IsTrue(
                HasSettingsLoadError(errorRecords.Records),
                "The error record is absent in the log: " + string.Join(Environment.NewLine, errorRecords.Records));
        }

        [TestMethod]
        public void ReloadDamagedFileKeepsEarlierSettingsAndDoesNotCrash()
        {
            File.WriteAllText(ApplicationSettings.SettingsFileName, ValidSettingsYaml);
            var errorRecords = CaptureErrorRecords();

            var settings = ApplicationSettings.Instance();

            Assert.AreEqual(1, settings.ColorSettings.Rules.Length);
            Assert.AreEqual("RuleBeforeReload", settings.ColorSettings.Rules[0].RegexString);

            File.WriteAllText(ApplicationSettings.SettingsFileName, DamagedSettingsYaml);

            Assert.IsTrue(
                WaitForSettingsLoadError(errorRecords),
                "The reload of the damaged file did not happen in time.");

            Assert.AreEqual(1, settings.ColorSettings.Rules.Length);
            Assert.AreEqual("RuleBeforeReload", settings.ColorSettings.Rules[0].RegexString);
        }

        [TestMethod]
        public void PersistThemeRewritesOnlyThemeLine()
        {
            const string settingsYaml =
                @"Settings:
  ColorSettings:
    Rules:
      - RegexString: RuleBeforeReload
  ViewSettings:
    BigLine: prune
    BigLineSize: 4096
    Theme: Light
  LogFormats:
    - Regex: RuleRegex
";
            File.WriteAllText(ApplicationSettings.SettingsFileName, settingsYaml);
            var originalBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);

            var settings = ApplicationSettings.Instance();
            settings.PersistTheme("Dark");

            var expectedYaml = settingsYaml.Replace("Theme: Light", "Theme: Dark");
            CollectionAssert.AreEqual(
                Encoding.UTF8.GetBytes(expectedYaml),
                File.ReadAllBytes(ApplicationSettings.SettingsFileName),
                "The persist changed bytes outside of the Theme line.");

            settings.PersistTheme("Light");
            CollectionAssert.AreEqual(
                originalBytes,
                File.ReadAllBytes(ApplicationSettings.SettingsFileName),
                "The persist back to Light did not restore the original bytes.");
        }

        [TestMethod]
        public void PersistCorrelationSettingsRewritesOnlyEnabledAndRulesFolderLines()
        {
            const string settingsYaml =
                @"Settings:
  ColorSettings:
    Rules:
      - RegexString: RuleBeforeReload
  ViewSettings:
    Theme: Light
  CorrelationSettings:
    Enabled: true
    RulesFolder: rules
  LogFormats:
    - Regex: RuleRegex
";
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                File.WriteAllText(ApplicationSettings.SettingsFileName, settingsYaml);
                var originalBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);

                var settings = ApplicationSettings.Instance();
                settings.PersistCorrelationSettings(false, "myrules");

                var expectedYaml = settingsYaml
                    .Replace("Enabled: true", "Enabled: false")
                    .Replace("RulesFolder: rules", "RulesFolder: myrules");
                CollectionAssert.AreEqual(
                    Encoding.UTF8.GetBytes(expectedYaml),
                    File.ReadAllBytes(ApplicationSettings.SettingsFileName),
                    "The persist changed bytes outside of the Enabled and RulesFolder lines.");

                settings.PersistCorrelationSettings(true, "rules");
                CollectionAssert.AreEqual(
                    originalBytes,
                    File.ReadAllBytes(ApplicationSettings.SettingsFileName),
                    "The persist back did not restore the original bytes.");
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        [TestMethod]
        public void PersistCorrelationSettingsAddsAbsentLinesInTheSection()
        {
            const string settingsYaml =
                @"Settings:
  ViewSettings:
    Theme: Light
  CorrelationSettings:
    # The folder with the rule files.
  LogFormats:
    - Regex: RuleRegex
";
            const string expectedYaml =
                @"Settings:
  ViewSettings:
    Theme: Light
  CorrelationSettings:
    # The folder with the rule files.
    Enabled: false
    RulesFolder:
  LogFormats:
    - Regex: RuleRegex
";
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                File.WriteAllText(ApplicationSettings.SettingsFileName, settingsYaml);

                var settings = ApplicationSettings.Instance();
                settings.PersistCorrelationSettings(false, string.Empty);

                CollectionAssert.AreEqual(
                    Encoding.UTF8.GetBytes(expectedYaml),
                    File.ReadAllBytes(ApplicationSettings.SettingsFileName),
                    "The absent lines were not added inside the CorrelationSettings section.");
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        [TestMethod]
        public void PersistCorrelationSettingsAddsAbsentSectionBeforeLogFormats()
        {
            const string settingsYaml =
                @"Settings:
  ViewSettings:
    Theme: Light
  LogFormats:
    - Regex: RuleRegex
";
            const string expectedYaml =
                @"Settings:
  ViewSettings:
    Theme: Light
  CorrelationSettings:
    Enabled: true
    RulesFolder: rules
  LogFormats:
    - Regex: RuleRegex
";
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                File.WriteAllText(ApplicationSettings.SettingsFileName, settingsYaml);

                var settings = ApplicationSettings.Instance();
                settings.PersistCorrelationSettings(true, "rules");

                CollectionAssert.AreEqual(
                    Encoding.UTF8.GetBytes(expectedYaml),
                    File.ReadAllBytes(ApplicationSettings.SettingsFileName),
                    "The absent section was not added before LogFormats.");
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        [TestMethod]
        public void PersistCorrelationSettingsWritesEmptyRulesFolderValue()
        {
            const string settingsYaml =
                @"Settings:
  CorrelationSettings:
    Enabled: true
    RulesFolder: rules
  LogFormats:
    - Regex: RuleRegex
";
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                File.WriteAllText(ApplicationSettings.SettingsFileName, settingsYaml);

                var settings = ApplicationSettings.Instance();
                settings.PersistCorrelationSettings(true, string.Empty);

                var expectedYaml = settingsYaml.Replace("RulesFolder: rules", "RulesFolder:");
                CollectionAssert.AreEqual(
                    Encoding.UTF8.GetBytes(expectedYaml),
                    File.ReadAllBytes(ApplicationSettings.SettingsFileName),
                    "The empty folder was not written as the empty value.");
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        [TestMethod]
        public void PersistCorrelationSettingsRewritesEnabledRulesFolderAndDisabledRulesBlock()
        {
            const string settingsYaml =
                @"Settings:
  ViewSettings:
    Theme: Light
  CorrelationSettings:
    Enabled: true
    RulesFolder: rules
    DisabledRules:
      - ""old-rule-a""
      - ""old-rule-b""
  LogFormats:
    - Regex: RuleRegex
";
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                File.WriteAllText(ApplicationSettings.SettingsFileName, settingsYaml);
                var originalBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);

                var settings = ApplicationSettings.Instance();
                settings.PersistCorrelationSettings(false, "myrules", new[] { "new-rule-a", "new-rule-b" });

                var expectedYaml = settingsYaml
                    .Replace("Enabled: true", "Enabled: false")
                    .Replace("RulesFolder: rules", "RulesFolder: myrules")
                    .Replace("- \"old-rule-a\"", "- \"new-rule-a\"")
                    .Replace("- \"old-rule-b\"", "- \"new-rule-b\"");
                CollectionAssert.AreEqual(
                    Encoding.UTF8.GetBytes(expectedYaml),
                    File.ReadAllBytes(ApplicationSettings.SettingsFileName),
                    "The persist changed bytes outside of the Enabled, RulesFolder, and DisabledRules lines.");

                settings.PersistCorrelationSettings(true, "rules", new[] { "old-rule-a", "old-rule-b" });
                CollectionAssert.AreEqual(
                    originalBytes,
                    File.ReadAllBytes(ApplicationSettings.SettingsFileName),
                    "The persist back did not restore the original bytes.");
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        [TestMethod]
        public void PersistCorrelationSettingsWithoutListLeavesTheDisabledRulesBlockAsItIs()
        {
            const string settingsYaml =
                @"Settings:
  CorrelationSettings:
    Enabled: true
    RulesFolder: rules
    DisabledRules:
      - ""old-rule""
  LogFormats:
    - Regex: RuleRegex
";
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                File.WriteAllText(ApplicationSettings.SettingsFileName, settingsYaml);

                var settings = ApplicationSettings.Instance();
                settings.PersistCorrelationSettings(false, "myrules");

                var expectedYaml = settingsYaml
                    .Replace("Enabled: true", "Enabled: false")
                    .Replace("RulesFolder: rules", "RulesFolder: myrules");
                CollectionAssert.AreEqual(
                    Encoding.UTF8.GetBytes(expectedYaml),
                    File.ReadAllBytes(ApplicationSettings.SettingsFileName),
                    "The persist without a list changed the DisabledRules block.");
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        [TestMethod]
        public void PersistCorrelationSettingsInsertsAbsentDisabledRulesBlock()
        {
            const string settingsYaml =
                @"Settings:
  CorrelationSettings:
    Enabled: true
    RulesFolder: rules
  LogFormats:
    - Regex: RuleRegex
";
            const string expectedYaml =
                @"Settings:
  CorrelationSettings:
    Enabled: true
    RulesFolder: rules
    DisabledRules:
      - ""rule-a""
      - ""rule-b""
  LogFormats:
    - Regex: RuleRegex
";
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                File.WriteAllText(ApplicationSettings.SettingsFileName, settingsYaml);

                var settings = ApplicationSettings.Instance();
                settings.PersistCorrelationSettings(true, "rules", new[] { "rule-a", "rule-b" });

                CollectionAssert.AreEqual(
                    Encoding.UTF8.GetBytes(expectedYaml),
                    File.ReadAllBytes(ApplicationSettings.SettingsFileName),
                    "The absent DisabledRules block was not added inside the CorrelationSettings section.");
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        [TestMethod]
        public void PersistCorrelationSettingsWritesAnEmptyListAsAnEmptySequence()
        {
            const string settingsYaml =
                @"Settings:
  CorrelationSettings:
    Enabled: true
    RulesFolder: rules
    DisabledRules:
      - ""old-rule""
  LogFormats:
    - Regex: RuleRegex
";
            const string expectedYaml =
                @"Settings:
  CorrelationSettings:
    Enabled: true
    RulesFolder: rules
    DisabledRules: []
  LogFormats:
    - Regex: RuleRegex
";
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                File.WriteAllText(ApplicationSettings.SettingsFileName, settingsYaml);

                var settings = ApplicationSettings.Instance();
                settings.PersistCorrelationSettings(true, "rules", Array.Empty<string>());

                CollectionAssert.AreEqual(
                    Encoding.UTF8.GetBytes(expectedYaml),
                    File.ReadAllBytes(ApplicationSettings.SettingsFileName),
                    "The empty list was not written as an empty sequence.");
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        [TestMethod]
        public void PersistColorRulesRoundTripsFiveRulesThroughTheYamlConfiguration()
        {
            var rules = new[]
            {
                new ColorRule { RegexString = "\\tERR\\t", ForegroundColor = "Red", DarkForegroundColor = "#FFFF6B6B" },
                new ColorRule { RegexString = "(?i)fatal", BackgroundColor = "#FFCD5C5C", DarkBackgroundColor = "#FF5A2B2B" },
                new ColorRule { RegexString = "say \"hi\"" },
                new ColorRule { RegexString = "Error#42" },
                new ColorRule { RegexString = "two words", ForegroundColor = "Spring Green" }
            };
            const string settingsYaml =
                @"Settings:
  ColorSettings:
    Rules:
      - RegexString: RuleBeforeSave
";
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                File.WriteAllText(ApplicationSettings.SettingsFileName, settingsYaml);

                var settings = ApplicationSettings.Instance();
                Assert.IsTrue(settings.PersistColorRules(rules));

                ResetInstance();
                var reloaded = ApplicationSettings.Instance();
                Assert.AreEqual(rules.Length, reloaded.ColorSettings.Rules.Length);
                for (var i = 0; i < rules.Length; i++)
                {
                    Assert.AreEqual(rules[i].RegexString, reloaded.ColorSettings.Rules[i].RegexString, $"Rule {i}: RegexString");
                    Assert.AreEqual(rules[i].ForegroundColor, reloaded.ColorSettings.Rules[i].ForegroundColor, $"Rule {i}: ForegroundColor");
                    Assert.AreEqual(rules[i].BackgroundColor, reloaded.ColorSettings.Rules[i].BackgroundColor, $"Rule {i}: BackgroundColor");
                    Assert.AreEqual(rules[i].DarkForegroundColor, reloaded.ColorSettings.Rules[i].DarkForegroundColor, $"Rule {i}: DarkForegroundColor");
                    Assert.AreEqual(rules[i].DarkBackgroundColor, reloaded.ColorSettings.Rules[i].DarkBackgroundColor, $"Rule {i}: DarkBackgroundColor");
                }
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        [TestMethod]
        public void PersistColorRulesRoundTripsEnabledAndAnAbsentFieldReadsAsTrue()
        {
            const string settingsYaml =
                @"Settings:
  ColorSettings:
    Rules:
      - RegexString: RuleWithoutEnabledField
";
            var rules = new[]
            {
                new ColorRule { RegexString = "EnabledRule", ForegroundColor = "Red", Enabled = true },
                new ColorRule { RegexString = "DisabledRule", ForegroundColor = "Red", Enabled = false }
            };
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                File.WriteAllText(ApplicationSettings.SettingsFileName, settingsYaml);

                var settings = ApplicationSettings.Instance();
                // The binder leaves the property default in place when the field is absent:
                // a rule of the files of the older versions stays enabled.
                Assert.IsTrue(
                    settings.ColorSettings.Rules[0].Enabled,
                    "The absent Enabled field must read as true.");
                Assert.IsTrue(settings.PersistColorRules(rules));

                ResetInstance();
                var reloaded = ApplicationSettings.Instance();
                Assert.AreEqual(rules.Length, reloaded.ColorSettings.Rules.Length);
                Assert.IsTrue(reloaded.ColorSettings.Rules[0].Enabled, "Rule 0: Enabled");
                Assert.IsFalse(reloaded.ColorSettings.Rules[1].Enabled, "Rule 1: Enabled");
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        [TestMethod]
        public void ColorSettingsSkipsTheDisabledRuleWhenItBuildsTheMatchers()
        {
            var configuration = new LogGrokCore.Colors.Configuration.ColorSettings
            {
                Rules = new[]
                {
                    new ColorRule { RegexString = "error", ForegroundColor = "Red", Enabled = false },
                    new ColorRule { RegexString = "warning", ForegroundColor = "Yellow", Enabled = true }
                }
            };

            var colorSettings = new LogGrokCore.Colors.ColorSettings(
                configuration, "Light", System.Windows.Media.Colors.White);

            Assert.AreEqual(1, colorSettings.Rules.Count, "The compilation must skip the disabled rule.");
            Assert.IsFalse(colorSettings.Rules[0].IsMatch("an error line"), "The disabled rule must not match.");
            Assert.IsTrue(colorSettings.Rules[0].IsMatch("a warning line"), "The enabled rule must match.");
        }

        [TestMethod]
        public void PersistColorRulesRewritesOnlyTheRulesBlock()
        {
            const string settingsYaml =
                @"Settings:
  ColorSettings:
    Rules:
      - RegexString: OldRule
  ViewSettings:
    Theme: Light
  CorrelationSettings:
    Enabled: true
    RulesFolder: rules
  LogFormats:
    - Regex: RuleRegex
";
            const string expectedYaml =
                @"Settings:
  ColorSettings:
    Rules:
      - Enabled: true
        RegexString: ""NewRule""
        ForegroundColor: ""Red""
  ViewSettings:
    Theme: Light
  CorrelationSettings:
    Enabled: true
    RulesFolder: rules
  LogFormats:
    - Regex: RuleRegex
";
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                File.WriteAllText(ApplicationSettings.SettingsFileName, settingsYaml);

                var settings = ApplicationSettings.Instance();
                Assert.IsTrue(settings.PersistColorRules(new[]
                {
                    new ColorRule { RegexString = "NewRule", ForegroundColor = "Red" }
                }));

                CollectionAssert.AreEqual(
                    Encoding.UTF8.GetBytes(expectedYaml),
                    File.ReadAllBytes(ApplicationSettings.SettingsFileName),
                    "The persist changed bytes outside of the Rules block.");
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        [TestMethod]
        public void PersistColorRulesWithAbsentBlockReturnsFalseAndKeepsTheFile()
        {
            const string settingsYaml =
                @"Settings:
  ColorSettings:
  ViewSettings:
    Theme: Light
  LogFormats:
    - Regex: RuleRegex
";
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                File.WriteAllText(ApplicationSettings.SettingsFileName, settingsYaml);
                var originalBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);

                var settings = ApplicationSettings.Instance();
                var persisted = settings.PersistColorRules(
                    new[] { new ColorRule { RegexString = "NewRule" } });

                Assert.IsFalse(persisted, "The persist of an absent Rules block returned true.");
                CollectionAssert.AreEqual(
                    originalBytes,
                    File.ReadAllBytes(ApplicationSettings.SettingsFileName),
                    "The persist of an absent Rules block changed the file.");
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        [TestMethod]
        public void PersistColorRulesWritesAnEmptyListAsAnEmptySequence()
        {
            const string settingsYaml =
                @"Settings:
  ColorSettings:
    Rules:
      - RegexString: OldRule
";
            const string expectedYaml =
                @"Settings:
  ColorSettings:
    Rules: []
";
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                File.WriteAllText(ApplicationSettings.SettingsFileName, settingsYaml);

                var settings = ApplicationSettings.Instance();
                Assert.IsTrue(settings.PersistColorRules(Array.Empty<ColorRule>()));

                CollectionAssert.AreEqual(
                    Encoding.UTF8.GetBytes(expectedYaml),
                    File.ReadAllBytes(ApplicationSettings.SettingsFileName),
                    "The empty list was not written as an empty sequence.");
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        [TestMethod]
        public void PersistColorRulesWritesTheEscapedTabPatternAsAQuotedScalar()
        {
            const string settingsYaml =
                @"Settings:
  ColorSettings:
    Rules:
      - RegexString: RuleBeforeSave
";
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                File.WriteAllText(ApplicationSettings.SettingsFileName, settingsYaml);

                var settings = ApplicationSettings.Instance();
                Assert.IsTrue(settings.PersistColorRules(
                    new[] { new ColorRule { RegexString = "\\tERR\\t" } }));

                var text = File.ReadAllText(ApplicationSettings.SettingsFileName);
                Assert.IsTrue(
                    text.Contains("\"\\\\tERR\\\\t\""),
                    "The file does not contain the quoted pattern: " + text);
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        [TestMethod]
        public void BinderReadsDisabledRulesBlockIntoCorrelationSettings()
        {
            const string settingsYaml =
                @"Settings:
  CorrelationSettings:
    Enabled: true
    RulesFolder: rules
    DisabledRules:
      - ""rule-a""
      - ""rule-b""
";
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                File.WriteAllText(ApplicationSettings.SettingsFileName, settingsYaml);

                var settings = ApplicationSettings.Instance();

                CollectionAssert.AreEqual(
                    new[] { "rule-a", "rule-b" },
                    settings.CorrelationSettings.DisabledRules);
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        [TestMethod]
        public void PersistCorrelationSettingsRewritesEnabledRulesFolderBlockAndAutoRunLine()
        {
            const string settingsYaml =
                @"Settings:
  ViewSettings:
    Theme: Light
  CorrelationSettings:
    Enabled: true
    RulesFolder: rules
    DisabledRules:
      - ""old-rule-a""
      - ""old-rule-b""
    AutoRun: false
  LogFormats:
    - Regex: RuleRegex
";
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                File.WriteAllText(ApplicationSettings.SettingsFileName, settingsYaml);
                var originalBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);

                var settings = ApplicationSettings.Instance();
                settings.PersistCorrelationSettings(false, "myrules", new[] { "new-rule-a", "new-rule-b" }, true);

                var expectedYaml = settingsYaml
                    .Replace("Enabled: true", "Enabled: false")
                    .Replace("RulesFolder: rules", "RulesFolder: myrules")
                    .Replace("- \"old-rule-a\"", "- \"new-rule-a\"")
                    .Replace("- \"old-rule-b\"", "- \"new-rule-b\"")
                    .Replace("AutoRun: false", "AutoRun: true");
                CollectionAssert.AreEqual(
                    Encoding.UTF8.GetBytes(expectedYaml),
                    File.ReadAllBytes(ApplicationSettings.SettingsFileName),
                    "The persist changed bytes outside of the Enabled, RulesFolder, DisabledRules, and AutoRun lines.");

                settings.PersistCorrelationSettings(true, "rules", new[] { "old-rule-a", "old-rule-b" }, false);
                CollectionAssert.AreEqual(
                    originalBytes,
                    File.ReadAllBytes(ApplicationSettings.SettingsFileName),
                    "The persist back did not restore the original bytes.");
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        [TestMethod]
        public void PersistCorrelationSettingsInsertsAbsentAutoRunLine()
        {
            const string settingsYaml =
                @"Settings:
  CorrelationSettings:
    Enabled: true
    RulesFolder: rules
    DisabledRules:
      - ""rule-a""
  LogFormats:
    - Regex: RuleRegex
";
            const string expectedYaml =
                @"Settings:
  CorrelationSettings:
    Enabled: true
    RulesFolder: rules
    DisabledRules:
      - ""rule-a""
    AutoRun: false
  LogFormats:
    - Regex: RuleRegex
";
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                File.WriteAllText(ApplicationSettings.SettingsFileName, settingsYaml);

                var settings = ApplicationSettings.Instance();
                settings.PersistCorrelationSettings(true, "rules", new[] { "rule-a" }, false);

                CollectionAssert.AreEqual(
                    Encoding.UTF8.GetBytes(expectedYaml),
                    File.ReadAllBytes(ApplicationSettings.SettingsFileName),
                    "The absent AutoRun line was not added inside the CorrelationSettings section.");
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        [TestMethod]
        public void PersistCorrelationSettingsWithoutAutoRunValueLeavesTheAutoRunLineAsItIs()
        {
            const string settingsYaml =
                @"Settings:
  CorrelationSettings:
    Enabled: true
    AutoRun: false
    RulesFolder: rules
  LogFormats:
    - Regex: RuleRegex
";
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                File.WriteAllText(ApplicationSettings.SettingsFileName, settingsYaml);

                var settings = ApplicationSettings.Instance();
                settings.PersistCorrelationSettings(false, "myrules");

                var expectedYaml = settingsYaml
                    .Replace("Enabled: true", "Enabled: false")
                    .Replace("RulesFolder: rules", "RulesFolder: myrules");
                CollectionAssert.AreEqual(
                    Encoding.UTF8.GetBytes(expectedYaml),
                    File.ReadAllBytes(ApplicationSettings.SettingsFileName),
                    "The persist without a value changed the AutoRun line.");
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        [TestMethod]
        public void BinderReadsAutoRunLineIntoCorrelationSettings()
        {
            const string settingsYaml =
                @"Settings:
  CorrelationSettings:
    Enabled: true
    AutoRun: true
    RulesFolder: rules
";
            const string settingsYamlWithoutAutoRun =
                @"Settings:
  CorrelationSettings:
    Enabled: true
    RulesFolder: rules
";
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                // An earlier test class can leave a singleton that watched another file content.
                ResetInstance();
                File.WriteAllText(ApplicationSettings.SettingsFileName, settingsYaml);

                var settings = ApplicationSettings.Instance();
                Assert.IsTrue(settings.CorrelationSettings.AutoRun, "The binder did not read the AutoRun line.");

                ResetInstance();
                File.WriteAllText(ApplicationSettings.SettingsFileName, settingsYamlWithoutAutoRun);

                settings = ApplicationSettings.Instance();
                Assert.IsFalse(settings.CorrelationSettings.AutoRun, "The absent AutoRun line is not the off value.");
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        [TestMethod]
        public void AutoRunAfterLoadStartsTheCorrelationRunOneTime()
        {
            const string settingsYaml =
                @"Settings:
  CorrelationSettings:
    Enabled: true
    AutoRun: true
    RulesFolder: rules
";
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                // An earlier test class can leave a singleton that watched another file content.
                ResetInstance();
                File.WriteAllText(ApplicationSettings.SettingsFileName, settingsYaml);
                _ = ApplicationSettings.Instance();

                var lines = new[] { "Line 000", "Line 001" };
                var path = CreateAutoRunTempLogFile(string.Join("\r\n", lines) + "\r\n");
                try
                {
                    using var logFile = new LogFile(path, 0);
                    using var document = CreateAutoRunDocumentViewModel(logFile, lines);
                    var completions = 0;
                    document.CorrelationCompleted += (_, _) => Interlocked.Increment(ref completions);

                    // The run reports its result on the dispatcher of the application.
                    // The template tests of other classes leave an Application whose
                    // dispatcher thread is gone: this test detaches it and restores it.
                    var savedApplication = Application.Current;
                    SetApplicationCurrent(null);
                    try
                    {
                        document.OnLogLoaded();
                        Assert.IsTrue(
                            document.IsCorrelationRunning,
                            "The load trigger started no correlation run.");

                        var stopwatch = Stopwatch.StartNew();
                        while (completions == 0 && stopwatch.ElapsedMilliseconds < ReloadTimeoutMilliseconds)
                            Thread.Sleep(50);

                        Assert.AreEqual(1, completions, "The load trigger started more than one run.");
                    }
                    finally
                    {
                        SetApplicationCurrent(savedApplication);
                    }
                }
                finally
                {
                    File.Delete(path);
                }
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        [TestMethod]
        public void LoadWithoutAutoRunStartsNoCorrelationRun()
        {
            const string settingsYaml =
                @"Settings:
  CorrelationSettings:
    Enabled: true
    RulesFolder: rules
";
            var savedFileBytes = File.ReadAllBytes(ApplicationSettings.SettingsFileName);
            try
            {
                // An earlier test class can leave a singleton that watched another file content.
                ResetInstance();
                File.WriteAllText(ApplicationSettings.SettingsFileName, settingsYaml);
                _ = ApplicationSettings.Instance();

                var lines = new[] { "Line 000", "Line 001" };
                var path = CreateAutoRunTempLogFile(string.Join("\r\n", lines) + "\r\n");
                try
                {
                    using var logFile = new LogFile(path, 0);
                    using var document = CreateAutoRunDocumentViewModel(logFile, lines);
                    var completions = 0;
                    document.CorrelationCompleted += (_, _) => Interlocked.Increment(ref completions);

                    // See the note about the dispatcher of the application above.
                    var savedApplication = Application.Current;
                    SetApplicationCurrent(null);
                    try
                    {
                        // The trigger sets the running state before it returns.
                        document.OnLogLoaded();

                        Assert.IsFalse(
                            document.IsCorrelationRunning,
                            "The load started a run with the auto-run switch off.");
                        Assert.AreEqual(0, completions, "The load reported a result without a run.");
                    }
                    finally
                    {
                        SetApplicationCurrent(savedApplication);
                    }
                }
                finally
                {
                    File.Delete(path);
                }
            }
            finally
            {
                File.WriteAllBytes(ApplicationSettings.SettingsFileName, savedFileBytes);
            }
        }

        // Sets the instance of the application over reflection: the Current property
        // has no setter, the run reads only its Dispatcher.
        private static void SetApplicationCurrent(Application value)
        {
            typeof(Application)
                .GetField("_appInstance", BindingFlags.NonPublic | BindingFlags.Static)!
                .SetValue(null, value);
        }

        // A document without a log view: the trigger OnLogLoaded is called by the test directly.
        private static DocumentViewModel CreateAutoRunDocumentViewModel(LogFile logFile, string[] lines)
        {
            var encoding = Encoding.UTF8;
            var content = string.Join("\r\n", lines) + "\r\n";
            var lineIndex = BuildLineIndexForAutoRunTest(lines, encoding);
            var lineProvider = LineProvider.CreateForStream(
                lineIndex, () => new MemoryStream(Encoding.UTF8.GetBytes(content)), encoding);
            // The finished line index of the facade reports the end of the load.
            var facadeLineIndex = new LineIndex();
            long offset = 0;
            foreach (var line in lines)
            {
                facadeLineIndex.Add(offset);
                offset += encoding.GetByteCount(line) + encoding.GetByteCount("\r\n");
            }

            facadeLineIndex.Finish(encoding.GetByteCount(lines[^1]));
            // The run reads the line provider and fails on the absent parser: the completion reports one error.
            var logModelFacade = new LogModelFacade(
                logFile, facadeLineIndex, lineProvider, lineParser: null!, indexer: null!, metaInformation: null!);
            var searchViewModel = new SearchViewModel(
                pattern => throw new NotSupportedException(), new SearchAutocompleteCache());

            return new DocumentViewModel(
                lineProvider,
                logModelFacade,
                logViewModel: null!,
                searchViewModel,
                new Selection(),
                new LogGrokCore.Colors.ColorSettings(new LogGrokCore.Colors.Configuration.ColorSettings()),
                new TransformationPerformer(Array.Empty<string>()));
        }

        private static ArrayLineIndex BuildLineIndexForAutoRunTest(string[] lines, Encoding encoding)
        {
            var entries = new (long offset, int length)[lines.Length];
            long offset = 0;
            for (var i = 0; i < lines.Length; i++)
            {
                var length = encoding.GetByteCount(lines[i]);
                entries[i] = (offset, length);
                offset += length + encoding.GetByteCount("\r\n");
            }

            return new ArrayLineIndex(entries);
        }

        private static string CreateAutoRunTempLogFile(string content)
        {
            var directory = Path.Combine(Path.GetTempPath(), "LogGrokCoreTests");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".log");
            File.WriteAllText(path, content);
            return path;
        }

        private sealed class ArrayLineIndex : ILineIndex
        {
            private readonly (long offset, int length)[] _entries;

            public ArrayLineIndex((long offset, int length)[] entries)
            {
                _entries = entries;
            }

            public int Count => _entries.Length;

            public (long offset, int length) GetLine(int index) => _entries[index];

            public void Fetch(int start, Span<(long offset, int length)> values)
            {
                _entries.AsSpan(start, values.Length).CopyTo(values);
            }
        }

        private static bool HasSettingsLoadError(IReadOnlyList<string> errorRecords)
        {
            foreach (var record in errorRecords)
            {
                if (record.Contains("Failed to load application settings"))
                    return true;
            }

            return false;
        }

        private static bool WaitForSettingsLoadError(SettingsErrorTarget errorRecords)
        {
            var stopwatch = Stopwatch.StartNew();
            while (stopwatch.ElapsedMilliseconds < ReloadTimeoutMilliseconds)
            {
                if (HasSettingsLoadError(errorRecords.Records))
                    return true;
                Thread.Sleep(100);
            }

            return false;
        }

        private static SettingsErrorTarget CaptureErrorRecords()
        {
            var previousConfiguration = LogManager.Configuration;
            if (previousConfiguration != null)
                PreviousConfiguration = previousConfiguration;

            var configuration = new LoggingConfiguration();
            var target = new SettingsErrorTarget { Layout = "${message}" };
            configuration.AddTarget("settingsErrorRecords", target);
            configuration.AddRule(LogLevel.Error, LogLevel.Fatal, target);
            LogManager.Configuration = configuration;
            return target;
        }

        private static void RestoreDefaultLogConfiguration()
        {
            var configuration = PreviousConfiguration;
            PreviousConfiguration = null;
            LogManager.Configuration = configuration;
        }

        private static LoggingConfiguration PreviousConfiguration { get; set; }

        private static void ResetInstance()
        {
            var instanceField = typeof(ApplicationSettings).GetField(
                "instance",
                BindingFlags.NonPublic | BindingFlags.Static);
            instanceField!.SetValue(null, null);
        }

        private sealed class SettingsErrorTarget : TargetWithLayout
        {
            private readonly object _lock = new();

            public List<string> Records { get; } = new();

            protected override void Write(LogEventInfo logEvent)
            {
                var record = RenderLogEvent(Layout, logEvent);
                lock (_lock)
                {
                    Records.Add(record);
                }
            }
        }
    }
}
