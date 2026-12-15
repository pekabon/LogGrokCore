using System;
using System.Collections.Generic;
using System.Threading;
using LogGrokCore.Correlator.Detection;
using LogGrokCore.Correlator.Engine;
using LogGrokCore.Correlator.Sigma;
using LogGrokCore.Correlator.Time;
using LogGrokCore.Data;
using LogGrokCore.Data.Monikers;

namespace LogGrokCore.Correlator
{
    /// <summary>
    /// Runs a rule set over the lines of a loaded log and collects the alerts of the engine.
    /// </summary>
    public static class CorrelationRunner
    {
        private const int PageSize = 2048;
        private const string TimeFieldName = "time";

        public static CorrelationResult Run(
            LogModelFacade facade,
            SigmaRuleSet ruleSet,
            IProgress<double>? progress,
            CancellationToken cancellationToken)
        {
            if (facade == null)
                throw new ArgumentNullException(nameof(facade));
            if (ruleSet == null)
                throw new ArgumentNullException(nameof(ruleSet));

            if (facade.IsLoadFailed)
                return new CorrelationResult(
                    Array.Empty<Alert>(),
                    new[] { "The load of the log failed." });

            var fieldNames = facade.MetaInformation.FieldNames;
            var compiled = SigmaRuleCompiler.Compile(ruleSet, fieldNames);
            var errors = new List<string>(compiled.Errors);
            var alerts = new List<Alert>();
            var hasSelectionMatchers = false;
            foreach (var matcher in compiled.Matchers)
            {
                if (matcher.UsesSelections)
                {
                    hasSelectionMatchers = true;
                    break;
                }
            }

            // Without a matcher or without a correlation rule the run can produce no alert.
            if (compiled.Matchers.Count == 0 || compiled.CorrelationRules.Count == 0)
            {
                progress?.Report(1.0);
                return new CorrelationResult(alerts, errors);
            }

            var engine = new CorrelationEngine(compiled.CorrelationRules);
            var timestampResolver = new LogTimestampResolver();
            var lineProvider = facade.LineProvider;
            var totalLines = lineProvider.Count;
            if (totalLines == 0)
            {
                progress?.Report(1.0);
                return new CorrelationResult(alerts, errors);
            }

            var componentCount = fieldNames.Length;
            var timeFieldIndex = IndexOfField(fieldNames, TimeFieldName);
            // One meta information buffer is reused for every line of the run.
            var metaBuffer = new int[LineMetaInformation.GetSizeInts(componentCount)];
            var page = new (int, string)[Math.Min(PageSize, totalLines)];
            var matchedKeys = new List<string>(8);
            var eventFields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var lineFields = new LineFields();
            var hasUnresolvedTimeError = false;

            for (var start = 0; start < totalLines; start += PageSize)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var lineCount = Math.Min(PageSize, totalLines - start);
                lineProvider.Fetch(start, page.AsSpan(0, lineCount));
                for (var i = 0; i < lineCount; i++)
                {
                    var (lineNumber, line) = page[i];

                    matchedKeys.Clear();
                    foreach (var matcher in compiled.Matchers)
                    {
                        if (matcher.Matcher.Matches(line, null))
                            matchedKeys.Add(matcher.Key);
                    }

                    var isParsed = TryParseLine(facade.LineParser, line, componentCount, metaBuffer);
                    if (matchedKeys.Count == 0 && hasSelectionMatchers && isParsed)
                    {
                        lineFields.Bind(line, metaBuffer, fieldNames);
                        foreach (var matcher in compiled.Matchers)
                        {
                            if (matcher.UsesSelections && matcher.Matcher.Matches(line, lineFields))
                                matchedKeys.Add(matcher.Key);
                        }
                    }

                    if (matchedKeys.Count == 0)
                        continue;

                    long ticks = 0;
                    if (!isParsed)
                    {
                        // Without a parse the components and the time text are not available.
                        if (timeFieldIndex >= 0)
                        {
                            ReportUnresolvedTime(errors, string.Empty, lineNumber, ref hasUnresolvedTimeError);
                            continue;
                        }

                        ticks = 0;
                    }
                    else
                    {
                        var components = new ParsedLineComponents(metaBuffer.AsSpan(1));
                        var lineSpan = line.AsSpan();
                        var timeText = timeFieldIndex >= 0
                            ? components.GetComponent(lineSpan, timeFieldIndex).ToString()
                            : null;
                        if (timeFieldIndex >= 0 && !timestampResolver.TryResolve(timeText, out ticks))
                        {
                            ReportUnresolvedTime(errors, timeText!, lineNumber, ref hasUnresolvedTimeError);
                            continue;
                        }

                        eventFields.Clear();
                        for (var fieldIndex = 0; fieldIndex < componentCount; fieldIndex++)
                        {
                            eventFields[fieldNames[fieldIndex]] =
                                components.GetComponent(lineSpan, fieldIndex).ToString();
                        }
                    }

                    var eventAlerts = engine.Process(
                        new LogEvent(lineNumber, ticks, matchedKeys.ToArray(), isParsed ? eventFields : null));
                    alerts.AddRange(eventAlerts);
                }

                progress?.Report((double)(start + lineCount) / totalLines);
            }

            return new CorrelationResult(alerts, errors);
        }

        private static bool TryParseLine(ILineParser lineParser, string line, int componentCount, int[] metaBuffer)
        {
            var lineMetaInformation = new LineMetaInformation(metaBuffer, componentCount);
            return lineParser.TryParse(line, 0, line.Length, lineMetaInformation.ParsedLineComponents);
        }

        private static void ReportUnresolvedTime(
            List<string> errors, string timeText, int lineNumber, ref bool hasUnresolvedTimeError)
        {
            // One line for the first occurrence only.
            if (hasUnresolvedTimeError)
                return;
            hasUnresolvedTimeError = true;
            errors.Add($"The time '{timeText}' of the line {lineNumber} is in no known format.");
        }

        private static int IndexOfField(IReadOnlyList<string> fieldNames, string fieldName)
        {
            for (var i = 0; i < fieldNames.Count; i++)
            {
                if (string.Equals(fieldNames[i], fieldName, StringComparison.OrdinalIgnoreCase))
                    return i;
            }

            return -1;
        }

        /// <summary>A view of the parsed components of one line. The bind stays valid until the next parse of the buffer.</summary>
        private sealed class LineFields : ILineFields
        {
            private string _line = string.Empty;
            private int[] _metaBuffer = Array.Empty<int>();
            private IReadOnlyList<string> _fieldNames = Array.Empty<string>();

            public void Bind(string line, int[] metaBuffer, IReadOnlyList<string> fieldNames)
            {
                _line = line;
                _metaBuffer = metaBuffer;
                _fieldNames = fieldNames;
            }

            public bool TryGet(string fieldName, out string value)
            {
                for (var i = 0; i < _fieldNames.Count; i++)
                {
                    if (string.Equals(_fieldNames[i], fieldName, StringComparison.OrdinalIgnoreCase))
                    {
                        var components = new ParsedLineComponents(_metaBuffer.AsSpan(1));
                        value = components.GetComponent(_line.AsSpan(), i).ToString();
                        return true;
                    }
                }

                value = string.Empty;
                return false;
            }
        }
    }
}
