using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using LogGrokCore.Correlator.Sigma;
using LogGrokCore.Data;
using LogGrokCore.Data.Index;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Correlator.Tests
{
    // The compiler resolves the references of correlation rules to the keys
    // of the compiled rules, by the id and by the name of a rule.
    [TestClass]
    public class SigmaRuleCompilerReferenceTests
    {
        private const string LogFormatRegex = @"^(?'time'\d\d:\d\d:\d\d\.\d\d\d)\t(?'level'\w+)\t(?'text'[^\r\n]*)";
        private static readonly string[] LogFieldNames = { "time", "level", "text" };

        // Base rules with GUID ids that the correlation rule references by name.
        private const string NamesYaml = @"
title: Rule A
id: 1f0a3c5e-8b2d-4f6a-9c1e-2b3d4f5a6b7c
name: auth-login-ok
detection:
  selection_a:
    text|contains: A
  condition: selection_a
---
title: Rule B
id: 2c1b4d6f-9c3e-5a7b-ad2f-3c4d5f6a7b8d
name: worker-error
detection:
  selection_b:
    text|contains: B
  condition: selection_b
---
title: Rule C
id: 3d2c5e70-ad4f-6b8c-be30-4d5e6f7b8c9e
name: service-start
detection:
  selection_c:
    text|contains: C
  condition: selection_c
---
title: A then B
id: ab-order
correlation:
  type: temporal_ordered
  rules:
    - auth-login-ok
    - worker-error
  timespan: 10s
  x-reset-rules:
    - service-start
";

        // References by name in rules and in x-reset-rules resolve to the keys
        // of the base rules, and the run gives one alert for A then B.
        [TestMethod]
        public void RunGivesOneAlertWhenTheRulesAreReferencedByName()
        {
            var result = RunLines(
                new[] { "10:00:00.000\tINFO\tA", "10:00:01.000\tINFO\tB" },
                NamesYaml);

            Assert.AreEqual(0, result.Errors.Count);
            Assert.AreEqual(1, result.Alerts.Count);
            Assert.AreEqual("ab-order", result.Alerts[0].RuleId);
        }

        // The name reference of x-reset-rules resolves, and C resets the chain.
        [TestMethod]
        public void RunGivesNoAlertWhenTheResetRuleIsReferencedByName()
        {
            var result = RunLines(
                new[] { "10:00:00.000\tINFO\tA", "10:00:01.000\tINFO\tC", "10:00:02.000\tINFO\tB" },
                NamesYaml);

            Assert.AreEqual(0, result.Errors.Count);
            Assert.AreEqual(0, result.Alerts.Count);
        }

        // A reference that nothing defines gives an error line, and the
        // correlation rule is not compiled.
        [TestMethod]
        public void CompileGivesErrorForUnknownResetRuleReferenceAndDropsTheRule()
        {
            var ruleSet = ParseRuleSet(@"
title: Base
id: base-rule
detection:
  selection:
    text|contains: boom
  condition: selection
---
title: Reset Correlation
id: r-corr
correlation:
  type: temporal
  rules: [base-rule]
  timespan: 60s
  x-reset-rules: [ghost-rule]
");

            var compiled = SigmaRuleCompiler.Compile(ruleSet, LogFieldNames);

            Assert.AreEqual(1, compiled.Errors.Count);
            StringAssert.Contains(compiled.Errors[0], "ghost-rule");
            Assert.AreEqual(1, compiled.Matchers.Count);
            Assert.AreEqual(0, compiled.CorrelationRules.Count);
        }

        // A reference to a base rule that is not compiled gives an error line,
        // and the run gives no alert.
        [TestMethod]
        public void RunGivesErrorForAReferenceToADroppedBaseRuleAndNoAlert()
        {
            var ruleSet = ParseRuleSet(@"
title: Broken Base
id: broken-base
detection:
  selection:
    Missing: value
  condition: selection
---
title: Count Correlation
id: c-corr
correlation:
  type: event_count
  rules: [broken-base]
  condition: gt 1
");

            var result = RunLines(new[] { "10:00:00.000\tINFO\tboom" }, ruleSet);

            Assert.AreEqual(2, result.Errors.Count);
            StringAssert.Contains(result.Errors[1], "broken-base");
            Assert.AreEqual(0, result.Alerts.Count);
        }

        private static CorrelationResult RunLines(
            IReadOnlyList<string> lines,
            SigmaRuleSet ruleSet)
        {
            var (content, lineOffsets) = CreateLogContent(lines);
            var path = CreateTempFile(content);
            try
            {
                var facade = CreateLoadedFacade(path, lineOffsets, CreateMetaInformation(LogFormatRegex));
                return CorrelationRunner.Run(facade, ruleSet, null, CancellationToken.None);
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static CorrelationResult RunLines(IReadOnlyList<string> lines, string yaml)
        {
            return RunLines(lines, ParseRuleSet(yaml));
        }

        private static SigmaRuleSet ParseRuleSet(string yaml)
        {
            return SigmaRuleParser.Parse(new StringReader(yaml), "test.yaml");
        }

        private static (byte[] Content, long[] LineOffsets) CreateLogContent(IReadOnlyList<string> lines)
        {
            var builder = new StringBuilder();
            var lineOffsets = new long[lines.Count];
            for (var i = 0; i < lines.Count; i++)
            {
                lineOffsets[i] = builder.Length;
                builder.Append(lines[i]).Append("\r\n");
            }

            return (Encoding.UTF8.GetBytes(builder.ToString()), lineOffsets);
        }

        private static string CreateTempFile(byte[] content)
        {
            var path = Path.Combine(Path.GetTempPath(),
                "LogGrokCoreTests_" + Guid.NewGuid().ToString("N") + ".log");
            File.WriteAllBytes(path, content);
            return path;
        }

        private static LogModelFacade CreateLoadedFacade(
            string path, long[] lineOffsets, LogMetaInformation metaInformation)
        {
            var logFile = new LogFile(path, 0);
            var lineIndex = new LineIndex();
            foreach (var offset in lineOffsets)
                lineIndex.Add(offset);
            lineIndex.Finish((int)(logFile.FileSize - lineOffsets[lineOffsets.Length - 1]));
            var lineProvider = new LineProvider(lineIndex, logFile);
            var lineParser = new RegexBasedLineParser(metaInformation);
            var indexer = new Indexer();
            return new LogModelFacade(logFile, lineIndex, lineProvider, lineParser, indexer, metaInformation);
        }

        private static LogMetaInformation CreateMetaInformation(string lineRegex)
        {
            var logFormat = new LogFormat
            {
                Regex = lineRegex,
                IndexedFields = Array.Empty<string>(),
                Transformations = Array.Empty<string>(),
                XorMask = 0
            };
            return new LogMetaInformation(logFormat);
        }
    }
}
