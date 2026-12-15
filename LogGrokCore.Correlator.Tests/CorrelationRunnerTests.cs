using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using LogGrokCore.Correlator.Detection;
using LogGrokCore.Correlator.Sigma;
using LogGrokCore.Data;
using LogGrokCore.Data.Index;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LogGrokCore.Correlator.Tests
{
    [TestClass]
    public class CorrelationRunnerTests
    {
        private const string LogFormatRegex = @"^(?'time'\d\d:\d\d:\d\d\.\d\d\d)\t(?'level'\w+)\t(?'text'[^\r\n]*)";
        private const string LogFormatRegexWithoutTime = @"^(?'level'\w+)\t(?'text'[^\r\n]*)";
        private static readonly string[] LogFieldNames = { "time", "level", "text" };
        private static readonly TimeSpan CompletionTimeout = TimeSpan.FromSeconds(10);

        private const string AThenBYaml = @"
title: Rule A
id: a-rule
detection:
  selection_a:
    text|contains: A
  condition: selection_a
---
title: Rule B
id: b-rule
detection:
  selection_b:
    text|contains: B
  condition: selection_b
---
title: Rule C
id: c-rule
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
    - a-rule
    - b-rule
  timespan: 10s
  x-reset-rules:
    - c-rule
";

        // A field of a selection that no field name of the log matches gives an error line
        // and the rule is not compiled.
        [TestMethod]
        public void CompileGivesErrorForUnknownSelectionFieldAndDropsTheRule()
        {
            var ruleSet = ParseRuleSet(@"
title: Unknown Field
id: u1
detection:
  selection:
    Missing: value
  condition: selection
");

            var compiled = SigmaRuleCompiler.Compile(ruleSet, LogFieldNames);

            Assert.AreEqual(1, compiled.Errors.Count);
            Assert.AreEqual(0, compiled.Matchers.Count);
        }

        // The key of a selection field splits at '|' into the name and the modifiers
        // contains, startswith, endswith, and re.
        [TestMethod]
        public void CompileSplitsSelectionFieldKeysIntoNameAndModifier()
        {
            var ruleSet = ParseRuleSet(@"
title: Contains Rule
id: mod-contains
detection:
  selection:
    text|contains: world
  condition: selection
---
title: StartsWith Rule
id: mod-startswith
detection:
  selection:
    text|startswith: hello
  condition: selection
---
title: EndsWith Rule
id: mod-endswith
detection:
  selection:
    text|endswith: world
  condition: selection
---
title: Re Rule
id: mod-re
detection:
  selection:
    time|re: '\d\d:'
  condition: selection
");

            var compiled = SigmaRuleCompiler.Compile(ruleSet, LogFieldNames);

            Assert.AreEqual(0, compiled.Errors.Count);
            Assert.AreEqual(4, compiled.Matchers.Count);
            var fields = new TestFields(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["text"] = "hello world",
                ["time"] = "10:00:00.000",
            });
            Assert.IsTrue(FindMatcher(compiled, "mod-contains").Matches("line", fields), "contains");
            Assert.IsTrue(FindMatcher(compiled, "mod-startswith").Matches("line", fields), "startswith");
            Assert.IsTrue(FindMatcher(compiled, "mod-endswith").Matches("line", fields), "endswith");
            Assert.IsTrue(FindMatcher(compiled, "mod-re").Matches("line", fields), "re");
        }

        // A field of group-by that no field name of the log matches gives an error line
        // and the correlation rule is not compiled.
        [TestMethod]
        public void CompileGivesErrorForUnknownGroupByFieldAndDropsTheRule()
        {
            var ruleSet = ParseRuleSet(@"
title: Base
id: base-rule
detection:
  selection:
    text|contains: boom
  condition: selection
---
title: Group Correlation
id: g-corr
correlation:
  type: event_count
  rules: [base-rule]
  group-by:
    - Missing
  condition: gt 1
");

            var compiled = SigmaRuleCompiler.Compile(ruleSet, LogFieldNames);

            Assert.AreEqual(1, compiled.Errors.Count);
            Assert.AreEqual(1, compiled.Matchers.Count);
            Assert.AreEqual(0, compiled.CorrelationRules.Count);
        }

        // A field of field that no field name of the log matches gives an error line
        // and the correlation rule is not compiled.
        [TestMethod]
        public void CompileGivesErrorForUnknownValueCountFieldAndDropsTheRule()
        {
            var ruleSet = ParseRuleSet(@"
title: Base
id: base-rule
detection:
  selection:
    text|contains: boom
  condition: selection
---
title: Value Count Correlation
id: vc-corr
correlation:
  type: value_count
  rules: [base-rule]
  field: Missing
  condition: gt 1
");

            var compiled = SigmaRuleCompiler.Compile(ruleSet, LogFieldNames);

            Assert.AreEqual(1, compiled.Errors.Count);
            Assert.AreEqual(0, compiled.CorrelationRules.Count);
        }

        // A base rule without detection gives an error line and compiles no matcher.
        [TestMethod]
        public void CompileGivesErrorForBaseRuleWithoutDetection()
        {
            var ruleSet = new SigmaRuleSet(
                new[] { new SigmaRule("u1", "unknown", "Unknown Rule", "high", "stable", null!) },
                Array.Empty<SigmaCorrelationRule>(),
                Array.Empty<string>());

            var compiled = SigmaRuleCompiler.Compile(ruleSet, LogFieldNames);

            Assert.AreEqual(1, compiled.Errors.Count);
            Assert.AreEqual(0, compiled.Matchers.Count);
        }

        // The run of A then B within the timespan gives one alert.
        [TestMethod]
        public void RunGivesOneAlertForAThenB()
        {
            var result = RunLines(
                new[] { "10:00:00.000\tINFO\tA", "10:00:01.000\tINFO\tB" },
                AThenBYaml);

            Assert.AreEqual(0, result.Errors.Count);
            Assert.AreEqual(1, result.Alerts.Count);
            var alert = result.Alerts[0];
            Assert.AreEqual("ab-order", alert.RuleId);
            Assert.AreEqual("A then B", alert.Title);
            CollectionAssert.AreEqual(new[] { 0, 1 }, alert.Lines.ToArray());
        }

        // The run of A, then C, then B gives no alert because C resets the chain.
        [TestMethod]
        public void RunGivesNoAlertWhenCArrivesBetweenAAndB()
        {
            var result = RunLines(
                new[] { "10:00:00.000\tINFO\tA", "10:00:01.000\tINFO\tC", "10:00:02.000\tINFO\tB" },
                AThenBYaml);

            Assert.AreEqual(0, result.Errors.Count);
            Assert.AreEqual(0, result.Alerts.Count);
        }

        // The run of A and a late B gives no alert because B is out of the timespan.
        // The time text of the lines resolves to ticks through the time component.
        [TestMethod]
        public void RunGivesNoAlertWhenBIsOutOfTheTimespan()
        {
            var result = RunLines(
                new[] { "10:00:00.000\tINFO\tA", "10:00:30.000\tINFO\tB" },
                AThenBYaml);

            Assert.AreEqual(0, result.Errors.Count);
            Assert.AreEqual(0, result.Alerts.Count);
        }

        // The components of a line go into the fields of the event.
        // An event_count rule with group-by level fires for the group of the level component.
        [TestMethod]
        public void RunBuildsEventFieldsFromTheLineComponents()
        {
            var ruleSet = ParseRuleSet(@"
title: Error Rule
id: err-rule
detection:
  selection:
    level: ERROR
  condition: selection
---
title: Error Count
id: err-count
correlation:
  type: event_count
  rules: [err-rule]
  group-by:
    - level
  condition: gt 1
");
            var result = RunLines(
                new[] { "10:00:00.000\tERROR\tbad one", "10:00:01.000\tINFO\tfine", "10:00:02.000\tERROR\tbad two" },
                ruleSet);

            Assert.AreEqual(0, result.Errors.Count);
            Assert.AreEqual(1, result.Alerts.Count);
            Assert.AreEqual("ERROR", result.Alerts[0].GroupKey);
        }

        // The run reports the progress from 0 to 1 at each page of 2048 lines.
        [TestMethod]
        public void RunReportsProgressAtEachPage()
        {
            var progress = new ProgressCollector();
            var ruleSet = ParseRuleSet(FillerRulesYaml);
            var lines = CreateFillerLines(4096);

            RunLines(lines, ruleSet, progress: progress);

            Assert.AreEqual(2, progress.Values.Count);
            Assert.AreEqual(0.5, progress.Values[0], 1e-9);
            Assert.AreEqual(1.0, progress.Values[1], 1e-9);
        }

        // The run checks the token of cancellation at each page and throws
        // OperationCanceledException.
        [TestMethod]
        public void RunThrowsWhenCancelledBetweenPages()
        {
            using var cancellationTokenSource = new CancellationTokenSource();
            var progress = new ProgressCollector();
            progress.Reported = () => cancellationTokenSource.Cancel();
            var ruleSet = ParseRuleSet(FillerRulesYaml);
            var lines = CreateFillerLines(4096);

            Assert.ThrowsException<OperationCanceledException>(
                () => RunLines(lines, ruleSet, progress: progress, cancellationToken: cancellationTokenSource.Token));
        }

        // A format with no component time and a rule with Timespan gives an error line
        // and no alert for that rule.
        [TestMethod]
        public void RunGivesErrorWhenFormatHasNoTimeComponentAndRuleHasTimespan()
        {
            var result = RunLines(
                new[] { "10:00:00.000\tINFO\tA", "10:00:01.000\tINFO\tB" },
                AThenBYaml,
                metaInformation: CreateMetaInformation(LogFormatRegexWithoutTime));

            Assert.AreEqual(1, result.Errors.Count);
            Assert.AreEqual(0, result.Alerts.Count);
        }

        // The time text of a line that is in no format gives one error line
        // for the first occurrence and no alert.
        [TestMethod]
        public void RunGivesOneErrorForTheFirstTimeTextInNoFormat()
        {
            var ruleSet = ParseRuleSet(@"
title: Boom Rule
id: boom-rule
detection:
  selection:
    text|contains: boom
  condition: selection
---
title: Boom Count
id: boom-corr
correlation:
  type: event_count
  rules: [boom-rule]
  timespan: 1m
  condition: gt 1
");
            var result = RunLines(
                new[] { "99:99:99.999\tERROR\tboom", "98:98:98.888\tERROR\tsecond boom" },
                ruleSet);

            Assert.AreEqual(1, result.Errors.Count);
            Assert.AreEqual(0, result.Alerts.Count);
        }

        // A facade with a failed load gives an empty result with one error line.
        [TestMethod]
        public void RunGivesOneErrorWhenTheLoadFailed()
        {
            var path = CreateTempFile(Encoding.UTF8.GetBytes("10:00:00.000\tINFO\tA\r\n"));
            try
            {
                var facade = CreateFacade(path, CreateMetaInformation(LogFormatRegex));
                using (var lockHandle = new FileStream(
                    path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    lockHandle.Lock(0, facade.LogFile.FileSize);
                    using (var loader = new Loader(facade.LogFile, new EmptyLineDataConsumer(), NullLogger.Instance, facade))
                    {
                        Assert.IsTrue(SpinUntil(() => facade.IsLoadFailed, CompletionTimeout),
                            "The load did not fail in time.");
                    }
                }

                var ruleSet = ParseRuleSet(AThenBYaml);
                var result = CorrelationRunner.Run(facade, ruleSet, null, CancellationToken.None);

                Assert.AreEqual(0, result.Alerts.Count);
                Assert.AreEqual(1, result.Errors.Count);
            }
            finally
            {
                File.Delete(path);
            }
        }

        private const string FillerRulesYaml = @"
title: Filler Rule
id: filler-rule
detection:
  keywords:
    - filler
---
title: Filler Count
id: filler-count
correlation:
  type: event_count
  rules: [filler-rule]
  condition: gt 1000000
";

        private static IReadOnlyList<string> CreateFillerLines(int lineCount)
        {
            var lines = new string[lineCount];
            for (var i = 0; i < lineCount; i++)
                lines[i] = "10:00:00.000\tINFO\tfiller " + i.ToString("D6");
            return lines;
        }

        private static LineMatcher FindMatcher(CompiledRuleSet compiled, string key)
        {
            foreach (var matcher in compiled.Matchers)
            {
                if (matcher.Key == key)
                    return matcher.Matcher;
            }

            throw new AssertFailedException($"No compiled matcher for '{key}'.");
        }

        private static CorrelationResult RunLines(
            IReadOnlyList<string> lines,
            string yaml,
            LogMetaInformation? metaInformation = null,
            IProgress<double>? progress = null,
            CancellationToken cancellationToken = default)
        {
            return RunLines(lines, ParseRuleSet(yaml), metaInformation, progress, cancellationToken);
        }

        private static CorrelationResult RunLines(
            IReadOnlyList<string> lines,
            SigmaRuleSet ruleSet,
            LogMetaInformation? metaInformation = null,
            IProgress<double>? progress = null,
            CancellationToken cancellationToken = default)
        {
            var (content, lineOffsets) = CreateLogContent(lines);
            var path = CreateTempFile(content);
            try
            {
                var facade = CreateLoadedFacade(
                    path, lineOffsets, metaInformation ?? CreateMetaInformation(LogFormatRegex));
                return CorrelationRunner.Run(facade, ruleSet, progress, cancellationToken);
            }
            finally
            {
                File.Delete(path);
            }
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

        // The pattern of LoaderTests.CreateFacade and CreateSearchFacade: a facade
        // over a temp file with a synchronous filled line index.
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

        private static LogModelFacade CreateFacade(string path, LogMetaInformation metaInformation)
        {
            var logFile = new LogFile(path, 0);
            var lineIndex = new LineIndex();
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

        private static SigmaRuleSet ParseRuleSet(string yaml)
        {
            return SigmaRuleParser.Parse(new StringReader(yaml), "test.yaml");
        }

        private static string CreateTempFile(byte[] content)
        {
            var path = Path.Combine(Path.GetTempPath(),
                "LogGrokCoreTests_" + Guid.NewGuid().ToString("N") + ".log");
            File.WriteAllBytes(path, content);
            return path;
        }

        private static bool SpinUntil(Func<bool> condition, TimeSpan timeout)
        {
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            while (stopwatch.Elapsed < timeout)
            {
                if (condition())
                    return true;
                Thread.Sleep(10);
            }

            return condition();
        }

        private sealed class TestFields : ILineFields
        {
            private readonly IReadOnlyDictionary<string, string> _values;

            public TestFields(IReadOnlyDictionary<string, string> values)
            {
                _values = values;
            }

            public bool TryGet(string fieldName, out string value)
            {
                return _values.TryGetValue(fieldName, out value!);
            }
        }

        private sealed class ProgressCollector : IProgress<double>
        {
            public List<double> Values { get; } = new();

            public Action? Reported { get; set; }

            public void Report(double value)
            {
                Values.Add(value);
                Reported?.Invoke();
            }
        }

        private sealed class EmptyLineDataConsumer : ILineDataConsumer
        {
            public void AddLineData(long offset, Span<byte> lineData)
            {
            }

            public void CompleteAdding(long totalBytesRead)
            {
            }

            public void Cancel()
            {
            }
        }
    }
}
