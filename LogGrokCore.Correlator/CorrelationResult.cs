using System.Collections.Generic;
using LogGrokCore.Correlator.Engine;

namespace LogGrokCore.Correlator
{
    /// <summary>The result of a correlation run: the alerts and the defect lines.</summary>
    public sealed record CorrelationResult(IReadOnlyList<Alert> Alerts, IReadOnlyList<string> Errors);
}
