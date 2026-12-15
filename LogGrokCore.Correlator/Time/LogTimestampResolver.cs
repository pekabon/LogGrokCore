using System;
using System.Globalization;

namespace LogGrokCore.Correlator.Time
{
    /// <summary>
    /// Resolves the text time of a log line to <see cref="DateTime"/> ticks.
    /// One instance serves one run: it keeps the time of the previous line
    /// and rolls the date over midnight for values with a time of the day only.
    /// </summary>
    public sealed class LogTimestampResolver
    {
        private static readonly string[] DateFormats =
        {
            "yyyy-MM-dd HH:mm:ss.fff",
            "yyyy-MM-dd HH:mm:ss",
            "yyyy-MM-ddTHH:mm:ss.fff",
            "yyyy-MM-ddTHH:mm:ss",
            "dd.MM.yyyy HH:mm:ss.fff",
            "dd.MM.yyyy HH:mm:ss",
        };

        private static readonly string[] TimeOfDayFormats =
        {
            "HH:mm:ss.fff",
            "HH:mm:ss,fff",
            "HH:mm:ss",
        };

        private long _previousTicks;

        public bool TryResolve(string? timeText, out long ticks)
        {
            ticks = 0;
            if (string.IsNullOrEmpty(timeText))
            {
                return false;
            }

            if (DateTime.TryParseExact(
                    timeText,
                    DateFormats,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var dated))
            {
                _previousTicks = dated.Ticks;
                ticks = dated.Ticks;
                return true;
            }

            if (!DateTime.TryParseExact(
                    timeText,
                    TimeOfDayFormats,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var timeOfDay))
            {
                return false;
            }

            // A time of the day only continues on the date of the previous line.
            // The initial state (ticks 0) is the date 0001-01-01 at 00:00:00.
            var previous = new DateTime(_previousTicks);
            var rollOverDays = timeOfDay.TimeOfDay < previous.TimeOfDay ? 1 : 0;
            var resolved = previous.Date.AddDays(rollOverDays) + timeOfDay.TimeOfDay;
            _previousTicks = resolved.Ticks;
            ticks = resolved.Ticks;
            return true;
        }
    }
}
