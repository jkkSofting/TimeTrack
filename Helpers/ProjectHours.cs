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
        /// Stunden je Projekt, aufgerundet wie in der SAP-Verrechnung (siehe <see cref="RoundingOptions.AddedMinutesPerBooking"/>).
        /// Es werden die Buchungen aller Projekte zusammen gebraucht, weil sich Projekte mit gleichem Kostenträger die
        /// Tagessumme teilen.
        /// </summary>
        public static Dictionary<string, double> RoundedHoursByProject(IReadOnlyList<RoundingItem> bookings, RoundingMode mode)
        {
            var added = RoundingOptions.AddedMinutesPerBooking(bookings, mode);
            return Enumerable.Range(0, bookings.Count)
                .GroupBy(i => bookings[i].Project ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Sum(i => bookings[i].LengthMin + added[i]) / 60.0, StringComparer.OrdinalIgnoreCase);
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
