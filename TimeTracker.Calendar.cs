// Target: .NET Framework + C# 7.3
using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Globalization;
using Zeitmanagement.Helpers;

// Arbeitskalender: Bundesland für die gesetzlichen Feiertage und eingetragener Urlaub. Beides liegt in derselben Datenbank wie die
// Zeiterfassung, damit Sicherungen es mitnehmen. Die Zeiterfassungstabellen bleiben unberührt; Urlaub ändert keine Buchungen,
// er verhindert nur, dass die SAP-Verrechnung Arbeitszeit auf diese Tage überträgt.
public sealed partial class TimeTracker
{
    private const string StateKey = "bundesland";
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
