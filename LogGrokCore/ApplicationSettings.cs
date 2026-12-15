using System;
using System.Collections.Generic;
using System.IO;
using LogGrokCore.Colors.Configuration;
using LogGrokCore.Controls.ListControls;
using LogGrokCore.Data;
using LogGrokCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Primitives;

namespace LogGrokCore
{
    public class ApplicationSettings
    {
        private static ApplicationSettings? instance;

        public static string SettingsFileName => PathHelpers.GetLocalFilePath("appsettings.yaml");

        public DebugSettings DebugSettings { get; set; } = new();

        public ColorSettings ColorSettings { get; private set; } = new();

        public ViewSettings ViewSettings { get; private set; } = new();

        public CorrelationSettings CorrelationSettings { get; private set; } = new();

        // The reload of the settings file raised this event after the sections were replaced.
        public event Action? CorrelationSettingsReloaded;

        public LogFormat[] LogFormats { get; set; } =
            Array.Empty<LogFormat>();

        private readonly Dictionary<string, ColumnSettings> _columnSettingsMap = new();
        public ColumnSettings GetColumnSettings(string logFormat)
        {
            if (!_columnSettingsMap.TryGetValue(logFormat, out var columnSettings))
            {
                columnSettings = new ColumnSettings();
                _columnSettingsMap[logFormat] = columnSettings;
            }

            return columnSettings;
        }

        public static ApplicationSettings Instance()
        {
            if (instance == null)
                instance = Load();
            return instance;
        }

        private static ApplicationSettings Load()
        {
            var builder = new ConfigurationBuilder()
                .AddYamlFile(SettingsFileName, true, true);

            var logger = Logger.Get(typeof(ApplicationSettings).Namespace);
            var yamlSource = (FileConfigurationSource)builder.Sources[0];
            var lastLoadFailed = false;
            yamlSource.OnLoadException = context =>
            {
                lastLoadFailed = true;
                logger.Error($"Failed to load application settings from {SettingsFileName}: {context.Exception.Message}");
                context.Ignore = true;
            };

            var settings = new ApplicationSettings();

            IConfiguration configuration;
            try
            {
                configuration = builder.Build();
                configuration.GetSection("Settings").Bind(settings);
            }
            catch (Exception exception)
            {
                logger.Error($"Failed to load application settings from {SettingsFileName}: {exception.Message}");
                return settings;
            }

            // The startup phase is over. A reload starts with no failure.
            lastLoadFailed = false;

            ChangeToken.OnChange(() => configuration.GetReloadToken(), () =>
            {
                try
                {
                    // A failed load empties the provider data. The earlier settings stay until a load succeeds.
                    if (lastLoadFailed)
                    {
                        lastLoadFailed = false;
                        return;
                    }

                    var newSettings = new ApplicationSettings();
                    configuration.GetSection("Settings").Bind(newSettings);
                    settings.ColorSettings.Rules = newSettings.ColorSettings.Rules;
                    settings.ViewSettings = newSettings.ViewSettings;
                    settings.CorrelationSettings = newSettings.CorrelationSettings;
                    settings.LogFormats = newSettings.LogFormats;
                    settings.CorrelationSettingsReloaded?.Invoke();
                    logger.Info(
                        "Settings sections ViewSettings, ColorSettings, CorrelationSettings, and LogFormats were reloaded. " +
                        "DebugSettings and column settings are read at startup only: a restart is necessary after a change.");
                }
                catch (Exception exception)
                {
                    logger.Error($"Failed to reload application settings from {SettingsFileName}: {exception.Message}");
                }
            });

            return settings;
        }

        // Rewrites only the Theme line of the ViewSettings section in the local settings file.
        // The write is atomic: the new content goes to a temporary file first, then the file is replaced.
        public void PersistTheme(string theme)
        {
            var logger = Logger.Get(typeof(ApplicationSettings).Namespace);
            if (!File.Exists(SettingsFileName))
            {
                logger.Error($"Cannot persist the theme: the settings file {SettingsFileName} does not exist.");
                return;
            }

            var content = File.ReadAllText(SettingsFileName);
            var newContent = ReplaceThemeLine(content, theme);
            if (newContent == null)
            {
                logger.Error($"Cannot persist the theme: the file {SettingsFileName} has no Theme line in the ViewSettings section.");
                return;
            }

            var tempFileName = SettingsFileName + ".tmp";
            File.WriteAllText(tempFileName, newContent);
            File.Move(tempFileName, SettingsFileName, true);
        }

        // Rewrites the Enabled and RulesFolder lines and the DisabledRules block of the
        // CorrelationSettings section in the local settings file.
        // The block is rewritten only when disabledRules is not null.
        // The AutoRun line is rewritten only when autoRun is not null.
        // The write is atomic: the new content goes to a temporary file first, then the file is replaced.
        public void PersistCorrelationSettings(
            bool enabled,
            string rulesFolder,
            IReadOnlyList<string>? disabledRules = null,
            bool? autoRun = null)
        {
            var logger = Logger.Get(typeof(ApplicationSettings).Namespace);
            if (!File.Exists(SettingsFileName))
            {
                logger.Error($"Cannot persist the correlation settings: the settings file {SettingsFileName} does not exist.");
                return;
            }

            var content = File.ReadAllText(SettingsFileName);
            var newContent = ReplaceCorrelationSettings(content, enabled, rulesFolder, disabledRules, autoRun);
            if (newContent == null)
            {
                logger.Error($"Cannot persist the correlation settings: the file {SettingsFileName} has no CorrelationSettings section and no LogFormats section.");
                return;
            }

            var tempFileName = SettingsFileName + ".tmp";
            File.WriteAllText(tempFileName, newContent);
            File.Move(tempFileName, SettingsFileName, true);
        }

        // Rewrites only the Rules block of the ColorSettings section in the local settings file.
        // The write is atomic: the new content goes to a temporary file first, then the file is replaced.
        // Returns false when the file or the block is absent: the file does not change then.
        public bool PersistColorRules(IReadOnlyList<ColorRule> rules)
        {
            var logger = Logger.Get(typeof(ApplicationSettings).Namespace);
            if (!File.Exists(SettingsFileName))
            {
                logger.Error($"Cannot persist the color rules: the settings file {SettingsFileName} does not exist.");
                return false;
            }

            var content = File.ReadAllText(SettingsFileName);
            var newContent = ReplaceColorRulesBlock(content, rules);
            if (newContent == null)
            {
                logger.Error($"Cannot persist the color rules: the file {SettingsFileName} has no Rules block in the ColorSettings section.");
                return false;
            }

            var tempFileName = SettingsFileName + ".tmp";
            File.WriteAllText(tempFileName, newContent);
            File.Move(tempFileName, SettingsFileName, true);
            return true;
        }

        // Replaces the value of the Theme line inside the ViewSettings section.
        // Returns null when the section or the line is absent. Every other byte of the text stays identical.
        private static string? ReplaceThemeLine(string content, string theme)
        {
            var lineStart = 0;
            var sectionIndent = -1;
            while (lineStart < content.Length)
            {
                var lineEnd = content.IndexOf('\n', lineStart);
                if (lineEnd < 0)
                    lineEnd = content.Length;

                var rawLine = content[lineStart..lineEnd];
                var textLine = rawLine.TrimEnd('\r');
                var trimmedLine = textLine.Trim();
                var indent = textLine.Length - textLine.TrimStart().Length;

                if (trimmedLine.Length == 0 || trimmedLine.StartsWith("#"))
                {
                    lineStart = lineEnd + 1;
                    continue;
                }

                if (sectionIndent < 0)
                {
                    if (IsSectionHeader(trimmedLine, "ViewSettings"))
                        sectionIndent = indent;
                }
                else if (indent <= sectionIndent)
                {
                    sectionIndent = -1; // The ViewSettings section is over.
                }
                else if (IsKeyLine(trimmedLine, "Theme"))
                {
                    var indentText = textLine[..indent];
                    var newline = lineEnd == content.Length ? string.Empty : rawLine.EndsWith("\r") ? "\r\n" : "\n";
                    // The suffix starts after the old line break: the new line brings its own break.
                    var suffixStart = lineEnd < content.Length ? lineEnd + 1 : content.Length;
                    return content[..lineStart] + indentText + "Theme: " + theme + newline + content[suffixStart..];
                }

                lineStart = lineEnd + 1;
            }

            return null;
        }

        // Rewrites the Enabled and RulesFolder lines and the DisabledRules block inside the
        // CorrelationSettings section. An absent line or block is added at the end of the section.
        // The block is rewritten only when disabledRules is not null.
        // The AutoRun line is rewritten only when autoRun is not null.
        // An absent section is added before LogFormats.
        // Every other byte of the text stays identical. Returns null when no section can be placed.
        private static string? ReplaceCorrelationSettings(
            string content,
            bool enabled,
            string rulesFolder,
            IReadOnlyList<string>? disabledRules,
            bool? autoRun)
        {
            return HasSectionHeader(content, "CorrelationSettings")
                ? RewriteCorrelationSettingsSection(content, enabled, rulesFolder, disabledRules, autoRun)
                : InsertCorrelationSettingsSection(content, enabled, rulesFolder, disabledRules, autoRun);
        }

        private static bool HasSectionHeader(string content, string sectionName)
        {
            var lineStart = 0;
            while (lineStart < content.Length)
            {
                var lineEnd = content.IndexOf('\n', lineStart);
                if (lineEnd < 0)
                    lineEnd = content.Length;

                var trimmedLine = content[lineStart..lineEnd].TrimEnd('\r').Trim();
                if (trimmedLine.Length > 0
                    && !trimmedLine.StartsWith("#")
                    && IsSectionHeader(trimmedLine, sectionName))
                {
                    return true;
                }

                lineStart = lineEnd + 1;
            }

            return false;
        }

        // Replaces the Enabled and RulesFolder lines and the DisabledRules block inside the
        // CorrelationSettings section. An absent line or block is added at the end of the section.
        // The block is rewritten only when disabledRules is not null.
        // The AutoRun line is rewritten only when autoRun is not null.
        private static string RewriteCorrelationSettingsSection(
            string content,
            bool enabled,
            string rulesFolder,
            IReadOnlyList<string>? disabledRules,
            bool? autoRun)
        {
            var enabledValue = enabled ? "true" : "false";
            var autoRunValue = autoRun == true ? "true" : "false";
            var lineStart = 0;
            var sectionIndent = -1;
            var enabledLineStart = -1;
            var rulesFolderLineStart = -1;
            var autoRunLineStart = -1;
            var blockLineStart = -1;
            var blockIndent = -1;
            var blockEnd = -1;
            var insertPosition = content.Length;
            var insertIndentText = string.Empty;

            while (lineStart < content.Length)
            {
                var lineEnd = content.IndexOf('\n', lineStart);
                if (lineEnd < 0)
                    lineEnd = content.Length;

                var rawLine = content[lineStart..lineEnd];
                var textLine = rawLine.TrimEnd('\r');
                var trimmedLine = textLine.Trim();
                var indent = textLine.Length - textLine.TrimStart().Length;

                if (trimmedLine.Length == 0 || trimmedLine.StartsWith("#"))
                {
                    // A line at or above the indent of the block header is outside of the block.
                    if (blockLineStart >= 0 && blockEnd < 0 && indent <= blockIndent)
                        blockEnd = lineStart;
                    lineStart = lineEnd + 1;
                    continue;
                }

                if (sectionIndent < 0)
                {
                    if (IsSectionHeader(trimmedLine, "CorrelationSettings"))
                        sectionIndent = indent;
                }
                else if (indent <= sectionIndent)
                {
                    // The section is over: absent lines are added in before this line.
                    if (blockLineStart >= 0 && blockEnd < 0)
                        blockEnd = lineStart;
                    insertPosition = lineStart;
                    insertIndentText = new string(' ', sectionIndent + 2);
                    break;
                }
                else
                {
                    if (blockLineStart >= 0 && blockEnd < 0 && indent <= blockIndent)
                        blockEnd = lineStart;
                    if (IsKeyLine(trimmedLine, "Enabled") && enabledLineStart < 0)
                        enabledLineStart = lineStart;
                    else if (IsKeyLine(trimmedLine, "RulesFolder") && rulesFolderLineStart < 0)
                        rulesFolderLineStart = lineStart;
                    else if (IsKeyLine(trimmedLine, "AutoRun") && autoRunLineStart < 0)
                        autoRunLineStart = lineStart;
                    else if (IsKeyLine(trimmedLine, "DisabledRules") && blockLineStart < 0)
                    {
                        blockLineStart = lineStart;
                        blockIndent = indent;
                    }
                }

                lineStart = lineEnd + 1;
            }

            // The file ends inside the section: absent lines are added at the end of the file.
            if (insertIndentText.Length == 0 && sectionIndent >= 0)
                insertIndentText = new string(' ', sectionIndent + 2);
            if (blockLineStart >= 0 && blockEnd < 0)
                blockEnd = content.Length;

            var newline = content.Contains("\r\n") ? "\r\n" : "\n";

            // The edits apply from the end of the file to the start: the earlier positions stay valid.
            var result = content;
            var insertedLines = string.Empty;
            if (enabledLineStart < 0)
                insertedLines += insertIndentText + "Enabled:" + ValueWithSeparator(enabledValue) + newline;
            if (rulesFolderLineStart < 0)
                insertedLines += insertIndentText + "RulesFolder:" + ValueWithSeparator(rulesFolder) + newline;
            if (disabledRules != null && blockLineStart < 0)
                insertedLines += BuildDisabledRulesBlock(insertIndentText, newline, disabledRules);
            if (autoRun != null && autoRunLineStart < 0)
                insertedLines += insertIndentText + "AutoRun:" + ValueWithSeparator(autoRunValue) + newline;
            if (insertedLines.Length > 0)
            {
                if (insertPosition == content.Length && content.Length > 0 && content[^1] != '\n')
                    insertedLines = newline + insertedLines;
                result = result[..insertPosition] + insertedLines + result[insertPosition..];
            }

            var edits = new List<(int Start, int End, string Text)>();
            if (disabledRules != null && blockLineStart >= 0)
            {
                var blockText = BuildDisabledRulesBlock(new string(' ', blockIndent), newline, disabledRules);
                // The file ends inside the old block without a line break: the new block ends in the same way.
                if (blockEnd == content.Length && content.Length > 0 && content[^1] != '\n')
                    blockText = blockText[..^newline.Length];
                edits.Add((blockLineStart, blockEnd, blockText));
            }
            if (rulesFolderLineStart >= 0)
                edits.Add((rulesFolderLineStart, LineEndWithBreak(content, rulesFolderLineStart), KeyLineText(content, rulesFolderLineStart, "RulesFolder", rulesFolder)));
            if (enabledLineStart >= 0)
                edits.Add((enabledLineStart, LineEndWithBreak(content, enabledLineStart), KeyLineText(content, enabledLineStart, "Enabled", enabledValue)));
            if (autoRun != null && autoRunLineStart >= 0)
                edits.Add((autoRunLineStart, LineEndWithBreak(content, autoRunLineStart), KeyLineText(content, autoRunLineStart, "AutoRun", autoRunValue)));
            edits.Sort((left, right) => right.Start.CompareTo(left.Start));
            foreach (var edit in edits)
                result = result[..edit.Start] + edit.Text + result[edit.End..];

            return result;
        }

        // The new text of one key line: the indent and the line break of the old line at lineStart.
        private static string KeyLineText(string content, int lineStart, string key, string value)
        {
            var lineEnd = content.IndexOf('\n', lineStart);
            var hasLineBreak = lineEnd >= 0;
            if (!hasLineBreak)
                lineEnd = content.Length;

            var rawLine = content[lineStart..lineEnd];
            var textLine = rawLine.TrimEnd('\r');
            var indent = textLine.Length - textLine.TrimStart().Length;
            var indentText = textLine[..indent];
            var newline = hasLineBreak ? (rawLine.EndsWith("\r") ? "\r\n" : "\n") : string.Empty;
            return indentText + key + ":" + ValueWithSeparator(value) + newline;
        }

        // The position after the line break of the line at lineStart. The end of the file has no break.
        private static int LineEndWithBreak(string content, int lineStart)
        {
            var lineEnd = content.IndexOf('\n', lineStart);
            return lineEnd < 0 ? content.Length : lineEnd + 1;
        }

        // The block with the disabled rule keys: the header line, then one line per key.
        // An empty list is one line with an empty sequence.
        private static string BuildDisabledRulesBlock(string indentText, string newline, IReadOnlyList<string> keys)
        {
            if (keys.Count == 0)
                return indentText + "DisabledRules: []" + newline;

            var block = indentText + "DisabledRules:" + newline;
            foreach (var key in keys)
                block += indentText + "  - " + QuotedYamlValue(key) + newline;
            return block;
        }

        // Replaces the Rules block inside the ColorSettings section: from the Rules line
        // up to the line before the next line with an indent at or below the indent of the Rules line,
        // or up to the end of the file. An empty line has no indentation: it stays inside the block.
        // Every other byte of the text stays identical. Returns null when the section or the block is absent.
        private static string? ReplaceColorRulesBlock(string content, IReadOnlyList<ColorRule> rules)
        {
            var lineStart = 0;
            var sectionIndent = -1;
            var blockLineStart = -1;
            var blockIndentText = string.Empty;
            var blockEnd = -1;

            while (lineStart < content.Length)
            {
                var lineEnd = content.IndexOf('\n', lineStart);
                if (lineEnd < 0)
                    lineEnd = content.Length;

                var rawLine = content[lineStart..lineEnd];
                var textLine = rawLine.TrimEnd('\r');
                var trimmedLine = textLine.Trim();
                var indent = textLine.Length - textLine.TrimStart().Length;

                if (trimmedLine.Length == 0)
                {
                    lineStart = lineEnd + 1;
                    continue;
                }

                if (trimmedLine.StartsWith("#"))
                {
                    // A comment at or above the indent of the block header is outside of the block.
                    if (blockLineStart >= 0 && blockEnd < 0 && indent <= blockIndentText.Length)
                        blockEnd = lineStart;
                    lineStart = lineEnd + 1;
                    continue;
                }

                if (sectionIndent < 0)
                {
                    if (IsSectionHeader(trimmedLine, "ColorSettings"))
                        sectionIndent = indent;
                }
                else if (indent <= sectionIndent)
                {
                    // The section is over: the block is over too.
                    if (blockLineStart >= 0 && blockEnd < 0)
                        blockEnd = lineStart;
                    break;
                }
                else if (IsKeyLine(trimmedLine, "Rules") && blockLineStart < 0)
                {
                    blockLineStart = lineStart;
                    blockIndentText = textLine[..indent];
                }
                else if (blockLineStart >= 0 && blockEnd < 0 && indent <= blockIndentText.Length)
                {
                    blockEnd = lineStart;
                    break;
                }

                lineStart = lineEnd + 1;
            }

            if (blockLineStart < 0)
                return null;
            if (blockEnd < 0)
                blockEnd = content.Length;

            var newline = content.Contains("\r\n") ? "\r\n" : "\n";
            var blockText = BuildColorRulesBlock(blockIndentText, newline, rules);
            // The file ends inside the old block without a line break: the new block ends in the same way.
            if (blockEnd == content.Length && content.Length > 0 && content[^1] != '\n')
                blockText = blockText[..^newline.Length];
            return content[..blockLineStart] + blockText + content[blockEnd..];
        }

        // The block with the color rules: the header line, then one item per rule with the fields
        // in the order Enabled, RegexString, ForegroundColor, BackgroundColor, DarkForegroundColor,
        // DarkBackgroundColor. Enabled is always written as true or false. The YAML binder reads an
        // absent field as true: the files of earlier versions stay valid. A field with an empty value
        // is not written. An empty list is one line with an empty sequence.
        private static string BuildColorRulesBlock(string indentText, string newline, IReadOnlyList<ColorRule> rules)
        {
            if (rules.Count == 0)
                return indentText + "Rules: []" + newline;

            var block = indentText + "Rules:" + newline;
            foreach (var rule in rules)
            {
                var fields = new[]
                {
                    ("RegexString", rule.RegexString),
                    ("ForegroundColor", rule.ForegroundColor),
                    ("BackgroundColor", rule.BackgroundColor),
                    ("DarkForegroundColor", rule.DarkForegroundColor),
                    ("DarkBackgroundColor", rule.DarkBackgroundColor)
                };
                var itemPrefix = indentText + "  - ";
                var fieldPrefix = indentText + "    ";
                // The Enabled field goes first, so the first written field always uses the item prefix.
                block += itemPrefix + "Enabled: " + (rule.Enabled ? "true" : "false") + newline;
                foreach (var (key, value) in fields)
                {
                    if (value.Length == 0)
                        continue;
                    block += fieldPrefix + key + ": " + QuotedYamlValue(value) + newline;
                }
            }

            return block;
        }

        // The value in double quotes: a backslash and a double quote are escaped.
        private static string QuotedYamlValue(string value)
        {
            return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }

        // Adds the CorrelationSettings section with the Enabled and RulesFolder lines
        // and the DisabledRules block before the LogFormats section.
        // The AutoRun line is added only when autoRun is not null.
        // Returns null when the file has no LogFormats section.
        private static string? InsertCorrelationSettingsSection(
            string content,
            bool enabled,
            string rulesFolder,
            IReadOnlyList<string>? disabledRules,
            bool? autoRun)
        {
            var newline = content.Contains("\r\n") ? "\r\n" : "\n";
            var lineStart = 0;
            while (lineStart < content.Length)
            {
                var lineEnd = content.IndexOf('\n', lineStart);
                if (lineEnd < 0)
                    lineEnd = content.Length;

                var rawLine = content[lineStart..lineEnd];
                var textLine = rawLine.TrimEnd('\r');
                var trimmedLine = textLine.Trim();
                var indent = textLine.Length - textLine.TrimStart().Length;

                if (trimmedLine.Length > 0 && !trimmedLine.StartsWith("#") && IsSectionHeader(trimmedLine, "LogFormats"))
                {
                    var indentText = textLine[..indent];
                    var section =
                        indentText + "CorrelationSettings:" + newline
                        + indentText + "  Enabled:" + ValueWithSeparator(enabled ? "true" : "false") + newline
                        + indentText + "  RulesFolder:" + ValueWithSeparator(rulesFolder) + newline;
                    if (disabledRules != null)
                        section += BuildDisabledRulesBlock(indentText + "  ", newline, disabledRules);
                    if (autoRun != null)
                        section += indentText + "  AutoRun:" + ValueWithSeparator(autoRun == true ? "true" : "false") + newline;
                    return content[..lineStart] + section + content[lineStart..];
                }

                lineStart = lineEnd + 1;
            }

            return null;
        }

        // The separator space plus the value. An empty value gets no separator.
        private static string ValueWithSeparator(string value)
        {
            return value.Length > 0 ? " " + value : string.Empty;
        }

        private static bool IsSectionHeader(string trimmedLine, string sectionName)
        {
            var colonIndex = trimmedLine.IndexOf(':');
            return colonIndex > 0
                && trimmedLine[..colonIndex].Trim() == sectionName
                && trimmedLine[(colonIndex + 1)..].Trim().Length == 0;
        }

        private static bool IsKeyLine(string trimmedLine, string key)
        {
            var colonIndex = trimmedLine.IndexOf(':');
            return colonIndex > 0 && trimmedLine[..colonIndex].Trim() == key;
        }

        private ApplicationSettings()
        {
        }
    }
}