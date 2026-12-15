using System.Collections.Generic;

namespace LogGrokCore.Correlator.Engine
{
    /// <summary>
    /// An alert that a correlation rule produced.
    /// </summary>
    /// <param name="RuleId">The identifier of the correlation rule.</param>
    /// <param name="Title">The title of the correlation rule.</param>
    /// <param name="Level">The level of the correlation rule.</param>
    /// <param name="GroupKey">The group key of the state that fired.</param>
    /// <param name="Lines">The line numbers of the events of the state.</param>
    /// <param name="StartTicks">The ticks of the first event of the state.</param>
    /// <param name="EndTicks">The ticks of the event that completed the state.</param>
    public sealed record Alert(
        string RuleId,
        string Title,
        string Level,
        string GroupKey,
        IReadOnlyList<int> Lines,
        long StartTicks,
        long EndTicks);
}
