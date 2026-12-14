using System;
using System.Collections.Generic;
using System.Linq;

namespace Zeitmanagement.Helpers
{
    /// <summary>Worauf die Rundung eines Projekts angewendet wird.</summary>
    public enum RoundingMode
    {
        /// <summary>Auf die Tagessumme des Kostenträgers (Standard).</summary>
        DailyTotal,
        /// <summary>Auf jede einzelne Buchung.</summary>
        PerBooking
    }

    /// <summary>Eine Buchung, für die die Aufrundung bestimmt wird.</summary>
    internal struct RoundingItem
    {
        public RoundingItem(string project, string carrier, bool isExternal, DateTime date, int startMin, int lengthMin, int unit)
        {
            Project = project; Carrier = carrier; IsExternal = isExternal; Date = date; StartMin = startMin; LengthMin = lengthMin; Unit = unit;
        }

        public string Project { get; }
        /// <summary>Kostenträger des Projekts (leer: keiner).</summary>
        public string Carrier { get; }
        public bool IsExternal { get; }
        public DateTime Date { get; }
        public int StartMin { get; }
        public int LengthMin { get; }
        /// <summary>Rundungseinheit des Projekts in Minuten (0 = aus).</summary>
        public int Unit { get; }
    }

    /// <summary>
    /// Erlaubte Rundungseinheiten je Projekt für die SAP-Verrechnung ("pro angefangene Zeiteinheit").
    /// 0 = Aus, sonst wird je nach <see cref="RoundingMode"/> die Tagessumme des Kostenträgers oder jede Buchung auf die
    /// nächste volle Einheit aufgerundet.
    /// </summary>
    internal static class RoundingOptions
    {
        /// <summary>Erlaubte Werte in Minuten (0 = Aus).</summary>
        public static readonly int[] Allowed = { 0, 5, 10, 15, 60 };

        /// <summary>Liefert den Wert, wenn erlaubt, sonst 0 (Aus).</summary>
        public static int Normalize(int minutes)
        {
            return Array.IndexOf(Allowed, minutes) >= 0 ? minutes : 0;
        }

        /// <summary>Anzeigetext, z. B. "Aus", "15 Minuten", "60 Minuten".</summary>
        public static string Label(int minutes)
        {
            minutes = Normalize(minutes);
            return minutes == 0 ? "Aus" : minutes + " Minuten";
        }

        /// <summary>Globale Standardrundung, solange in den Einstellungen nichts anderes gewählt wurde.</summary>
        public const int DefaultGlobalMinutes = 15;

        /// <summary>
        /// Effektive Rundung eines Projekts: die globale Standardrundung, wenn das Projekt sie erbt,
        /// sonst der eigene Wert (0 = für dieses Projekt aus). Das Ergebnis ist immer ein erlaubter Wert.
        /// </summary>
        public static int Resolve(bool useGlobal, int ownMinutes, int globalMinutes)
        {
            return useGlobal ? Normalize(globalMinutes) : Normalize(ownMinutes);
        }

        /// <summary>Anzeigetext für die Auswahl am Projekt, z. B. "Standard (15 Minuten)", "Standard (Aus)", "Aus", "10 Minuten".</summary>
        public static string LabelFor(bool useGlobal, int ownMinutes, int globalMinutes)
        {
            return useGlobal ? "Standard (" + Label(globalMinutes) + ")" : Label(ownMinutes);
        }

        /// <summary>Rundet eine Dauer auf das nächste Vielfache der Einheit auf (Einheit 0 = unverändert).</summary>
        public static int RoundUp(int lengthMin, int roundingMinutes)
        {
            roundingMinutes = Normalize(roundingMinutes);
            if (roundingMinutes <= 0 || lengthMin <= 0) return lengthMin;
            int rem = lengthMin % roundingMinutes;
            return rem == 0 ? lengthMin : lengthMin + (roundingMinutes - rem);
        }

        /// <summary>Minuten, um die eine Dauer durch die Aufrundung länger wird (0, wenn nichts aufgerundet wird).</summary>
        public static int AddedMinutes(int lengthMin, int roundingMinutes)
        {
            return RoundUp(lengthMin, roundingMinutes) - lengthMin;
        }

        /// <summary>
        /// Die Aufrundung jeder Buchung in Minuten, in der Reihenfolge von <paramref name="bookings"/>. Bei
        /// <see cref="RoundingMode.DailyTotal"/> wird je Tag, Kostenträger und Typ (intern/extern, wie die Zeilen der
        /// SAP-Verrechnung) nur einmal die Summe aufgerundet; die Minuten bekommt die Buchung, die als letzte endet, die
        /// übrigen bleiben bei 0. Projekte ohne Kostenträger werden je Projekt gerundet. Buchungen von Projekten ohne
        /// Rundung zählen nicht zur Summe; haben die Projekte eines Kostenträgers verschiedene Einheiten, gilt die größte.
        /// </summary>
        public static int[] AddedMinutesPerBooking(IReadOnlyList<RoundingItem> bookings, RoundingMode mode)
        {
            if (mode == RoundingMode.PerBooking)
                return bookings.Select(b => AddedMinutes(b.LengthMin, b.Unit)).ToArray();

            var added = new int[bookings.Count];
            var days = Enumerable.Range(0, bookings.Count)
                .Where(i => Normalize(bookings[i].Unit) > 0)
                .GroupBy(i => DailyTotalKey(bookings[i]));
            foreach (var day in days)
            {
                int last = day
                    .OrderByDescending(i => bookings[i].StartMin + bookings[i].LengthMin)
                    .ThenByDescending(i => bookings[i].StartMin)
                    .ThenBy(i => bookings[i].Project, StringComparer.OrdinalIgnoreCase)
                    .First();
                added[last] = AddedMinutes(day.Sum(i => bookings[i].LengthMin), day.Max(i => Normalize(bookings[i].Unit)));
            }
            return added;
        }

        /// <summary>
        /// Die Zeile der SAP-Verrechnung, zu der eine Buchung zählt: Kostenträger (ohne Kostenträger: das Projekt) und intern/extern.
        /// </summary>
        public static Tuple<bool, string, bool> LineKey(string project, string carrier, bool isExternal)
        {
            bool hasCarrier = !string.IsNullOrWhiteSpace(carrier);
            var name = hasCarrier ? carrier : (project ?? string.Empty).ToUpperInvariant();
            return Tuple.Create(hasCarrier, name, isExternal);
        }

        private static Tuple<Tuple<bool, string, bool>, DateTime> DailyTotalKey(RoundingItem booking)
        {
            return Tuple.Create(LineKey(booking.Project, booking.Carrier, booking.IsExternal), booking.Date.Date);
        }
    }
}
