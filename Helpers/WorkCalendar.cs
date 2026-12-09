using System;
using System.Collections.Generic;
using System.Linq;

namespace Zeitmanagement.Helpers
{
    /// <summary>Ein Bundesland, für das gesetzliche Feiertage gelten.</summary>
    internal sealed class FederalState
    {
        public FederalState(string code, string name) { Code = code; Name = name; }

        /// <summary>Kürzel (z. B. "BY"); leer = nur bundesweite Feiertage.</summary>
        public string Code { get; }
        public string Name { get; }
        public override string ToString() { return Name; }
    }

    /// <summary>Gesetzliche Feiertage in Deutschland (bundesweit und je Bundesland).</summary>
    internal static class GermanHolidays
    {
        public static readonly IReadOnlyList<FederalState> States = new[]
        {
            new FederalState("", "Nur bundesweite Feiertage"),
            new FederalState("BW", "Baden-Württemberg"),
            new FederalState("BY", "Bayern"),
            new FederalState("BE", "Berlin"),
            new FederalState("BB", "Brandenburg"),
            new FederalState("HB", "Bremen"),
            new FederalState("HH", "Hamburg"),
            new FederalState("HE", "Hessen"),
            new FederalState("MV", "Mecklenburg-Vorpommern"),
            new FederalState("NI", "Niedersachsen"),
            new FederalState("NW", "Nordrhein-Westfalen"),
            new FederalState("RP", "Rheinland-Pfalz"),
            new FederalState("SL", "Saarland"),
            new FederalState("SN", "Sachsen"),
            new FederalState("ST", "Sachsen-Anhalt"),
            new FederalState("SH", "Schleswig-Holstein"),
            new FederalState("TH", "Thüringen")
        };

        /// <summary>Normalisiert ein Kürzel: unbekannte Werte werden zu "" (nur bundesweit).</summary>
        public static string NormalizeState(string code)
        {
            var c = (code ?? string.Empty).Trim().ToUpperInvariant();
            return States.Any(s => s.Code == c) ? c : string.Empty;
        }

        /// <summary>Ostersonntag (Gaußsche Osterformel).</summary>
        public static DateTime EasterSunday(int year)
        {
            int a = year % 19, b = year / 100, c = year % 100;
            int d = b / 4, e = b % 4, f = (b + 8) / 25, g = (b - f + 1) / 3;
            int h = (19 * a + b - d - g + 15) % 30;
            int i = c / 4, k = c % 4;
            int l = (32 + 2 * e + 2 * i - h - k) % 7;
            int m = (a + 11 * h + 22 * l) / 451;
            int month = (h + l - 7 * m + 114) / 31;
            int day = (h + l - 7 * m + 114) % 31 + 1;
            return new DateTime(year, month, day);
        }

        /// <summary>Alle Feiertage eines Jahres im Bundesland mit Namen.</summary>
        public static IReadOnlyDictionary<DateTime, string> ForYear(int year, string state)
        {
            state = NormalizeState(state);
            var easter = EasterSunday(year);
            var map = new Dictionary<DateTime, string>();

            void Add(DateTime d, string name) { map[d.Date] = name; }
            bool In(params string[] codes) { return codes.Contains(state); }

            Add(new DateTime(year, 1, 1), "Neujahr");
            Add(easter.AddDays(-2), "Karfreitag");
            Add(easter.AddDays(1), "Ostermontag");
            Add(new DateTime(year, 5, 1), "Tag der Arbeit");
            Add(easter.AddDays(39), "Christi Himmelfahrt");
            Add(easter.AddDays(50), "Pfingstmontag");
            Add(new DateTime(year, 10, 3), "Tag der Deutschen Einheit");
            Add(new DateTime(year, 12, 25), "1. Weihnachtstag");
            Add(new DateTime(year, 12, 26), "2. Weihnachtstag");

            if (In("BW", "BY", "ST")) Add(new DateTime(year, 1, 6), "Heilige Drei Könige");
            if (In("BE") || (In("MV") && year >= 2023)) Add(new DateTime(year, 3, 8), "Internationaler Frauentag");
            if (In("BW", "BY", "HE", "NW", "RP", "SL")) Add(easter.AddDays(60), "Fronleichnam");
            if (In("SL")) Add(new DateTime(year, 8, 15), "Mariä Himmelfahrt");
            if (In("TH") && year >= 2019) Add(new DateTime(year, 9, 20), "Weltkindertag");
            if (In("BB", "MV", "SN", "ST", "TH") || (In("HB", "HH", "NI", "SH") && year >= 2018))
                Add(new DateTime(year, 10, 31), "Reformationstag");
            if (In("BW", "BY", "NW", "RP", "SL")) Add(new DateTime(year, 11, 1), "Allerheiligen");
            if (In("SN"))
            {
                // Mittwoch vor dem 23. November
                var d = new DateTime(year, 11, 22);
                while (d.DayOfWeek != DayOfWeek.Wednesday) d = d.AddDays(-1);
                Add(d, "Buß- und Bettag");
            }
            return map;
        }

        /// <summary>Name des Feiertags an diesem Tag, sonst null.</summary>
        public static string NameOf(DateTime date, string state)
        {
            string name;
            return ForYear(date.Year, state).TryGetValue(date.Date, out name) ? name : null;
        }

        public static bool IsHoliday(DateTime date, string state) { return NameOf(date, state) != null; }
    }

    /// <summary>Ein Urlaubszeitraum (von/bis einschließlich).</summary>
    internal sealed class VacationPeriod
    {
        public long Id { get; set; }
        public DateTime From { get; set; }
        public DateTime To { get; set; }
        public string Note { get; set; }

        public bool Contains(DateTime day) { return day.Date >= From.Date && day.Date <= To.Date; }
    }

    /// <summary>
    /// Welche Tage nicht arbeitsfrei im Sinne der SAP-Verrechnung sind: Samstag, Sonntag, gesetzliche Feiertage des
    /// Bundeslands und eingetragener Urlaub. Solche Tage werden in der SAP-Verrechnung nicht verrechnet: Buchungen von
    /// diesen Tagen und übertragene Zeit warten auf den nächsten Arbeitstag.
    /// </summary>
    internal sealed class WorkCalendar
    {
        private readonly string _state;
        private readonly IReadOnlyList<VacationPeriod> _vacations;

        public WorkCalendar(string state, IEnumerable<VacationPeriod> vacations)
        {
            _state = GermanHolidays.NormalizeState(state);
            _vacations = (vacations ?? Enumerable.Empty<VacationPeriod>()).ToList();
        }

        public static bool IsWeekend(DateTime d) { return d.DayOfWeek == DayOfWeek.Saturday || d.DayOfWeek == DayOfWeek.Sunday; }

        /// <summary>True, wenn an diesem Tag keine Zeit hin übertragen werden darf.</summary>
        public bool IsNonWorkingDay(DateTime d)
        {
            return IsWeekend(d) || GermanHolidays.IsHoliday(d, _state) || _vacations.Any(v => v.Contains(d));
        }
    }
}
