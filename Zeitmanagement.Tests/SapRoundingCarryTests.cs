// Target: .NET Framework + C# 7.3
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Zeitmanagement.Helpers;

namespace Zeitmanagement.Tests
{
    /// <summary>
    /// Aufrundung darf nicht mehr gebucht werden als man anwesend war: Aufrundung hinter der realen Arbeitszeit, die im SAP
    /// gebucht werden müsste, wandert auf den nächsten freien Arbeitstag (wie der Tagesgrenzen-Übertrag).
    /// </summary>
    public class SapRoundingCarryTests
    {
        // 2026-11-09 ist ein Montag
        private static readonly DateTime Mon = new DateTime(2026, 11, 9);
        private static readonly DateTime Tue = Mon.AddDays(1);
        private static readonly DateTime Wed = Mon.AddDays(2);
        private static readonly DateTime Fri = Mon.AddDays(-3);

        private static int M(int h, int m) { return h * 60 + m; }

        private static SapBookingInput In(DateTime date, string project, bool external, int startMin, int endMin, int rounding = 0)
        {
            return new SapBookingInput { Date = date, Project = project, IsExternal = external, StartMin = startMin, EndMin = endMin, RoundingMinutes = rounding };
        }

        /// <summary>8 h extern 08:00-16:00, danach 1 min internes Projekt mit Rundung 15 (14 min Aufrundung hinter der Anwesenheit).</summary>
        private static List<SapBookingInput> EightHoursPlusOneMinute(DateTime day)
        {
            return new List<SapBookingInput>
            {
                In(day, "Ext", true, M(8, 0), M(16, 0)),
                In(day, "Intern", false, M(16, 0), M(16, 1), 15)
            };
        }

        private static SapDayResult On(SapMonthResult r, DateTime date)
        {
            return r.Days.Single(d => d.Date == date);
        }

        // ---------- (a) Aufrundung hinter der letzten Buchung wandert auf den nächsten Arbeitstag ----------

        [Fact]
        public void Rounding_behind_last_booking_is_not_booked_on_the_day_but_carried_to_next_workday()
        {
            var r = SapBookingCalculator.Calculate(EightHoursPlusOneMinute(Mon));

            Assert.Equal(2, r.Days.Count);

            var d1 = r.Days[0];
            Assert.Equal(Mon, d1.Date);
            Assert.Equal(480, d1.ExternalMin);
            Assert.Equal(1, d1.InternalBookedMin);              // nur die reale Minute
            Assert.Equal(481, d1.SapTotalMin);
            Assert.Equal(M(8, 0), d1.FirstStartMin);
            Assert.Equal(M(16, 1), d1.LastEndMin);
            Assert.Equal(M(16, 1), d1.DisplayEndMin);           // Aufrundung ist abgeschnitten
            Assert.Equal(481, d1.SpanMin);
            Assert.True(d1.SapTotalMin <= d1.SpanMin);          // nicht mehr gebucht als anwesend
            Assert.Equal(14, d1.RoundingCarriedOutMin);
            Assert.Equal(0, d1.RoundedUpMin);                   // nichts mehr als Aufrundung am Tag
            Assert.Equal(0, d1.CarriedOutMin);                  // kein Tagesgrenzen-Übertrag
            Assert.Equal(0, d1.RoundingCarriedInMin);
            Assert.True(d1.IsAdjusted);

            var d2 = r.Days[1];
            Assert.Equal(Tue, d2.Date);
            Assert.Equal(14, d2.CarriedInMin);
            Assert.Equal(14, d2.RoundingCarriedInMin);
            Assert.Equal(new[] { Mon }, d2.CarriedInFrom.ToArray());
            Assert.Equal(14, d2.SapTotalMin);
            Assert.Equal(14, d2.InternalBookedMin);
            Assert.Equal(0, d2.RoundingCarriedOutMin);
            Assert.False(d2.HasOwnBookings);

            var seg = Assert.Single(d2.Segments);
            Assert.Equal("Intern", seg.Project);
            Assert.True(seg.IsCarried);
            Assert.True(seg.CarriedIsRounding);
            Assert.Equal(Mon, seg.CarriedFrom);
            Assert.Equal(SapSegmentKind.InternalBooked, seg.Kind);
            Assert.Equal(14, seg.EndMin - seg.StartMin);

            Assert.Equal(14, r.RoundingCarriedOutMin);
            Assert.Equal(480 + 15, r.GrossMin);                 // 8 h + 1 min aufgerundet auf 15: nichts geht verloren
            Assert.Equal(480 + 15, r.SapTotalMin);
        }

        [Fact]
        public void Day_limit_carry_is_not_marked_as_rounding_carry()
        {
            // Gegenprobe: Zeit über der 10-h-Grenze ist normaler Übertrag (CarriedIsRounding false)
            var r = SapBookingCalculator.Calculate(new[] { In(Mon, "Ext", true, M(8, 0), M(19, 0)) });

            Assert.Equal(0, r.RoundingCarriedOutMin);
            Assert.Equal(0, r.Days[1].RoundingCarriedInMin);
            Assert.Equal(60, r.Days[1].CarriedInMin);
            Assert.All(r.Days[1].Segments, s => Assert.False(s.CarriedIsRounding));
        }

        [Fact]
        public void Rounding_in_a_gap_before_a_later_booking_is_cut_at_the_real_end()
        {
            // intern 09:00-09:10 @15 (auf 09:15), extern 09:12-09:30: 09:10-09:12 liegt in der Lücke -> abgeschnitten,
            // die gesamte Aufrundung (5 min, auch der unter extern liegende Teil) geht auf den Folgetag
            var r = SapBookingCalculator.Calculate(new[]
            {
                In(Mon, "Int", false, M(9, 0), M(9, 10), 15),
                In(Mon, "Ext", true, M(9, 12), M(9, 30))
            });

            Assert.Equal(2, r.Days.Count);
            var d1 = r.Days[0];
            Assert.Equal(5, d1.RoundingCarriedOutMin);
            Assert.Equal(10, d1.InternalBookedMin);
            Assert.Equal(18, d1.ExternalMin);
            Assert.Equal(0, d1.CoveredByExternalMin);
            Assert.Equal(0, d1.RoundedUpMin);

            var d2 = r.Days[1];
            Assert.Equal(Tue, d2.Date);
            Assert.Equal(5, d2.RoundingCarriedInMin);
            Assert.Equal(5, d2.InternalBookedMin);
            Assert.Equal(M(9, 0), d2.FirstStartMin);           // Tagesbeginn des Quelltags
        }

        // ---------- (b) gedeckte Aufrundung bleibt am Tag ----------

        [Fact]
        public void Rounding_covered_by_external_time_stays_on_the_day()
        {
            // extern 09:00-10:00, intern 09:30-09:31 @15 (auf 09:45): die Aufrundung läuft parallel zur externen Zeit
            var r = SapBookingCalculator.Calculate(new[]
            {
                In(Mon, "Ext", true, M(9, 0), M(10, 0)),
                In(Mon, "Int", false, M(9, 30), M(9, 31), 15)
            });

            var d = Assert.Single(r.Days);
            Assert.Equal(0, d.RoundingCarriedOutMin);
            Assert.Equal(14, d.RoundedUpMin);
            Assert.Equal(15, d.CoveredByExternalMin);
            Assert.Equal(0, d.InternalBookedMin);
            Assert.Equal(60, d.SapTotalMin);
            Assert.False(d.IsAdjusted);
            Assert.Contains(d.Segments, s => s.Project == "Int" && s.IsRounding && s.Kind == SapSegmentKind.InternalCoveredByExternal);
        }

        [Fact]
        public void Rounding_running_into_a_real_booking_of_another_project_stays_on_the_day()
        {
            // Int 09:00-09:10 @15 (auf 09:15), anderes internes Projekt 09:10-09:30: die Aufrundung liegt in realer Zeit
            var r = SapBookingCalculator.Calculate(new[]
            {
                In(Mon, "Int", false, M(9, 0), M(9, 10), 15),
                In(Mon, "Other", false, M(9, 10), M(9, 30))
            });

            var d = Assert.Single(r.Days);
            Assert.Equal(0, d.RoundingCarriedOutMin);
            Assert.Equal(5, d.RoundedUpMin);
            Assert.Equal(5, d.DiscardedMin);        // Other läuft 5 min parallel zur Aufrundung, Int hat weniger Tagesstunden
            Assert.Equal(30, d.InternalBookedMin);
        }

        // ---------- (c) Überschuss-Speicher ----------

        [Fact]
        public void Rounding_covered_by_surplus_stays_on_the_day()
        {
            // Freitag: zwei parallele externe Buchungen -> 60 min Überschuss. Montag: 1 min intern @15 -> 15 min, alle gedeckt
            var r = SapBookingCalculator.Calculate(new[]
            {
                In(Fri, "ExtA", true, M(9, 0), M(10, 0)),
                In(Fri, "ExtB", true, M(9, 0), M(10, 0)),
                In(Mon, "Int", false, M(9, 0), M(9, 1), 15)
            });

            Assert.Equal(2, r.Days.Count);
            var d = On(r, Mon);
            Assert.Equal(0, d.RoundingCarriedOutMin);
            Assert.Equal(14, d.RoundedUpMin);
            Assert.Equal(15, d.CoveredBySurplusMin);
            Assert.Equal(0, d.InternalBookedMin);
            Assert.Equal(0, d.SapTotalMin);
            Assert.Equal(45, r.LeftoverMin);
        }

        [Fact]
        public void Rounding_only_partly_covered_by_surplus_carries_the_booked_rest()
        {
            // Überschuss nur 5 min: Montag deckt 09:00-09:05 (1 min real + 4 min Aufrundung); 09:05-09:15 müsste gebucht werden
            var r = SapBookingCalculator.Calculate(new[]
            {
                In(Fri, "ExtA", true, M(9, 0), M(9, 5)),
                In(Fri, "ExtB", true, M(9, 0), M(9, 5)),
                In(Mon, "Int", false, M(9, 0), M(9, 1), 15)
            });

            var mon = On(r, Mon);
            Assert.Equal(10, mon.RoundingCarriedOutMin);
            Assert.Equal(4, mon.RoundedUpMin);               // nur die gedeckten 4 min Aufrundung bleiben
            Assert.Equal(5, mon.CoveredBySurplusMin);
            Assert.Equal(0, mon.InternalBookedMin);

            var tue = On(r, Tue);
            Assert.Equal(10, tue.RoundingCarriedInMin);
            Assert.Equal(10, tue.InternalBookedMin);        // Speicher ist leer, der Rest wird gebucht
            Assert.Equal(0, tue.CoveredBySurplusMin);
            Assert.Equal(0, r.LeftoverMin);
        }

        // ---------- (d) Wochenende, Feiertag, Urlaub ----------

        [Fact]
        public void Rounding_carry_skips_the_weekend()
        {
            var r = SapBookingCalculator.Calculate(EightHoursPlusOneMinute(Fri));   // Freitag

            Assert.Equal(2, r.Days.Count);
            Assert.Equal(Fri, r.Days[0].Date);
            Assert.Equal(14, r.Days[0].RoundingCarriedOutMin);

            var d2 = r.Days[1];
            Assert.Equal(Mon, d2.Date);                       // nicht Samstag/Sonntag
            Assert.Equal(DayOfWeek.Monday, d2.Date.DayOfWeek);
            Assert.Equal(14, d2.RoundingCarriedInMin);
            Assert.Equal(new[] { Fri }, d2.CarriedInFrom.ToArray());
            Assert.Equal(14, d2.SapTotalMin);
        }

        [Fact]
        public void Rounding_carry_skips_holidays_and_vacation_but_own_bookings_there_count_normally()
        {
            // Montag und Dienstag gesperrt (Feiertag/Urlaub); am Montag gibt es trotzdem eine eigene Buchung
            Func<DateTime, bool> nonWorking = d => d == Mon || d == Tue;
            var inputs = EightHoursPlusOneMinute(Fri);
            inputs.Add(In(Mon, "Ext", true, M(9, 0), M(10, 0)));

            var r = SapBookingCalculator.Calculate(inputs, null, nonWorking);

            Assert.Equal(new[] { Fri, Mon, Wed }, r.Days.Select(d => d.Date).ToArray());
            var mon = On(r, Mon);
            Assert.Equal(60, mon.SapTotalMin);
            Assert.Equal(0, mon.CarriedInMin);
            Assert.True(mon.HasOwnBookings);

            var wed = On(r, Wed);
            Assert.Equal(14, wed.RoundingCarriedInMin);
            Assert.Equal(14, wed.SapTotalMin);
            Assert.Equal(new[] { Fri }, wed.CarriedInFrom.ToArray());
            Assert.False(wed.HasOwnBookings);
        }

        // ---------- (e) Splitting an der 10-h-Grenze ----------

        [Fact]
        public void Rounding_carry_is_split_when_next_day_has_only_eight_minutes_left()
        {
            // Montag: 8 h extern + 40 min intern @60 -> 20 min Aufrundung hinter der Anwesenheit.
            // Dienstag: 592 min eigene Zeit (09:52 h) -> nur 8 min Platz bis zur 10-h-Grenze, 12 min gehen auf Mittwoch.
            var r = SapBookingCalculator.Calculate(new[]
            {
                In(Mon, "Ext", true, M(8, 0), M(16, 0)),
                In(Mon, "Intern", false, M(16, 0), M(16, 40), 60),
                In(Tue, "Ext", true, M(8, 0), M(17, 52))
            });

            Assert.Equal(new[] { Mon, Tue, Wed }, r.Days.Select(d => d.Date).ToArray());

            var mon = r.Days[0];
            Assert.Equal(20, mon.RoundingCarriedOutMin);
            Assert.Equal(520, mon.SapTotalMin);

            var tue = r.Days[1];
            Assert.Equal(8, tue.RoundingCarriedInMin);
            Assert.Equal(8, tue.CarriedInMin);
            Assert.Equal(12, tue.CarriedOutMin);              // Rest über der Tagesgrenze
            Assert.Equal(0, tue.RoundingCarriedOutMin);
            Assert.Equal(592, tue.ExternalMin);
            Assert.Equal(8, tue.InternalBookedMin);
            Assert.Equal(600, tue.SapTotalMin);                // exakt die 10-h-Grenze
            Assert.Equal(45, tue.AddedBreakMin);

            var wed = r.Days[2];
            Assert.Equal(12, wed.RoundingCarriedInMin);        // bleibt als Aufrundung gekennzeichnet
            Assert.Equal(12, wed.CarriedInMin);
            Assert.Equal(new[] { Mon }, wed.CarriedInFrom.ToArray());
            Assert.Equal(12, wed.SapTotalMin);
            Assert.All(wed.Segments, s => Assert.True(s.IsCarried && s.CarriedIsRounding));

            Assert.Equal(480 + 60 + 592, r.GrossMin);
            Assert.Equal(480 + 60 + 592, r.SapTotalMin);
        }

        // ---------- (f) Folgetag ist schon voll ----------

        [Fact]
        public void Rounding_carry_is_pushed_completely_when_next_day_is_already_ten_hours()
        {
            var inputs = EightHoursPlusOneMinute(Mon);
            inputs.Add(In(Tue, "Ext", true, M(8, 0), M(18, 0)));   // 10 h

            var r = SapBookingCalculator.Calculate(inputs);

            Assert.Equal(new[] { Mon, Tue, Wed }, r.Days.Select(d => d.Date).ToArray());
            Assert.Equal(14, r.Days[0].RoundingCarriedOutMin);

            var tue = r.Days[1];
            Assert.Equal(0, tue.CarriedInMin);
            Assert.Equal(0, tue.RoundingCarriedInMin);
            Assert.Equal(14, tue.CarriedOutMin);
            Assert.Equal(600, tue.SapTotalMin);

            var wed = r.Days[2];
            Assert.Equal(14, wed.CarriedInMin);
            Assert.Equal(14, wed.RoundingCarriedInMin);
            Assert.Equal(14, wed.SapTotalMin);
            Assert.Equal(new[] { Mon }, wed.CarriedInFrom.ToArray());
            Assert.Equal(480 + 15 + 600, r.GrossMin);
        }

        // ---------- (g) Monatsgrenzen ----------

        [Fact]
        public void Rounding_carry_beyond_month_end_is_reported_but_not_booked()
        {
            var lastDay = new DateTime(2026, 11, 30);          // Montag, letzter Tag des Monats
            var r = SapBookingCalculator.Calculate(EightHoursPlusOneMinute(lastDay), new DateTime(2026, 11, 1));

            var d = Assert.Single(r.Days);
            Assert.Equal(14, d.RoundingCarriedOutMin);
            Assert.Equal(14, r.RoundingCarriedOutMin);
            Assert.Equal(481, d.SapTotalMin);
            Assert.Equal(481, r.SapTotalMin);                  // die 14 min fallen in den nächsten Monat
            Assert.Equal(481, r.GrossMin);
        }

        [Fact]
        public void Rounding_carry_from_previous_month_is_booked_in_the_new_month()
        {
            var lastOfOctober = new DateTime(2026, 10, 30);    // Freitag
            var r = SapBookingCalculator.Calculate(EightHoursPlusOneMinute(lastOfOctober), new DateTime(2026, 11, 1));

            var d = Assert.Single(r.Days);                     // Oktober-Tag selbst wird nicht ausgegeben
            Assert.Equal(new DateTime(2026, 11, 2), d.Date);   // erster Arbeitstag: Montag
            Assert.Equal(14, d.RoundingCarriedInMin);
            Assert.Equal(14, d.CarriedInMin);
            Assert.Equal(new[] { lastOfOctober }, d.CarriedInFrom.ToArray());
            Assert.Equal(14, d.SapTotalMin);
            Assert.False(d.HasOwnBookings);
            Assert.Equal(14, r.SapTotalMin);
            Assert.Equal(0, r.RoundingCarriedOutMin);
        }

        // ---------- (h) Own*-Felder ----------

        [Fact]
        public void Own_fields_show_booked_times_while_first_last_show_adjusted_times()
        {
            // Montag 08:00-19:00 (11 h): 60 min über der Grenze -> Dienstag. Dienstag 08:00-15:00 + 60 min Übertrag,
            // dafür wird 30 min Pause ergänzt (07:00 h Arbeit -> 08:00 h netto, >6,5 h).
            var r = SapBookingCalculator.Calculate(new[]
            {
                In(Mon, "Ext", true, M(8, 0), M(19, 0)),
                In(Tue, "Ext", true, M(8, 0), M(15, 0))
            });

            var mon = On(r, Mon);
            Assert.True(mon.HasOwnBookings);
            Assert.Equal(M(8, 0), mon.OwnStartMin);
            Assert.Equal(M(19, 0), mon.OwnEndMin);              // wie gebucht
            Assert.Equal(660, mon.OwnSpanMin);
            Assert.Equal(M(8, 0), mon.FirstStartMin);
            Assert.Equal(M(18, 45), mon.LastEndMin);            // 10 h + 45 min ergänzte Pause
            Assert.Equal(645, mon.SpanMin);

            var tue = On(r, Tue);
            Assert.True(tue.HasOwnBookings);
            Assert.Equal(M(8, 0), tue.OwnStartMin);
            Assert.Equal(M(15, 0), tue.OwnEndMin);
            Assert.Equal(420, tue.OwnSpanMin);
            Assert.Equal(30, tue.AddedBreakMin);
            Assert.Equal(M(8, 0), tue.FirstStartMin);
            Assert.Equal(M(16, 30), tue.LastEndMin);            // 15:00 + 30 min Pause + 60 min Übertrag
            Assert.Equal(510, tue.SpanMin);

            Assert.Equal(660 + 420, r.OwnSpanMin);
            Assert.Equal(645 + 510, r.SpanMin);
        }

        [Fact]
        public void Day_with_only_carried_time_has_no_own_bookings()
        {
            var r = SapBookingCalculator.Calculate(new[] { In(Mon, "Ext", true, M(8, 0), M(20, 0)) });

            var tue = On(r, Tue);
            Assert.False(tue.HasOwnBookings);
            Assert.Equal(0, tue.OwnSpanMin);
            Assert.Equal(120, tue.CarriedInMin);
            Assert.Equal(M(8, 0), tue.FirstStartMin);
            Assert.Equal(M(10, 0), tue.LastEndMin);
            Assert.Equal(120, tue.SpanMin);
            Assert.Equal(720, r.OwnSpanMin);                    // nur der Montag zählt als gebuchte Arbeitszeit
        }

        [Fact]
        public void Own_fields_ignore_rounding_that_was_carried_out_and_carried_in_day_has_none()
        {
            var r = SapBookingCalculator.Calculate(EightHoursPlusOneMinute(Mon));

            var mon = r.Days[0];
            Assert.Equal(M(8, 0), mon.OwnStartMin);
            Assert.Equal(M(16, 1), mon.OwnEndMin);              // ohne Rundung
            Assert.Equal(481, mon.OwnSpanMin);

            var tue = r.Days[1];
            Assert.False(tue.HasOwnBookings);
            Assert.Equal(0, tue.OwnSpanMin);
            Assert.Equal(481, r.OwnSpanMin);
        }

        // ---------- (i) Invariante ----------

        [Fact]
        public void Gross_minutes_are_preserved_across_all_days()
        {
            // Mehrere Tage mit Rundung, Tagesgrenze und Wochenende (kein Monat angegeben: nichts wird abgeschnitten)
            var inputs = new List<SapBookingInput>();
            inputs.AddRange(EightHoursPlusOneMinute(Mon));                                       // 480 + 15
            inputs.Add(In(Tue, "Ext", true, M(8, 0), M(17, 52)));                                // 592
            inputs.Add(In(Tue, "Intern", false, M(17, 52), M(17, 55), 15));                      // 15 (3 + 12)
            inputs.Add(In(Wed, "Ext", true, M(9, 0), M(10, 0)));                                 // 60
            inputs.Add(In(Wed, "Intern", false, M(10, 0), M(10, 5), 60));                        // 60 (5 + 55)
            inputs.AddRange(EightHoursPlusOneMinute(Fri.AddDays(7)));                            // Freitag 13.11.: 480 + 15
            int raw = 495 + 592 + 15 + 60 + 60 + 495;

            var r = SapBookingCalculator.Calculate(inputs);

            Assert.Equal(raw, r.GrossMin);
            Assert.Equal(raw, r.SapTotalMin);                  // kein Überschuss, nichts parallel: alles wird gebucht
            Assert.All(r.Days, d => Assert.NotEqual(DayOfWeek.Saturday, d.Date.DayOfWeek));
            Assert.All(r.Days, d => Assert.NotEqual(DayOfWeek.Sunday, d.Date.DayOfWeek));
            Assert.All(r.Days, d => Assert.True(d.SapTotalMin <= SapBookingCalculator.MaxDayMinutes));
            Assert.Equal(r.RoundingCarriedOutMin, r.Days.Sum(d => d.RoundingCarriedInMin));    // alles, was ausgelagert wurde, kommt an
        }
    }
}
