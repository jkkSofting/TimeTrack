// Target: .NET Framework + C# 7.3
using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Globalization;
using Zeitmanagement.Helpers;

// Arbeitskalender: Bundesland für die gesetzlichen Feiertage, eingetragener Urlaub und die höchste Wochenarbeitszeit. Alles liegt
// in derselben Datenbank wie die Zeiterfassung, damit Sicherungen es mitnehmen. Die Zeiterfassungstabellen bleiben unberührt;
// keine dieser Angaben ändert Buchungen, sie wirken nur auf die SAP-Verrechnung.
public sealed partial class TimeTracker
{
    private const string StateKey = "bundesland";
    private const string MaxWeekHoursKey = "max_wochenstunden";
    /// <summary>Stunden einer ganzen Woche; mehr lässt sich nicht einstellen.</summary>
    internal const int HoursPerWeek = 168;
    private const string DateFormat = "yyyy-MM-dd";

    /// <summary>Legt die Urlaubstabelle an (idempotent, nur additiv). Läuft innerhalb der Transaktion von <see cref="EnsureSchema"/>.</summary>
    private static void EnsureCalendarSchema(SQLiteCommand cmd)
    {
        cmd.CommandText = @"
        CREATE TABLE IF NOT EXISTS vacation_periods(
            id    INTEGER PRIMARY KEY AUTOINCREMENT,
            von   TEXT NOT NULL,   -- yyyy-MM-dd, einschließlich
            bis   TEXT NOT NULL,   -- yyyy-MM-dd, einschließlich
            notiz TEXT NULL
        );";
        cmd.ExecuteNonQuery();

        // Abhaken in der SAP-Verrechnung: je Tag und Kostenträger die Minuten, die als eingetragen markiert wurden.
        cmd.CommandText = @"
        CREATE TABLE IF NOT EXISTS sap_booked(
            datum   TEXT    NOT NULL,   -- yyyy-MM-dd
            ktr     TEXT    NOT NULL,   -- Kostenträger-Zeile wie angezeigt
            extern  INTEGER NOT NULL,
            minuten INTEGER NOT NULL,   -- zum Zeitpunkt des Abhakens; weicht die Berechnung später ab, gilt die Zeile als offen
            PRIMARY KEY (datum, ktr, extern)
        );";
        cmd.ExecuteNonQuery();
    }

    /// <summary>Als im SAP eingetragen markierte Zeilen eines Zeitraums: (Datum, Kostenträger, extern) → Minuten.</summary>
    internal Dictionary<Tuple<DateTime, string, bool>, int> GetSapBooked(DateTime from, DateTime to)
    {
        var map = new Dictionary<Tuple<DateTime, string, bool>, int>();
        using (var cmd = _conn.CreateCommand())
        {
            cmd.CommandText = "SELECT datum, ktr, extern, minuten FROM sap_booked WHERE datum >= @a AND datum <= @b;";
            cmd.Parameters.AddWithValue("@a", from.Date.ToString(DateFormat, CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("@b", to.Date.ToString(DateFormat, CultureInfo.InvariantCulture));
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    DateTime d;
                    if (!DateTime.TryParseExact(r.GetString(0), DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) continue;
                    map[Tuple.Create(d, r.GetString(1), r.GetInt64(2) != 0)] = (int)r.GetInt64(3);
                }
            }
        }
        return map;
    }

    /// <summary>Markiert eine Zeile als eingetragen (<paramref name="minutes"/> ≥ 0) oder hebt die Markierung auf (negativ).</summary>
    internal void SetSapBooked(DateTime date, string ktr, bool external, int minutes)
    {
        using (var cmd = _conn.CreateCommand())
        {
            cmd.CommandText = minutes < 0
                ? "DELETE FROM sap_booked WHERE datum = @d AND ktr = @k AND extern = @e;"
                : @"INSERT INTO sap_booked (datum, ktr, extern, minuten) VALUES (@d, @k, @e, @m)
                    ON CONFLICT(datum, ktr, extern) DO UPDATE SET minuten = excluded.minuten;";
            cmd.Parameters.AddWithValue("@d", date.Date.ToString(DateFormat, CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("@k", ktr ?? string.Empty);
            cmd.Parameters.AddWithValue("@e", external ? 1 : 0);
            if (minutes >= 0) cmd.Parameters.AddWithValue("@m", minutes);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Kürzel des eingestellten Bundeslands; leer = nur bundesweite Feiertage.</summary>
    internal string GetFederalState()
    {
        using (var cmd = _conn.CreateCommand())
        {
            cmd.CommandText = "SELECT value FROM app_settings WHERE key = @k;";
            cmd.Parameters.AddWithValue("@k", StateKey);
            var o = cmd.ExecuteScalar();
            return o == null || o == DBNull.Value ? string.Empty : GermanHolidays.NormalizeState(Convert.ToString(o, CultureInfo.InvariantCulture));
        }
    }

    internal void SetFederalState(string code)
    {
        using (var cmd = _conn.CreateCommand())
        {
            cmd.CommandText =
            @"INSERT INTO app_settings (key, value) VALUES (@k, @v)
              ON CONFLICT(key) DO UPDATE SET value = excluded.value;";
            cmd.Parameters.AddWithValue("@k", StateKey);
            cmd.Parameters.AddWithValue("@v", GermanHolidays.NormalizeState(code));
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Höchste Arbeitszeit pro Woche in Stunden (1 bis <see cref="HoursPerWeek"/>).</summary>
    internal int GetMaxWeekHours()
    {
        using (var cmd = _conn.CreateCommand())
        {
            cmd.CommandText = "SELECT value FROM app_settings WHERE key = @k;";
            cmd.Parameters.AddWithValue("@k", MaxWeekHoursKey);
            var text = Convert.ToString(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var hours)
                ? ClampWeekHours(hours)
                : SapBookingCalculator.DefaultMaxWeekHours;
        }
    }

    internal void SetMaxWeekHours(int hours)
    {
        using (var cmd = _conn.CreateCommand())
        {
            cmd.CommandText =
            @"INSERT INTO app_settings (key, value) VALUES (@k, @v)
              ON CONFLICT(key) DO UPDATE SET value = excluded.value;";
            cmd.Parameters.AddWithValue("@k", MaxWeekHoursKey);
            cmd.Parameters.AddWithValue("@v", ClampWeekHours(hours).ToString(CultureInfo.InvariantCulture));
            cmd.ExecuteNonQuery();
        }
    }

    internal static int ClampWeekHours(int hours)
    {
        return Math.Max(1, Math.Min(HoursPerWeek, hours));
    }

    /// <summary>Alle Urlaubszeiträume, nach Beginn sortiert.</summary>
    internal List<VacationPeriod> GetVacations()
    {
        var list = new List<VacationPeriod>();
        using (var cmd = _conn.CreateCommand())
        {
            cmd.CommandText = "SELECT id, von, bis, notiz FROM vacation_periods ORDER BY von, bis, id;";
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    DateTime from, to;
                    if (!DateTime.TryParseExact(r.GetString(1), DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out from)) continue;
                    if (!DateTime.TryParseExact(r.GetString(2), DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out to)) continue;
                    list.Add(new VacationPeriod { Id = r.GetInt64(0), From = from, To = to, Note = r.IsDBNull(3) ? null : r.GetString(3) });
                }
            }
        }
        return list;
    }

    /// <summary>Trägt Urlaub ein. Von und bis werden bei verkehrter Reihenfolge getauscht; eine leere Notiz wird nicht gespeichert.</summary>
    internal long AddVacation(DateTime from, DateTime to, string note)
    {
        if (to < from) { var t = from; from = to; to = t; }
        using (var cmd = _conn.CreateCommand())
        {
            cmd.CommandText = "INSERT INTO vacation_periods (von, bis, notiz) VALUES (@v, @b, @n); SELECT last_insert_rowid();";
            cmd.Parameters.AddWithValue("@v", from.Date.ToString(DateFormat, CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("@b", to.Date.ToString(DateFormat, CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("@n", string.IsNullOrWhiteSpace(note) ? (object)DBNull.Value : note.Trim());
            return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
    }

    internal void DeleteVacation(long id)
    {
        using (var cmd = _conn.CreateCommand())
        {
            cmd.CommandText = "DELETE FROM vacation_periods WHERE id = @i;";
            cmd.Parameters.AddWithValue("@i", id);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Arbeitskalender mit dem eingestellten Bundesland und dem eingetragenen Urlaub.</summary>
    internal WorkCalendar GetWorkCalendar()
    {
        return new WorkCalendar(GetFederalState(), GetVacations());
    }
}
