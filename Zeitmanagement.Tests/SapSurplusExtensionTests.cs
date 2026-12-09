// Target: .NET Framework + C# 7.3
using System;
using System.Linq;
using Xunit;
using Zeitmanagement.Helpers;

namespace Zeitmanagement.Tests
{
    /// <summary>
    /// Überschuss wird am selben Tag abgebaut, indem der Tag im SAP verlängert wird (SurplusExtendedMin), solange der Tag
    /// höchstens 10 h Arbeit hat; die nötige Pause wird ergänzt. Außerdem: Buchungen am Wochenende werden nicht dort verrechnet,
    /// sondern wie übertragene Zeit auf dem nächsten Arbeitstag, wo sie dessen Zeiten beeinflussen.
    /// Pause: 30 min ab mehr als 360 min Arbeit, 45 min ab mehr als 540 min.
    /// </summary>
    public class SapSurplusExtensionTests
    {
        private static readonly DateTime Mon = new DateTime(2026, 11, 9);
        private static readonly DateTime Sat = Mon.AddDays(5);
        private static readonly DateTime Sun = Mon.AddDays(6);
        private static readonly DateTime NextMon = Mon.AddDays(7);

        private static int M(int h, int m) { return h * 60 + m; }

        private static SapBookingInput In(string project, bool external, int sh, int sm, int eh, int em, DateTime? date = null, int rounding = 0)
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

        // ---------- (1) Grundfall ----------

        [Fact]
        public void Surplus_without_internal_time_extends_the_day_so_the_booked_time_fits()
        {
            var r = SapBookingCalculator.Calculate(new[]
            {
                In("A", true, 8, 0, 10, 0),
                In("B", true, 8, 0, 10, 0)
            });
            var d = r.Days.Single();
            Assert.Equal(120, d.SurplusGeneratedMin);
            Assert.Equal(120, d.SurplusExtendedMin);
            Assert.Equal(M(10, 0), d.SurplusExtendedStartMin);
            Assert.True(d.IsAdjusted);
            Assert.Equal(0, d.PoolEndMin);
            Assert.Equal(0, r.LeftoverMin);
            Assert.Equal(M(10, 0), d.LastEndMin);       // real
            Assert.Equal(M(12, 0), d.SapEndMin);
            Assert.Equal(240, d.SapSpanMin);
            Assert.Equal(240, d.SapTotalMin);           // im SAP steht genau so viel, wie der Tag lang ist
            Assert.Equal(0, d.AddedBreakMin);
            Assert.Equal(120, d.OwnSpanMin);
        }

        [Fact]
        public void Surplus_extension_that_makes_the_day_long_adds_the_missing_break()
        {
            // 4 h parallel + 4 h Verlängerung = 8 h Arbeit > 6 h 30 min -> 30 min Pause hinter der Verlängerung
            var d = SapBookingCalculator.Calculate(new[]
            {
                In("A", true, 8, 0, 12, 0),
                In("B", true, 8, 0, 12, 0)
            }).Days.Single();
            Assert.Equal(240, d.SurplusExtendedMin);
            Assert.Equal(30, d.RequiredBreakMin);
            Assert.Equal(0, d.TakenBreakMin);
            Assert.Equal(30, d.AddedBreakMin);
            Assert.Equal(M(16, 0), d.AddedBreakStartMin);
            Assert.Equal(M(16, 30), d.SapEndMin);
            Assert.Equal(510, d.SapSpanMin);
            var span = Assert.Single(d.AddedBreakSpans);
            Assert.Equal(M(16, 0), span.StartMin);
            Assert.Equal(30, span.Minutes);
        }

        [Fact]
        public void A_break_that_was_taken_counts_for_the_extension()
        {
            // je 2 h parallel, dazwischen 30 min Lücke: nach der Verlängerung 8 h Arbeit, die Pause ist schon da
            var d = SapBookingCalculator.Calculate(new[]
            {
                In("A", true, 8, 0, 10, 0), In("B", true, 8, 0, 10, 0),
                In("A", true, 10, 30, 12, 30), In("B", true, 10, 30, 12, 30)
            }).Days.Single();
            Assert.Equal(240, d.SurplusExtendedMin);
            Assert.Equal(30, d.RequiredBreakMin);
            Assert.Equal(30, d.TakenBreakMin);
            Assert.Equal(0, d.AddedBreakMin);
            Assert.Empty(d.AddedBreakSpans);
            Assert.Equal(M(16, 30), d.SapEndMin);       // 12:30 + 240
        }

        // ---------- (2) Verrechnung mit interner Zeit geht vor ----------

        [Fact]
        public void Surplus_that_internal_time_absorbs_completely_does_not_extend_the_day()
        {
            var r = SapBookingCalculator.Calculate(new[]
            {
                In("A", true, 8, 0, 10, 0),
                In("B", true, 8, 0, 10, 0),
                In("C", false, 10, 0, 12, 0)
            });
            var d = r.Days.Single();
            Assert.Equal(120, d.CoveredBySurplusMin);
            Assert.Equal(0, d.SurplusExtendedMin);
            Assert.False(d.IsAdjusted);
            Assert.Equal(M(12, 0), d.SapEndMin);
            Assert.Equal(0, r.LeftoverMin);
        }

        [Fact]
        public void Only_the_surplus_that_internal_time_did_not_absorb_extends_the_day()
        {
            // 60 min Überschuss, C intern 20 min verrechnet -> 40 min bleiben und verlängern den Tag
            var d = SapBookingCalculator.Calculate(new[]
            {
                In("A", true, 8, 0, 9, 0),
                In("B", true, 8, 0, 9, 0),
                In("C", false, 9, 0, 9, 20)
            }).Days.Single();
            Assert.Equal(20, d.CoveredBySurplusMin);
            Assert.Equal(40, d.SurplusExtendedMin);
            Assert.Equal(M(9, 20), d.SurplusExtendedStartMin);
            Assert.Equal(M(10, 0), d.SapEndMin);
            Assert.Equal(120, d.SapSpanMin);
            Assert.Equal(120, d.SapTotalMin);
            Assert.Equal(0, d.PoolEndMin);
        }

        // ---------- (3) Grenze: 10 h Arbeit mit 45 min Pause ----------

        [Fact]
        public void Extension_stops_at_ten_hours_of_work_and_the_rest_stays_in_the_pool()
        {
            // 8 h parallel -> 480 min Überschuss, aber nur 120 min Platz bis 10 h Arbeit
            var r = SapBookingCalculator.Calculate(new[]
            {
                In("A", true, 8, 0, 16, 0),
                In("B", true, 8, 0, 16, 0)
            });
            var d = r.Days.Single();
            Assert.Equal(480, d.SurplusGeneratedMin);
            Assert.Equal(120, d.SurplusExtendedMin);
            Assert.Equal(360, d.PoolEndMin);
            Assert.Equal(360, r.LeftoverMin);
            Assert.Equal(45, d.RequiredBreakMin);
            Assert.Equal(45, d.AddedBreakMin);
            Assert.Equal(M(18, 45), d.SapEndMin);       // 16:00 + 120 min + 45 min Pause
            Assert.Equal(645, d.SapSpanMin);            // 10 h Arbeit + 45 min Pause
        }

        [Fact]
        public void A_day_that_already_has_ten_hours_is_not_extended()
        {
            var r = SapBookingCalculator.Calculate(new[]
            {
                In("A", true, 8, 0, 18, 0),
                In("B", true, 17, 0, 18, 0)
            });
            var d = r.Days.Single();
            Assert.Equal(60, d.SurplusGeneratedMin);
            Assert.Equal(0, d.SurplusExtendedMin);
            Assert.False(d.IsAdjusted);
            Assert.Equal(M(18, 0), d.SapEndMin);
            Assert.Equal(60, r.LeftoverMin);
        }

        // ---------- (4) Nur der Überschuss des Tages ----------

        [Fact]
        public void Surplus_of_an_earlier_day_is_not_dissolved_by_extending_a_later_day()
        {
            var r = SapBookingCalculator.Calculate(new[]
            {
                In("A", true, 8, 0, 18, 0), In("B", true, 17, 0, 18, 0),   // Mo: 60 min Überschuss, kein Platz mehr
                In("C", true, 8, 0, 9, 0, Mon.AddDays(1)),                  // Di: kein Überschuss, viel Platz
                In("D", false, 8, 0, 9, 0, Mon.AddDays(2))                  // Mi: freie interne Zeit
            });
            Assert.Equal(3, r.Days.Count);
            Assert.Equal(60, r.Days[0].PoolEndMin);

            var tue = r.Days[1];
            Assert.Equal(60, tue.PoolStartMin);
            Assert.Equal(60, tue.PoolEndMin);
            Assert.Equal(0, tue.SurplusExtendedMin);
            Assert.False(tue.IsAdjusted);

            var wed = r.Days[2];
            Assert.Equal(60, wed.CoveredBySurplusMin);
            Assert.Equal(0, wed.InternalBookedMin);
            Assert.Equal(0, r.LeftoverMin);
        }

        [Fact]
        public void Month_aggregates_count_the_dissolved_surplus_and_the_pool_carries_only_the_rest()
        {
            var r = SapBookingCalculator.Calculate(new[]
            {
                In("A", true, 8, 0, 10, 0), In("B", true, 8, 0, 10, 0),    // Mo: 120 min, ganz abgebaut
                In("A", true, 8, 0, 16, 0, Mon.AddDays(1)), In("B", true, 8, 0, 16, 0, Mon.AddDays(1)) // Di: 480 min, 120 abgebaut
            });
            Assert.Equal(600, r.SurplusGeneratedMin);
            Assert.Equal(240, r.SurplusExtendedMin);
            Assert.Equal(360, r.LeftoverMin);
            Assert.Equal(0, r.Days[1].PoolStartMin);    // der Montag hat seinen Überschuss selbst abgebaut
            Assert.Equal(r.Days.Sum(d => d.SapSpanMin), r.SapSpanMin);
        }

        // ---------- (5) Tage mit Übertrag ----------

        [Fact]
        public void Extension_on_a_day_with_carried_time_adds_the_break_behind_the_extension()
        {
            // Mo 11 h (1 h Übertrag). Di: B und C parallel 5 h + 1 h übernommen = 6 h; Verlängerung bis 10 h -> 45 min Pause nötig
            var r = SapBookingCalculator.Calculate(new[]
            {
                In("A", true, 8, 0, 19, 0),
                In("B", true, 8, 0, 13, 0, Mon.AddDays(1)),
                In("C", true, 8, 0, 13, 0, Mon.AddDays(1))
            });
            var d = r.Days[1];
            Assert.Equal(60, d.CarriedInMin);
            Assert.Equal(240, d.SurplusExtendedMin);
            Assert.Equal(M(14, 0), d.SurplusExtendedStartMin);
            Assert.Equal(60, d.PoolEndMin);             // 300 entstanden, 240 abgebaut
            Assert.Equal(45, d.RequiredBreakMin);
            Assert.Equal(45, d.AddedBreakMin);
            Assert.Equal(M(18, 45), d.SapEndMin);
            Assert.Equal(645, d.SapSpanMin);
            Assert.Single(d.AddedBreakSpans);
        }

        [Fact]
        public void Extension_on_a_day_with_a_break_before_carried_time_adds_a_second_break_behind_the_extension()
        {
            // Mo 12 h 30 min (2 h 30 min Übertrag). Di: B und C parallel 4 h 30 min + 2 h 30 min übernommen = 7 h
            // -> 30 min Pause vor dem Übertrag; Verlängerung bis 10 h erhöht die nötige Pause auf 45 min: 15 min kommen dazu
            var r = SapBookingCalculator.Calculate(new[]
            {
                In("A", true, 8, 0, 20, 30),
                In("B", true, 8, 0, 12, 30, Mon.AddDays(1)),
                In("C", true, 8, 0, 12, 30, Mon.AddDays(1))
            });
            var d = r.Days[1];
            Assert.Equal(150, d.CarriedInMin);
            Assert.Equal(180, d.SurplusExtendedMin);
            Assert.Equal(90, d.PoolEndMin);             // 270 entstanden, 180 abgebaut
            Assert.Equal(45, d.RequiredBreakMin);
            Assert.Equal(0, d.TakenBreakMin);
            Assert.Equal(45, d.AddedBreakMin);
            Assert.Equal(2, d.AddedBreakSpans.Count);
            Assert.Equal(M(12, 30), d.AddedBreakSpans[0].StartMin);
            Assert.Equal(30, d.AddedBreakSpans[0].Minutes);
            Assert.Equal(M(18, 30), d.AddedBreakSpans[1].StartMin);
            Assert.Equal(15, d.AddedBreakSpans[1].Minutes);
            Assert.Equal(M(18, 45), d.SapEndMin);
            Assert.Equal(645, d.SapSpanMin);
        }

        // ---------- (6) Wochenende ----------

        [Fact]
        public void Saturday_booking_is_carried_to_monday_and_extends_that_day()
        {
            var r = SapBookingCalculator.Calculate(new[]
            {
                In("A", true, 8, 0, 12, 0, Sat),
                In("B", true, 8, 0, 10, 0, NextMon)
            });
            var d = r.Days.Single();                    // am Samstag wird nichts verrechnet
            Assert.Equal(NextMon, d.Date);
            Assert.Equal(240, d.CarriedInMin);
            Assert.Equal(new[] { Sat }, d.CarriedInFrom.ToArray());
            Assert.True(d.HasOwnBookings);
            Assert.Equal(120, d.OwnSpanMin);            // gebucht: nur die Montagszeit
            Assert.Equal(360, d.ExternalMin);
            Assert.Equal(M(14, 0), d.LastEndMin);       // Samstagszeit hinter den eigenen Buchungen
            Assert.Equal(M(14, 0), d.SapEndMin);
            Assert.Equal(360, d.SapSpanMin);
            Assert.True(d.IsAdjusted);
            Assert.Equal(240, d.Segments.Where(s => s.IsCarried).Sum(s => s.EndMin - s.StartMin));
        }

        [Fact]
        public void A_weekend_without_other_work_leaves_a_monday_with_only_carried_time_that_starts_when_the_weekend_work_started()
        {
            var d = SapBookingCalculator.Calculate(new[] { In("A", true, 8, 0, 12, 0, Sat) }).Days.Single();
            Assert.Equal(NextMon, d.Date);
            Assert.False(d.HasOwnBookings);
            Assert.Equal(0, d.OwnSpanMin);
            Assert.Equal(M(8, 0), d.FirstStartMin);
            Assert.Equal(M(12, 0), d.SapEndMin);
            Assert.Equal(240, d.CarriedInMin);
            Assert.Equal(240, d.ExternalMin);
        }

        [Fact]
        public void Saturday_and_sunday_wait_in_order_for_monday()
        {
            var d = SapBookingCalculator.Calculate(new[]
            {
                In("A", true, 8, 0, 10, 0, Sat),
                In("B", true, 9, 0, 10, 0, Sun)
            }).Days.Single();
            Assert.Equal(NextMon, d.Date);
            Assert.Equal(new[] { Sat, Sun }, d.CarriedInFrom.ToArray());
            Assert.Equal(180, d.ExternalMin);
            Assert.Equal(M(8, 0), d.FirstStartMin);
            Assert.Equal(M(11, 0), d.SapEndMin);        // Sonntag hinter dem Samstag
        }

        [Fact]
        public void Weekend_surplus_arises_on_the_settling_day_and_extends_it_with_a_break()
        {
            // Sa: A und B parallel 2 h (120 min Überschuss). Mo: C 4 h. Montag: 6 h Arbeit + 2 h Verlängerung = 8 h -> 30 min Pause
            var d = SapBookingCalculator.Calculate(new[]
            {
                In("A", true, 8, 0, 10, 0, Sat),
                In("B", true, 8, 0, 10, 0, Sat),
                In("C", true, 8, 0, 12, 0, NextMon)
            }).Days.Single();
            Assert.Equal(120, d.CarriedInMin);
            Assert.Equal(120, d.SurplusGeneratedMin);
            Assert.Equal(120, d.SurplusExtendedMin);
            Assert.Equal(30, d.AddedBreakMin);
            Assert.Equal(M(16, 30), d.SapEndMin);
            Assert.Equal(480 + 30, d.SapSpanMin);
            Assert.Equal(480, d.SapTotalMin);
        }

        [Fact]
        public void Weekend_booking_keeps_its_rounding()
        {
            var d = SapBookingCalculator.Calculate(new[] { In("A", false, 9, 0, 9, 10, Sat, 15) }).Days.Single();
            Assert.Equal(NextMon, d.Date);
            Assert.Equal(5, d.RoundedUpMin);
            Assert.Equal(15, d.InternalBookedMin);
            Assert.Equal(5, d.RoundingExtendedMin);
            Assert.Equal(M(9, 15), d.SapEndMin);
        }

        [Fact]
        public void Weekend_booking_at_month_end_is_settled_in_the_next_month()
        {
            var sat = new DateTime(2026, 10, 31);
            var inputs = new[] { In("A", true, 8, 0, 12, 0, sat) };

            Assert.Empty(SapBookingCalculator.Calculate(inputs, new DateTime(2026, 10, 1)).Days);

            var d = SapBookingCalculator.Calculate(inputs, new DateTime(2026, 11, 1)).Days.Single();
            Assert.Equal(new DateTime(2026, 11, 2), d.Date);
            Assert.Equal(240, d.CarriedInMin);
        }

        // ---------- (7) Feiertage und Urlaub ----------

        [Fact]
        public void Booking_on_a_holiday_is_settled_on_the_next_possible_day()
        {
            var d = SapBookingCalculator.Calculate(new[] { In("A", true, 8, 0, 12, 0) }, null, x => x == Mon).Days.Single();
            Assert.Equal(Mon.AddDays(1), d.Date);
            Assert.False(d.HasOwnBookings);
            Assert.Equal(240, d.CarriedInMin);
            Assert.Equal(new[] { Mon }, d.CarriedInFrom.ToArray());
            Assert.Equal(M(8, 0), d.FirstStartMin);
            Assert.Equal(M(12, 0), d.SapEndMin);
        }

        [Fact]
        public void Bookings_on_holiday_vacation_and_weekend_wait_in_order_for_the_next_workday()
        {
            // Fr Feiertag, Sa, So, Mo Urlaub (4 Tage mit Buchungen) -> Di
            var fri = Mon.AddDays(4);
            Func<DateTime, bool> off = x => x == fri || x == NextMon;
            var r = SapBookingCalculator.Calculate(new[]
            {
                In("A", true, 8, 0, 10, 0, fri),
                In("B", true, 8, 0, 9, 0, Sat),
                In("C", true, 8, 0, 9, 0, Sun),
                In("D", true, 8, 0, 9, 0, NextMon),
                In("E", true, 8, 0, 9, 0, NextMon.AddDays(1))
            }, null, off);
            var d = r.Days.Single();
            Assert.Equal(NextMon.AddDays(1), d.Date);
            Assert.Equal(new[] { fri, Sat, Sun, NextMon }, d.CarriedInFrom.ToArray());
            Assert.Equal(300, d.CarriedInMin);
            Assert.Equal(60, d.OwnSpanMin);
            Assert.Equal(360, d.ExternalMin);
            Assert.Equal(M(14, 0), d.SapEndMin);        // 09:00 + 5 h übernommen
        }

        [Fact]
        public void Holiday_booking_is_split_over_the_following_days_by_the_day_limit()
        {
            // Feiertag mit 11 h: der Dienstag nimmt 10 h auf, der Mittwoch den Rest
            var r = SapBookingCalculator.Calculate(new[] { In("A", true, 8, 0, 19, 0) }, null, x => x == Mon);
            Assert.Equal(new[] { Mon.AddDays(1), Mon.AddDays(2) }, r.Days.Select(d => d.Date).ToArray());
            Assert.Equal(new double[] { 600, 60 }, r.Days.Select(d => d.ExternalMin).ToArray());
        }
    }
}
