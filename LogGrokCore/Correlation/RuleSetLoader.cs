using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using LogGrokCore.Correlator.Sigma;

namespace LogGrokCore.Correlation
{
    // Loads the Sigma rule set from the folder of rule files of the user.
    public static class RuleSetLoader
    {
        private const string DefaultRulesFolderName = "rules";

        private static readonly string[] RuleFilePatterns = { "*.yaml", "*.yml" };

        // Reads each *.yaml and *.yml file of the folder and of its subfolders with SigmaRuleParser.
        // An empty rulesFolder selects the folder rules in the data directory of the application.
        // When that folder has no rule file, the loader reads applicationRulesFolder:
        // the folder rules next to the executable when the parameter is null.
        // A relative rulesFolder is relative to the directory of the application.
        // The loader creates the folder when it does not exist.
        // A failure of the folder resolution or of the folder access gives an empty rule set with one error line.
        public static SigmaRuleSet Load(string? rulesFolder, out string resolvedFolder, string? applicationRulesFolder = null)
        {
            List<string> ruleFiles;
            string searchFolder;
            try
            {
                if (string.IsNullOrWhiteSpace(rulesFolder))
                {
                    return LoadUserFolder(
                        ResolveFolder(rulesFolder),
                        applicationRulesFolder ?? PathHelpers.GetLocalFilePath(DefaultRulesFolderName),
                        out resolvedFolder);
                }

                resolvedFolder = ResolveFolder(rulesFolder);
                searchFolder = resolvedFolder;
                ruleFiles = FindRuleFiles(searchFolder);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                or ArgumentException or NotSupportedException or SecurityException)
            {
                // A bad rules folder gives an error line instead of an exception.
                resolvedFolder = string.Empty;
                return new SigmaRuleSet(
                    new List<SigmaRule>(),
                    new List<SigmaCorrelationRule>(),
                    new List<string> { $"{rulesFolder}: {exception.Message}" });
            }

            return LoadRuleFiles(ruleFiles, $"No Sigma rule files (*.yaml, *.yml) were found in {searchFolder}.");
        }

        // Reads userRulesFolder. When that folder has no rule file, the loader reads applicationRulesFolder.
        // When neither folder has a rule file, resolvedFolder is applicationRulesFolder.
        internal static SigmaRuleSet LoadUserFolder(
            string userRulesFolder,
            string applicationRulesFolder,
            out string resolvedFolder)
        {
            List<string> ruleFiles;
            var searchFolder = userRulesFolder;
            try
            {
                ruleFiles = FindRuleFiles(searchFolder);
                if (ruleFiles.Count == 0)
                {
                    searchFolder = applicationRulesFolder;
                    ruleFiles = FindRuleFiles(searchFolder);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                or ArgumentException or NotSupportedException or SecurityException)
            {
                // A bad rules folder gives an error line instead of an exception.
                resolvedFolder = string.Empty;
                return new SigmaRuleSet(
                    new List<SigmaRule>(),
                    new List<SigmaCorrelationRule>(),
                    new List<string> { $"{searchFolder}: {exception.Message}" });
            }

            resolvedFolder = searchFolder;
            return LoadRuleFiles(
                ruleFiles,
                $"No Sigma rule files (*.yaml, *.yml) were found in {userRulesFolder} or in {applicationRulesFolder}.");
        }

        // Creates the folder when it does not exist and gives the rule files of the folder and of its subfolders.
        private static List<string> FindRuleFiles(string folder)
        {
            Directory.CreateDirectory(folder);
            return RuleFilePatterns
                .SelectMany(pattern => Directory.EnumerateFiles(folder, pattern, SearchOption.AllDirectories))
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static SigmaRuleSet LoadRuleFiles(List<string> ruleFiles, string noRuleFilesLine)
        {
            var rules = new List<SigmaRule>();
            var correlationRules = new List<SigmaCorrelationRule>();
            var errors = new List<string>();

            if (ruleFiles.Count == 0)
            {
                errors.Add(noRuleFilesLine);
                return new SigmaRuleSet(rules, correlationRules, errors);
            }

            foreach (var ruleFile in ruleFiles)
            {
                LoadRuleFile(ruleFile, rules, correlationRules, errors);
            }

            return new SigmaRuleSet(rules, correlationRules, errors);
        }

        private static string ResolveFolder(string? rulesFolder)
        {
            if (string.IsNullOrWhiteSpace(rulesFolder))
            {
                return HomeDirectoryPathProvider.GetDirectoryFullPath(DefaultRulesFolderName);
            }

            var folder = PathHelpers.GetLocalFilePath(rulesFolder);
            return Path.IsPathRooted(rulesFolder) ? Path.GetFullPath(rulesFolder) : folder;
        }

        private static void LoadRuleFile(
            string ruleFile,
            List<SigmaRule> rules,
            List<SigmaCorrelationRule> correlationRules,
            List<string> errors)
        {
            try
            {
                using var reader = File.OpenText(ruleFile);
                var ruleSet = SigmaRuleParser.Parse(reader, ruleFile);
                rules.AddRange(ruleSet.Rules);
                correlationRules.AddRange(ruleSet.CorrelationRules);
                errors.AddRange(ruleSet.Errors);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // A file that cannot be read does not stop the load of the other files.
                errors.Add($"{ruleFile}: {exception.Message}");
            }
        }
    }
}
