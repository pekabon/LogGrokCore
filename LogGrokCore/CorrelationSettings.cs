using System;

namespace LogGrokCore
{
    public class CorrelationSettings
    {
        // The correlation rules run only when the switch is on.
        public bool Enabled { get; set; } = true;

        // The correlation rules run after the load of a log when the switch is on.
        public bool AutoRun { get; set; }

        // Empty: the loader uses the folder rules in the data directory of the application.
        // A relative path is relative to the directory of the application.
        public string RulesFolder { get; set; } = string.Empty;

        // The keys of the correlation rules that do not run.
        public string[] DisabledRules { get; set; } = Array.Empty<string>();
    }
}
