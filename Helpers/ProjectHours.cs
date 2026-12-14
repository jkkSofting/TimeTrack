using System;
using System.Collections.Generic;
using System.Linq;

namespace Zeitmanagement.Helpers
{
    /// <summary>
    /// Stundenberechnung für die Projektseite. Reine Funktionen ohne Datenbank, damit sie testbar sind.
    /// </summary>
    internal static class ProjectHours
    {
        /// <summary>Dauer einer Buchung in ganzen Minuten (kaufmännisch gerundet).</summary>
        public static int ToMinutes(TimeSpan duration)
        {
            return (int)Math.Round(duration.TotalMinutes);
        }

        /// <summary>
        /// Summe der Stunden eines Projekts, aufgerundet wie in der SAP-Verrechnung: je nach <paramref name="mode"/> die
        /// Summe jedes Tages oder jede Buchung einzeln.
        /// </summary>
        public static double RoundedHours(IEnumerable<(DateTime Date, int Minutes)> entries, int roundingMinutes, RoundingMode mode)
        {
            if (entries == null)
                return 0;

            var minutes = mode == RoundingMode.PerBooking
                ? entries.Select(e => e.Minutes)
                : entries.GroupBy(e => e.Date.Date).Select(day => day.Sum(e => e.Minutes));
            return RoundedHours(minutes, roundingMinutes);
        }

        /// <summary>
        /// Summe der Stunden, wenn jeder Wert einzeln auf die Rundung aufgerundet wird.
        /// Rundung 0 = Aus, dann entspricht das Ergebnis der reinen Summe.
        /// </summary>
        public static double RoundedHours(IEnumerable<int> entryMinutes, int roundingMinutes)
        {
            int total = 0;
            if (entryMinutes == null)
                return 0;

            foreach (var minutes in entryMinutes)
                total += RoundingOptions.RoundUp(minutes, roundingMinutes);

            return total / 60.0;
        }
    }
}
