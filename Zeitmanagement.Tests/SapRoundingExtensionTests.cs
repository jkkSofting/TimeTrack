// Target: .NET Framework + C# 7.3
using System;
using System.Linq;
using Xunit;
using Zeitmanagement.Helpers;

namespace Zeitmanagement.Tests
{
    /// <summary>
    /// Aufrundung verlängert den Tag: im SAP zu buchende aufgerundete Zeit hinter bzw. zwischen der realen Arbeitszeit
    /// (RoundingExtendedMin, SapEndMin, SapSpanMin), Pausenergänzung, 10-h-Grenze mit Übertrag und Brutto-Invariante.
    /// Nachgerechnet wird mit den Schwellen des Rechners: Pause 30 min ab mehr als 360 min Arbeit, 45 min ab mehr als 540 min.
    /// </summary>
    public class SapRoundingExtensionTests
    {
        private static readonly DateTime Mon = new DateTime(2026, 11, 9);

        private static int M(int h, int m) { return h * 60 + m; }

        private static SapBookingInput In(string project, bool external, int sh, int sm, int eh, int em, int rounding = 0, DateTime? date = null)
        {
            return new SapBookingInput
            {
                Date = date ?? Mon,
                Project = project,
                IsExternal = external,
                StartMin = M(sh, sm),
                EndMin = M(eh, em),
                RoundingMinutes = rounding
            };
        }

        // ---------- (1) Aufrundung hinter der letzten Buchung ----------

        [Fact]
        public void Rounding_after_last_booking_extends_the_day_and_a_missing_break_is_added()
        {
            // extern 08:00-16:00 (480), intern 16:00-16:01 -> 16:15 (15): Arbeit 495 min > 360, keine Lücke -> 30 min Pause
            var r = SapBookingCalculator.Calculate(new[]
            {
                In("A", true, 8, 0, 16, 0),
                In("B", false, 16, 0, 16, 1, 15)
            });
            var d = r.Days.Single();
            Assert.Equal(14, d.RoundingExtendedMin);
            Assert.True(d.IsAdjusted);
            Assert.Equal(30, d.RequiredBreakMin);
            Assert.Equal(0, d.TakenBreakMin);
            Assert.Equal(30, d.AddedBreakMin);
            Assert.Equal(M(16, 15), d.AddedBreakStartMin);
            Assert.Equal(M(16, 45), d.SapEndMin);       // 16:15 + 30 min Pause
            Assert.Equal(M(8, 45), d.SapSpanMin);
            Assert.Equal(M(8, 0), d.FirstStartMin);
            Assert.True(d.HasOwnBookings);
            Assert.Equal(M(8, 0), d.OwnStartMin);
            Assert.Equal(M(16, 1), d.OwnEndMin);        // real, ohne Aufrundung
            Assert.Equal(M(8, 1), d.OwnSpanMin);
            Assert.Equal(480, d.ExternalMin);
            Assert.Equal(15, d.InternalBookedMin);
            Assert.Equal(495, d.SapTotalMin);
            Assert.Equal(0, d.CarriedOutMin);
        }

        [Fact]
        public void Rounding_after_last_booking_with_break_already_taken_ends_exactly_at_rounded_end()
        {
            // 08:00-12:00, 30 min Pause, 12:30-16:00 extern, intern 16:00-16:01 -> 16:15: Pause war schon da
            var r = SapBookingCalculator.Calculate(new[]
            {
                In("A", true, 8, 0, 12, 0),
                In("A", true, 12, 30, 16, 0),
                In("B", false, 16, 0, 16, 1, 15)
            });
            Assert.Single(r.Days);            // nichts auf den Folgetag
            var d = r.Days[0];
            Assert.Equal(14, d.RoundingExtendedMin);
            Assert.Equal(0, d.AddedBreakMin);
            Assert.Equal(30, d.TakenBreakMin);
            Assert.Equal(30, d.RequiredBreakMin);
            Assert.Equal(M(16, 1), d.LastEndMin);       // real
            Assert.Equal(M(8, 1), d.SpanMin);
            Assert.Equal(M(16, 15), d.SapEndMin);
            Assert.Equal(M(8, 15), d.SapSpanMin);
            Assert.Equal(M(16, 1), d.OwnEndMin);
            Assert.Equal(M(8, 1), d.OwnSpanMin);
            Assert.Equal(240 + 210, d.ExternalMin);
            Assert.Equal(15, d.InternalBookedMin);
            Assert.Equal(465, d.SapTotalMin);
            Assert.Equal(465, d.GrossMin);              // 450 + 1 real + 14 Aufrundung
            Assert.Equal(14, d.RoundedUpMin);
        }

        // ---------- (2) Aufrundung in einer Lücke ----------

        [Fact]
        public void Rounding_into_a_gap_counts_its_length_but_does_not_move_the_day_end()
        {
            // A 08:00-10:00, B intern 10:00-10:20 -> 10:30 (10 min in der Lücke), A 11:00-13:00
            var r = SapBookingCalculator.Calculate(new[]
            {
                In("A", true, 8, 0, 10, 0),
                In("B", false, 10, 0, 10, 20, 15),
                In("A", true, 11, 0, 13, 0)
            });
            var d = r.Days.Single();
            Assert.Equal(10, d.RoundingExtendedMin);
            Assert.True(d.IsAdjusted);
            Assert.Equal(0, d.RequiredBreakMin);        // 270 min Arbeit
            Assert.Equal(30, d.TakenBreakMin);          // Lücke 10:30-11:00
            Assert.Equal(0, d.AddedBreakMin);
            Assert.Equal(M(13, 0), d.LastEndMin);
            Assert.Equal(M(13, 0), d.SapEndMin);        // die Lücke schluckt die Aufrundung
            Assert.Equal(M(5, 0), d.SapSpanMin);
            Assert.Equal(270, d.SapTotalMin);           // 240 extern + 30 intern
            Assert.Equal(M(13, 0), d.OwnEndMin);
        }

        [Fact]
        public void Rounding_into_a_gap_that_shortens_the_break_below_the_requirement_adds_the_missing_minutes()
        {
            // A 08:00-12:00, B 12:00-12:10 -> 12:15, A 12:40-16:40: reale Lücke 30, nach Aufrundung nur 25
            // Arbeit 255 + 240 = 495 > 360 -> 30 min nötig, 5 min fehlen
            var r = SapBookingCalculator.Calculate(new[]
            {
                In("A", true, 8, 0, 12, 0),
                In("B", false, 12, 0, 12, 10, 15),
                In("A", true, 12, 40, 16, 40)
            });
            var d = r.Days.Single();
            Assert.Equal(5, d.RoundingExtendedMin);
            Assert.Equal(30, d.RequiredBreakMin);
            Assert.Equal(25, d.TakenBreakMin);
            Assert.Equal(5, d.AddedBreakMin);
            Assert.Equal(M(16, 40), d.AddedBreakStartMin);
            Assert.Equal(M(16, 45), d.SapEndMin);
            Assert.Equal(M(8, 45), d.SapSpanMin);
        }

        // ---------- (3) Gedeckte Aufrundung verlängert nicht ----------

        [Fact]
        public void Rounding_inside_external_time_does_not_extend_the_day()
        {
            // B intern 11:00-11:50 -> 12:00, parallel zu A extern 08:00-12:00
            var r = SapBookingCalculator.Calculate(new[]
            {
                In("A", true, 8, 0, 12, 0),
                In("B", false, 11, 0, 11, 50, 15)
            });
            var d = r.Days.Single();
            Assert.Equal(0, d.RoundingExtendedMin);
            Assert.False(d.IsAdjusted);
            Assert.Equal(M(12, 0), d.LastEndMin);
            Assert.Equal(d.LastEndMin, d.SapEndMin);
            Assert.Equal(d.SpanMin, d.SapSpanMin);
        }

        [Fact]
        public void Rounding_covered_by_external_time_behind_the_real_end_counts_only_the_booked_external_rounding()
        {
            // A extern 08:00-12:10 -> 12:15 (5 min extern gebucht), B intern 11:00-12:10 -> 12:15 (gedeckt)
            var r = SapBookingCalculator.Calculate(new[]
            {
                In("A", true, 8, 0, 12, 10, 15),
                In("B", false, 11, 0, 12, 10, 15)
            });
            var d = r.Days.Single();
            Assert.Equal(5, d.RoundingExtendedMin);     // nicht 10
            Assert.Equal(M(12, 15), d.SapEndMin);
            Assert.Equal(0, d.InternalBookedMin);
            Assert.Equal(255, d.ExternalMin);
        }

        [Fact]
        public void Rounding_covered_by_surplus_does_not_extend_the_day_by_rounding()
        {
            // A und B extern parallel 08:00-10:00 -> 120 min Überschuss; C intern 10:00-10:50 -> 11:00 voll gedeckt.
            // C ist ganz gedeckt, es gibt nichts zu runden; der Rest des Überschusses (70 min) wird am selben Tag abgebaut.
            var r = SapBookingCalculator.Calculate(new[]
            {
                In("A", true, 8, 0, 10, 0),
                In("B", true, 8, 0, 10, 0),
                In("C", false, 10, 0, 10, 50, 15)
            });
            var d = r.Days.Single();
            Assert.Equal(0, d.InternalBookedMin);
            Assert.Equal(50, d.CoveredBySurplusMin);
            Assert.Equal(0, d.RoundingExtendedMin);
            Assert.Equal(70, d.SurplusExtendedMin);
            Assert.Equal(M(10, 50), d.LastEndMin);
            Assert.Equal(M(12, 0), d.SapEndMin);        // 10:50 + 70 min abgebauter Überschuss
        }

        [Fact]
        public void Rounding_partly_covered_by_surplus_extends_only_by_the_booked_rest()
        {
            // 45 min Überschuss (A, B extern 08:00-08:45); C intern 09:00-09:50 (Rundung 15):
            // 45 min gedeckt, die übrigen 5 min werden auf 15 aufgerundet
            var r = SapBookingCalculator.Calculate(new[]
            {
                In("A", true, 8, 0, 8, 45),
                In("B", true, 8, 0, 8, 45),
                In("C", false, 9, 0, 9, 50, 15)
            });
            var d = r.Days.Single();
            Assert.Equal(45, d.CoveredBySurplusMin);
            Assert.Equal(15, d.InternalBookedMin);
            Assert.Equal(10, d.RoundingExtendedMin);
            Assert.Equal(M(9, 50), d.LastEndMin);
            Assert.Equal(M(10, 0), d.SapEndMin);
            Assert.Equal(M(2, 0), d.SapSpanMin);
            Assert.Equal(M(1, 50), d.SpanMin);
        }

        [Fact]
        public void Rounding_parallel_to_another_internal_project_is_added_at_the_end()
        {
            // B intern 09:00-09:50 (bleibt gegenüber C mit 90 min), C intern 09:30-11:00: gebucht werden 50 + 70 min,
            // B wird auf 60 aufgerundet. Das sind 10 min mehr als die Anwesenheit
            var r = SapBookingCalculator.Calculate(new[]
            {
                In("B", false, 9, 0, 9, 50, 15),
                In("C", false, 9, 30, 11, 0)
            });
            var d = r.Days.Single();
            Assert.Equal(130, d.InternalBookedMin);
            Assert.Equal(10, d.RoundingExtendedMin);
            Assert.Equal(M(11, 0), d.LastEndMin);
            Assert.Equal(M(11, 10), d.SapEndMin);
        }

        // ---------- (4) Pausenergänzung nur bei Verlängerung ----------

        [Fact]
        public void Rounding_lifting_work_over_the_break_threshold_adds_30_minutes_that_are_part_of_SapEndMin()
        {
            // extern 08:00-13:50 (350) + intern 13:50-14:00 -> 14:05: real 360 (keine Pause), mit Aufrundung 365 > 360
            var r = SapBookingCalculator.Calculate(new[]
            {
                In("A", true, 8, 0, 13, 50),
                In("B", false, 13, 50, 14, 0, 15)
            });
            var d = r.Days.Single();
            Assert.Equal(5, d.RoundingExtendedMin);
            Assert.Equal(30, d.RequiredBreakMin);
            Assert.Equal(0, d.TakenBreakMin);
            Assert.Equal(30, d.AddedBreakMin);
            Assert.Equal(M(14, 5), d.AddedBreakStartMin);
            Assert.Equal(M(14, 35), d.SapEndMin);
            Assert.Equal(M(6, 35), d.SapSpanMin);
            Assert.Equal(365, d.SapTotalMin);
        }

        [Fact]
        public void Without_rounding_an_unadjusted_day_gets_no_break()
        {
            // dieselbe Arbeit ohne Aufrundung: real genau 360 min, und auch ein 8-h-Tag bleibt unverändert
            var a = SapBookingCalculator.Calculate(new[]
            {
                In("A", true, 8, 0, 13, 50),
                In("B", false, 13, 50, 14, 0)
            }).Days.Single();
            Assert.False(a.IsAdjusted);
            Assert.Equal(0, a.AddedBreakMin);
            Assert.Equal(M(14, 0), a.SapEndMin);

            var b = SapBookingCalculator.Calculate(new[] { In("A", true, 8, 0, 16, 0) }).Days.Single();
            Assert.False(b.IsAdjusted);
            Assert.Equal(0, b.AddedBreakMin);
            Assert.Equal(M(16, 0), b.SapEndMin);
            Assert.Equal(b.SpanMin, b.SapSpanMin);
            Assert.Equal(0, b.RoundingExtendedMin);
        }

        [Fact]
        public void Day_without_extending_rounding_keeps_SapEnd_equal_to_LastEnd()
        {
            // Rundung 15 auf exakt 60 min: nichts wird aufgerundet
            var d = SapBookingCalculator.Calculate(new[] { In("A", true, 8, 0, 9, 0, 15) }).Days.Single();
            Assert.Equal(0, d.RoundingExtendedMin);
            Assert.Equal(d.LastEndMin, d.SapEndMin);
        }

        // ---------- (5) 10-h-Grenze mit Aufrundung ----------

        private static SapBookingInput[] Limit(DateTime day)
        {
            // extern 08:00-17:59 (599) + intern 17:59-18:00 (1 min, Rundung 15): aufgerundet wären es 614 min > 600.
            // Die eine Minute von B wandert weiter und wird erst am Zieltag aufgerundet
            return new[]
            {
                In("A", true, 8, 0, 17, 59, 0, day),
                In("B", false, 17, 59, 18, 0, 15, day)
            };
        }

        [Fact]
        public void Rounding_over_the_ten_hour_limit_carries_the_rest_out_and_adds_the_break()
        {
            // ohne späteren Tag mit Buchungen bleibt der Rest unverrechnet; es entsteht kein Tag nur aus aufgerundeter Zeit
            var r = SapBookingCalculator.Calculate(Limit(Mon));
            var d1 = r.Days.Single();
            Assert.Equal(1, d1.CarriedOutMin);
            Assert.Equal(599, d1.ExternalMin);
            Assert.Equal(0, d1.InternalBookedMin);
            Assert.Equal(45, d1.AddedBreakMin);         // 10 h ohne Pause
            Assert.Equal(M(18, 44), d1.SapEndMin);      // 9:59 h Arbeit + 45 min Pause
            Assert.Equal(0, d1.RoundingExtendedMin);
        }

        [Fact]
        public void Carry_from_the_rounding_is_appended_behind_own_bookings_of_the_next_day()
        {
            var inputs = Limit(Mon).Concat(new[] { In("C", true, 8, 0, 12, 0, 0, Mon.AddDays(1)) }).ToArray();
            var d2 = SapBookingCalculator.Calculate(inputs).Days[1];
            Assert.Equal(1, d2.CarriedInMin);
            Assert.True(d2.HasOwnBookings);
            Assert.Equal(M(8, 0), d2.OwnStartMin);
            Assert.Equal(M(12, 0), d2.OwnEndMin);
            Assert.Equal(240, d2.OwnSpanMin);
            Assert.Equal(M(12, 1), d2.LastEndMin);         // die eine echte Minute von B
            Assert.Equal(241, d2.SpanMin);
            Assert.Equal(14, d2.RoundingExtendedMin);
            Assert.Equal(M(12, 15), d2.SapEndMin);
            Assert.Equal(255, d2.SapSpanMin);
            Assert.Equal(255, d2.SapTotalMin);
        }

        [Fact]
        public void Carry_from_the_rounding_pushing_the_next_day_over_six_hours_adds_a_break()
        {
            // Folgetag: 6 h eigene Arbeit + 15 min Übertrag = 375 min > 360 -> 30 min Pause vor dem Übertrag
            var inputs = Limit(Mon).Concat(new[] { In("C", true, 8, 0, 14, 0, 0, Mon.AddDays(1)) }).ToArray();
            var d2 = SapBookingCalculator.Calculate(inputs).Days[1];
            Assert.Equal(30, d2.AddedBreakMin);
            Assert.Equal(M(14, 0), d2.AddedBreakStartMin);
            Assert.Equal(M(14, 45), d2.SapEndMin);      // 14:00 + 30 + 15
            Assert.Equal(M(6, 45), d2.SapSpanMin);
            Assert.Equal(M(6, 0), d2.OwnSpanMin);
        }

        [Fact]
        public void Rounding_overflow_from_friday_goes_to_monday()
        {
            var fri = Mon.AddDays(4);
            var r = SapBookingCalculator.Calculate(Limit(fri).Concat(new[] { In("C", true, 8, 0, 9, 0, 0, Mon.AddDays(7)) }).ToArray());
            Assert.Equal(new[] { fri, Mon.AddDays(7) }, r.Days.Select(d => d.Date).ToArray());
            Assert.Equal(DayOfWeek.Monday, r.Days[1].Date.DayOfWeek);
            Assert.Equal(1, r.Days[1].CarriedInMin);
            Assert.Equal(M(9, 15), r.Days[1].SapEndMin);
        }

        [Fact]
        public void Rounding_overflow_skips_holiday_and_vacation()
        {
            var fri = Mon.AddDays(4);
            // Mo 16. Feiertag, Di 17. Urlaub -> Mi 18.
            Func<DateTime, bool> blocked = d => d == Mon.AddDays(7) || d == Mon.AddDays(8);
            var r = SapBookingCalculator.Calculate(Limit(fri).Concat(new[] { In("C", true, 8, 0, 9, 0, 0, Mon.AddDays(9)) }).ToArray(), null, blocked);
            Assert.Equal(new[] { fri, Mon.AddDays(9) }, r.Days.Select(d => d.Date).ToArray());
            Assert.Equal(1, r.Days[1].CarriedInMin);
            Assert.Equal(M(9, 15), r.Days[1].SapEndMin);
        }

        [Fact]
        public void Rounding_overflow_is_split_over_several_days()
        {
            // extern 00:00-19:59 (1199) + intern 19:59-20:00 (1 min, Rundung 15): 1200 min = 600 + 600.
            // Di und Mi haben je 1 h eigene Zeit: der Dienstag nimmt bis 10 h Arbeit auf (540 min Übertrag), der Rest (60 min)
            // geht auf den Mittwoch, dort wird die Minute von B auf 15 aufgerundet
            var r = SapBookingCalculator.Calculate(new[]
            {
                In("A", true, 0, 0, 19, 59),
                In("B", false, 19, 59, 20, 0, 15),
                In("C", true, 8, 0, 9, 0, 0, Mon.AddDays(1)),
                In("D", true, 8, 0, 9, 0, 0, Mon.AddDays(2))
            });
            Assert.Equal(new[] { Mon, Mon.AddDays(1), Mon.AddDays(2) }, r.Days.Select(d => d.Date).ToArray());
            Assert.Equal(new double[] { 600, 600, 134 }, r.Days.Select(d => d.GrossMin).ToArray());
            Assert.Equal(new double[] { 0, 540, 60 }, r.Days.Select(d => d.CarriedInMin).ToArray());
            Assert.Equal(new double[] { 600, 60, 0 }, r.Days.Select(d => d.CarriedOutMin).ToArray());
            Assert.Equal(M(10, 14), r.Days[2].SapEndMin);
            Assert.Equal(14, r.Days[2].RoundingExtendedMin);
            Assert.Equal(1334, r.GrossMin);             // 1214 + 2 * 60
        }

        // ---------- (6) Brutto-Invariante und Monatsparameter ----------

        [Fact]
        public void Gross_minutes_over_all_days_equal_input_plus_rounding()
        {
            var r = SapBookingCalculator.Calculate(Limit(Mon).Concat(new[]
            {
                In("C", true, 8, 0, 14, 0, 0, Mon.AddDays(1)),        // 360
                In("D", false, 9, 0, 9, 20, 15, Mon.AddDays(2))       // 20 -> 30
            }).ToArray());
            // real: 599 + 1 + 360 + 20 = 980; Aufrundung: 14 + 10 = 24
            Assert.Equal(1004, r.GrossMin);
            Assert.Equal(24, r.RoundedUpMin);
            Assert.Equal(3, r.Days.Count);
            Assert.Equal(new double[] { 599, 375, 30 }, r.Days.Select(d => d.GrossMin).ToArray());
        }

        [Fact]
        public void Month_scope_applies_carry_from_the_previous_month()
        {
            var fri = new DateTime(2026, 10, 30);
            var inputs = Limit(fri).Concat(new[] { In("C", true, 8, 0, 9, 0, 0, new DateTime(2026, 11, 2)) }).ToArray();
            var r = SapBookingCalculator.Calculate(inputs, new DateTime(2026, 11, 1));
            var d = r.Days.Single();
            Assert.Equal(new DateTime(2026, 11, 2), d.Date);
            Assert.Equal(1, d.CarriedInMin);
            Assert.Equal(75, d.GrossMin);
            Assert.Equal(15, d.InternalBookedMin);
            Assert.Equal(M(9, 15), d.SapEndMin);
        }

        [Fact]
        public void Month_scope_drops_rounding_carry_beyond_month_end()
        {
            var last = new DateTime(2026, 11, 30);
            var r = SapBookingCalculator.Calculate(Limit(last), new DateTime(2026, 11, 1));
            var d = r.Days.Single();
            Assert.Equal(1, d.CarriedOutMin);
            Assert.Equal(599, d.GrossMin);              // die eine Minute von B liegt jenseits des Monatsendes
        }

        // ---------- (7) Parallele Aufrundung ----------

        [Fact]
        public void Parallel_bookings_are_rounded_after_the_overlap_is_resolved()
        {
            // A 08:00-10:00; B und C extern 10:00-10:05 / 10:00-10:10: 5 min Überschuss, B und C werden je auf 15 aufgerundet
            var r = SapBookingCalculator.Calculate(new[]
            {
                In("A", true, 8, 0, 10, 0),
                In("B", true, 10, 0, 10, 5, 15),
                In("C", true, 10, 0, 10, 10, 15)
            });
            var d = r.Days.Single();
            Assert.Equal(15, d.RoundingExtendedMin);    // 10 min bei B, 5 min bei C
            Assert.Equal(5, d.SurplusGeneratedMin);     // B und C laufen 5 min parallel
            Assert.Equal(5, d.SurplusExtendedMin);      // am selben Tag abgebaut
            Assert.Equal(M(10, 30), d.SapEndMin);
            Assert.Equal(M(2, 30), d.SapSpanMin);
            Assert.Equal(d.SapTotalMin, d.SapSpanMin);  // im SAP steht nicht mehr, als der Tag lang ist
            Assert.Equal(M(10, 10), d.LastEndMin);
        }

        // ---------- (8) Monats-Aggregate ----------

        [Fact]
        public void Month_aggregates_sum_own_sap_and_rounding_extension()
        {
            // Mo: Limit-Tag (Own 600, Sap 645 inkl. 45 min Pause, Span 645), Di: eigene 240 min + 14 min Übertrag (Own 240, Sap 254)
            var r = SapBookingCalculator.Calculate(Limit(Mon).Concat(new[]
            {
                In("C", true, 8, 0, 12, 0, 0, Mon.AddDays(1))
            }).ToArray(), new DateTime(2026, 11, 1));
            Assert.Equal(2, r.Days.Count);
            Assert.Equal(840, r.OwnSpanMin);
            Assert.Equal(899, r.SapSpanMin);
            Assert.Equal(14, r.RoundingExtendedMin);
            Assert.Equal(885, r.SpanMin);
            Assert.Equal(r.Days.Sum(d => d.SapSpanMin), r.SapSpanMin);
        }
    }
}
