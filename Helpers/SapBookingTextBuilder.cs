using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Zeitmanagement.Helpers
{
    /// <summary>Eine Buchung mit ihrem Buchungstext (Beschreibung), wie sie aus der SAP-Verrechnung kopiert wird.</summary>
    internal sealed class SapBookingText
    {
        public DateTime Date { get; set; }
        /// <summary>Beginn und Ende der Buchung (Minuten seit 00:00), wie gebucht.</summary>
        public int StartMin { get; set; }
        public int EndMin { get; set; }
        public string Project { get; set; }
        public bool IsExternal { get; set; }
        public string Text { get; set; }
    }

    /// <summary>
    /// Baut den Text, den die SAP-Verrechnung für die Zeile eines Kostenträgers an einem Tag in die Zwischenablage legt: die
    /// Buchungstexte der Buchungen dieses Kostenträgers an dem Tag, auch der von früheren Tagen übernommenen. Buchungen ohne Text
    /// fehlen. Die Reihenfolge ist die Zeit: erst die früheren Tage, dann der Tag selbst, je Tag nach Beginn der Buchung.
    /// </summary>
    internal static class SapBookingTextBuilder
    {
        private static readonly Regex LineBreaks = new Regex(@"\s*[\r\n]+\s*", RegexOptions.Compiled);

        /// <param name="bookings">Die Buchungen des Kostenträgers an dem Tag (eigene und übernommene).</param>
        /// <param name="day">Der Tag der Karte: Buchungen von anderen Tagen bekommen in der ausführlichen Form das Datum vorangestellt.</param>
        /// <param name="detailed">
        /// false: nur die Texte, eine Zeile je Buchung (zum Einfügen in ein SAP-Feld).
        /// true: je Zeile "08:00–10:00 · Projekt: Text", bei Buchungen anderer Tage mit Datum davor.
        /// </param>
        /// <returns>Der Text, leer wenn keine Buchung einen Text hat.</returns>
        public static string Build(IEnumerable<SapBookingText> bookings, DateTime day, bool detailed)
        {
            var lines = bookings
                .Where(b => b != null && !string.IsNullOrWhiteSpace(b.Text))
                .OrderBy(b => b.Date)
                .ThenBy(b => b.StartMin)
                .ThenBy(b => b.EndMin)
                .Select(b => detailed ? Detailed(b, day) : OneLine(b.Text));
            return string.Join(Environment.NewLine, lines);
        }

        /// <summary>Anzahl der Buchungen mit Text (so viele Zeilen hat der Text).</summary>
        public static int CountWithText(IEnumerable<SapBookingText> bookings)
        {
            return bookings.Count(b => b != null && !string.IsNullOrWhiteSpace(b.Text));
        }

        private static string Detailed(SapBookingText b, DateTime day)
        {
            string when = $"{Clock(b.StartMin)}–{Clock(b.EndMin)}";
            if (b.Date.Date != day.Date)
                when = b.Date.ToString("ddd dd.MM.", CultureInfo.CurrentCulture) + " " + when;
            string project = string.IsNullOrWhiteSpace(b.Project) ? string.Empty : b.Project.Trim() + ": ";
            return $"{when} · {project}{OneLine(b.Text)}";
        }

        /// <summary>Ein Text mit Zeilenumbrüchen wird eine Zeile, damit jede Buchung genau eine Zeile bleibt.</summary>
        private static string OneLine(string text)
        {
            return LineBreaks.Replace(text.Trim(), " ");
        }

        private static string Clock(int minutes)
        {
            return $"{minutes / 60:D2}:{minutes % 60:D2}";
        }
    }
}
