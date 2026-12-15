using System;
using System.Collections.Generic;

namespace LogGrokCore.Correlator.Engine
{
    /// <summary>
    /// The kind of correlation that a rule performs.
    /// </summary>
    public enum CorrelationType
    {
        EventCount,
        ValueCount,
        Temporal,
        TemporalOrdered,
    }

    /// <summary>
    /// A correlation rule that combines base rules into one alert.
    /// </summary>
    /// <param name="Id">The identifier of the rule.</param>
    /// <param name="Title">The title for alerts of the rule.</param>
    /// <param name="Level">The level for alerts of the rule.</param>
    /// <param name="Type">The correlation type.</param>
    /// <param name="Rules">The identifiers of the base rules.</param>
    /// <param name="GroupBy">The field names whose values build the group key.</param>
    /// <param name="Timespan">The time window of the rule; null means no test of the time.</param>
    /// <param name="ConditionOperator">The operator of the count condition: gt, gte, lt, lte, or eq; default gt.</param>
    /// <param name="ConditionCount">The value that the count condition compares with.</param>
    /// <param name="Field">The field names whose values a ValueCount rule counts; null for other types.</param>
    /// <param name="ResetRules">The base rules whose match ends a pending state.</param>
    public sealed record CorrelationRule(
        string Id,
        string Title,
        string Level,
        CorrelationType Type,
        IReadOnlyList<string> Rules,
        IReadOnlyList<string> GroupBy,
        TimeSpan? Timespan,
        string? ConditionOperator,
        int? ConditionCount,
        IReadOnlyList<string>? Field,
        IReadOnlyList<string> ResetRules);

    /// <summary>
    /// One log line with the base rules that matched it.
    /// </summary>
    public sealed class LogEvent
    {
        private static readonly IReadOnlyDictionary<string, string> EmptyFields =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public LogEvent(
            int lineNumber,
            long ticks,
            IReadOnlyList<string> matchedRules,
            IReadOnlyDictionary<string, string>? fields = null)
        {
            LineNumber = lineNumber;
            Ticks = ticks;
            MatchedRules = matchedRules;
            // A field name compares with no regard for case.
            Fields = fields == null
                ? EmptyFields
                : new Dictionary<string, string>(fields, StringComparer.OrdinalIgnoreCase);
        }

        public int LineNumber { get; }

        public long Ticks { get; }

        /// <summary>
        /// The identifiers of the base rules that match the line.
        /// </summary>
        public IReadOnlyList<string> MatchedRules { get; }

        public IReadOnlyDictionary<string, string> Fields { get; }
    }
}
