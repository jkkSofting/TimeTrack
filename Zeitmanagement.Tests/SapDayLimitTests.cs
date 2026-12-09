// Target: .NET Framework + C# 7.3
using System;
using System.Linq;
using Xunit;
using Zeitmanagement.Helpers;

namespace Zeitmanagement.Tests
{
    /// <summary>
    /// Tagesgrenze der SAP-Verrechnung: Zeit über 10 Stunden wandert auf den nächsten Tag, die Pause wird ergänzt.
    /// Übertragene Zeit kommt nur auf Tage, an denen eigene Buchungen vorliegen.
    /// </summary>
    public class SapDayLimitTests
    {
        private static readonly DateTime Mon = new DateTime(2026, 11, 9);

        private static int M(int h, int m) { return h * 60 + m; }

        private static SapBookingInput In(DateTime day, int sh, int sm, int eh, int em, bool external = true, string project = "P")
        {
            return new SapBookingInput { Date = day, Project = project, IsExternal = external, StartMin = M(sh, sm), EndMin = M(eh, em) };
        }

        [Fact]
        public void Day_up_to_ten_hours_is_untouched()
        {
            var r = SapBookingCalculator.Calculate(new[] { In(Mon, 8, 0, 18, 0) });
            var d = r.Days.Single();
            Assert.False(d.IsAdjusted);
            Assert.Equal(M(18, 0), d.LastEndMin);
            Assert.Equal(0, d.AddedBreakMin);
        }

        [Fact]
        public void Excess_over_ten_hours_moves_to_next_day_and_break_is_added()
        {
            var r = SapBookingCalculator.Calculate(new[] { In(Mon, 8, 0, 19, 0), In(Mon.AddDays(1), 9, 0, 12, 0) });
            Assert.Equal(2, r.Days.Count);

            var d1 = r.Days[0];
            Assert.Equal(60, d1.CarriedOutMin);
            Assert.Equal(M(8, 0), d1.FirstStartMin);
            Assert.Equal(45, d1.AddedBreakMin);
            Assert.Equal(M(18, 45), d1.LastEndMin); // 10 h Arbeit + 45 min nicht gemachte Pause
            Assert.Equal(600, d1.ExternalMin);

            var d2 = r.Days[1];
            Assert.Equal(Mon.AddDays(1), d2.Date);
            Assert.Equal(60, d2.CarriedInMin);
            Assert.Equal(new[] { Mon }, d2.CarriedInFrom.ToArray());
            Assert.Equal(M(9, 0), d2.FirstStartMin);   // Beginn der eigenen Buchungen
            Assert.Equal(M(13, 0), d2.LastEndMin);     // der Übertrag steht hinter den eigenen Buchungen
            Assert.Equal(240, d2.ExternalMin);
            Assert.Equal(60, d2.Segments.Where(s => s.IsCarried).Sum(s => s.EndMin - s.StartMin));
            Assert.Equal(840, r.ExternalMin);           // nichts geht verloren: 11 h + 3 h
        }

        [Fact]
        public void Excess_without_a_later_day_with_bookings_stays_unsettled_instead_of_creating_an_empty_day()
        {
            var r = SapBookingCalculator.Calculate(new[] { In(Mon, 8, 0, 19, 0) });
            var d = r.Days.Single();
            Assert.Equal(60, d.CarriedOutMin);
            Assert.Equal(600, r.ExternalMin);
        }

        [Fact]
        public void Excess_skips_days_without_own_bookings()
        {
            // Mo 11 h, Di nichts gearbeitet, Mi 1 h: der Übertrag geht auf den Mittwoch
            var wed = Mon.AddDays(2);
            var r = SapBookingCalculator.Calculate(new[] { In(Mon, 8, 0, 19, 0), In(wed, 8, 0, 9, 0) });
            Assert.Equal(new[] { Mon, wed }, r.Days.Select(d => d.Date).ToArray());
            Assert.Equal(60, r.Days[1].CarriedInMin);
            Assert.Equal(new[] { Mon }, r.Days[1].CarriedInFrom.ToArray());
            Assert.All(r.Days, d => Assert.True(d.HasOwnBookings));
        }

        [Fact]
        public void Weekend_carry_on_a_day_with_ten_hours_moves_on_to_the_next_day_with_bookings()
        {
            // Sa 4 h; Mo bereits 10 h extern (Pause fehlt): nichts davon passt in den Montag, alles geht auf den Dienstag
            var sat = Mon.AddDays(5);
            var nextMon = Mon.AddDays(7);
            var r = SapBookingCalculator.Calculate(new[]
            {
                In(sat, 8, 0, 12, 0),
                In(nextMon, 8, 0, 18, 0),
                In(nextMon.AddDays(1), 8, 0, 9, 0)
            });
            Assert.Equal(new[] { nextMon, nextMon.AddDays(1) }, r.Days.Select(d => d.Date).ToArray());

            var mon = r.Days[0];
            Assert.Equal(0, mon.CarriedInMin);
            Assert.Equal(240, mon.CarriedOutMin);
            Assert.Equal(600, mon.ExternalMin);
            Assert.Equal(45, mon.AddedBreakMin);
            Assert.Equal(M(18, 45), mon.SapEndMin);     // die ergänzte Pause steht hinter dem Tagesende
            Assert.Equal(645, mon.SapSpanMin);

            var tue = r.Days[1];
            Assert.Equal(240, tue.CarriedInMin);
            Assert.Equal(new[] { sat }, tue.CarriedInFrom.ToArray());
            Assert.Equal(300, tue.ExternalMin);
            Assert.Equal(M(13, 0), tue.SapEndMin);
        }

        [Fact]
        public void Break_already_taken_is_not_added_again()
        {
            // 08:00-13:00, 45 min Pause, 13:45-19:45 = 11 h Arbeit
            var r = SapBookingCalculator.Calculate(new[]
            {
                In(Mon, 8, 0, 13, 0), In(Mon, 13, 45, 19, 45)
            });
            var d1 = r.Days[0];
            Assert.Equal(0, d1.AddedBreakMin);
            Assert.Equal(45, d1.TakenBreakMin);
            Assert.Equal(M(18, 45), d1.LastEndMin);
            Assert.Equal(60, d1.CarriedOutMin);
        }

        [Fact]
        public void Shorter_break_is_topped_up()
        {
            // 20 min Pause gemacht, 25 min fehlen
            var r = SapBookingCalculator.Calculate(new[]
            {
                In(Mon, 8, 0, 13, 0), In(Mon, 13, 20, 19, 20)
            });
            var d1 = r.Days[0];
            Assert.Equal(25, d1.AddedBreakMin);
            Assert.Equal(M(18, 45), d1.LastEndMin);
        }

        [Fact]
        public void Carried_time_is_appended_after_own_bookings_with_break_when_needed()
        {
            // Tag 2: 4 h eigene Arbeit + 1 h Übertrag = 5 h: keine Pause nötig
            var r = SapBookingCalculator.Calculate(new[]
            {
                In(Mon, 8, 0, 19, 0),
                In(Mon.AddDays(1), 9, 0, 13, 0)
            });
            var d2 = r.Days[1];
            Assert.Equal(60, d2.CarriedInMin);
            Assert.Equal(0, d2.AddedBreakMin);
            Assert.Equal(M(9, 0), d2.FirstStartMin);
            Assert.Equal(M(14, 0), d2.LastEndMin);
        }

        [Fact]
        public void Carried_time_pushing_next_day_over_six_hours_adds_30_minute_break()
        {
            // Tag 2: 6 h eigene Arbeit + 1 h Übertrag = 7 h > 6 h: 30 min Pause ergänzt
            var r = SapBookingCalculator.Calculate(new[]
            {
                In(Mon, 8, 0, 19, 0),
                In(Mon.AddDays(1), 8, 0, 14, 0)
            });
            var d2 = r.Days[1];
            Assert.Equal(30, d2.AddedBreakMin);
            Assert.Equal(M(14, 0), d2.AddedBreakStartMin);
            Assert.Equal(M(15, 30), d2.LastEndMin); // 14:00 + 30 min Pause + 1 h
        }

        [Fact]
        public void Excess_from_friday_goes_to_monday_not_the_weekend()
        {
            var fri = Mon.AddDays(4);
            var r = SapBookingCalculator.Calculate(new[] { In(fri, 8, 0, 19, 0), In(Mon.AddDays(7), 9, 0, 10, 0) });
            Assert.Equal(2, r.Days.Count);
            Assert.Equal(fri, r.Days[0].Date);
            Assert.Equal(Mon.AddDays(7), r.Days[1].Date);
            Assert.Equal(DayOfWeek.Monday, r.Days[1].Date.DayOfWeek);
            Assert.Equal(60, r.Days[1].CarriedInMin);
        }

        [Fact]
        public void Weekend_booking_is_not_settled_on_the_weekend_but_on_the_next_days_with_bookings()
        {
            // Samstag 11 h: nichts wird am Wochenende verrechnet. Der Montag (1 h eigene Zeit) nimmt bis 10 h Arbeit auf,
            // der Rest geht auf den Dienstag (ebenfalls 1 h eigene Zeit)
            var sat = Mon.AddDays(5);
            var r = SapBookingCalculator.Calculate(new[]
            {
                In(sat, 8, 0, 19, 0),
                In(Mon.AddDays(7), 8, 0, 9, 0),
                In(Mon.AddDays(8), 8, 0, 9, 0)
            });
            Assert.Equal(new[] { Mon.AddDays(7), Mon.AddDays(8) }, r.Days.Select(d => d.Date).ToArray());
            Assert.Equal(new double[] { 600, 180 }, r.Days.Select(d => d.ExternalMin).ToArray());
            Assert.Equal(new double[] { 540, 120 }, r.Days.Select(d => d.CarriedInMin).ToArray());
            Assert.Equal(780, r.ExternalMin);           // 11 h + 2 h: nichts geht verloren
        }

        [Fact]
        public void Carry_waiting_over_the_weekend_is_merged_with_weekend_work_overflow()
        {
            var fri = Mon.AddDays(4);
            var r = SapBookingCalculator.Calculate(new[]
            {
                In(fri, 8, 0, 19, 0),               // 1 h Übertrag
                In(fri.AddDays(1), 8, 0, 20, 0),    // Samstag: 12 h, werden nicht dort verrechnet
                In(fri.AddDays(3), 8, 0, 9, 0),     // Montag: 1 h eigene Zeit
                In(fri.AddDays(4), 8, 0, 9, 0)      // Dienstag: 1 h eigene Zeit
            });
            // Freitag behält 10 h; Samstag wartet hinter dem Freitags-Übertrag (1 h): 13 h Übertrag.
            // Der Montag nimmt bis 10 h Arbeit auf (1 h eigen + 9 h), die restlichen 4 h gehen auf den Dienstag
            Assert.Equal(new[] { fri, fri.AddDays(3), fri.AddDays(4) }, r.Days.Select(d => d.Date).ToArray());
            Assert.Equal(DayOfWeek.Monday, r.Days[1].Date.DayOfWeek);
            Assert.Equal(new double[] { 600, 600, 300 }, r.Days.Select(d => d.ExternalMin).ToArray());
            Assert.Equal(new double[] { 0, 540, 240 }, r.Days.Select(d => d.CarriedInMin).ToArray());
            Assert.Equal(new[] { fri, fri.AddDays(1) }, r.Days[1].CarriedInFrom.ToArray());
        }

        [Fact]
        public void Excess_skips_holidays_and_vacation()
        {
            var fri = Mon.AddDays(4); // 13.11.2026
            var calendar = new WorkCalendar("", new[]
            {
                new VacationPeriod { From = Mon.AddDays(8), To = Mon.AddDays(9) }   // Di 17. und Mi 18.
            });
            Func<DateTime, bool> blocked = d => d == Mon.AddDays(7) || calendar.IsNonWorkingDay(d);   // Mo 16. als Feiertag

            var r = SapBookingCalculator.Calculate(new[] { In(fri, 8, 0, 19, 0), In(Mon.AddDays(10), 8, 0, 9, 0) }, null, blocked);
            Assert.Equal(new[] { fri, Mon.AddDays(10) }, r.Days.Select(d => d.Date).ToArray());   // Do 19.
            Assert.Equal(60, r.Days[1].CarriedInMin);
        }

        [Fact]
        public void Own_bookings_on_a_holiday_are_calculated_on_the_next_day_with_bookings()
        {
            var holiday = Mon.AddDays(1);
            var wed = Mon.AddDays(2);
            var r = SapBookingCalculator.Calculate(new[] { In(holiday, 8, 0, 12, 0), In(wed, 8, 0, 10, 0) }, null, d => d == holiday);
            var d1 = r.Days.Single();
            Assert.Equal(wed, d1.Date);
            Assert.Equal(360, d1.ExternalMin);
            Assert.Equal(240, d1.CarriedInMin);
        }

        [Fact]
        public void A_calendar_that_blocks_everything_does_not_loop_forever()
        {
            // kein Tag kann Zeit aufnehmen: es wird nichts verrechnet
            var r = SapBookingCalculator.Calculate(new[] { In(Mon, 8, 0, 19, 0) }, null, d => true);
            Assert.Empty(r.Days);
        }

        [Fact]
        public void Excess_cascades_over_several_days_with_bookings()
        {
            // 22 h an einem Tag (12 h Übertrag); Di und Mi je 1 h eigene Zeit: der Dienstag nimmt bis 10 h Arbeit auf,
            // der Rest geht auf den Mittwoch
            var r = SapBookingCalculator.Calculate(new[]
            {
                In(Mon, 0, 0, 22, 0),
                In(Mon.AddDays(1), 8, 0, 9, 0),
                In(Mon.AddDays(2), 8, 0, 9, 0),
                In(Mon.AddDays(3), 8, 0, 9, 0)
            });
            Assert.Equal(4, r.Days.Count);
            Assert.Equal(new double[] { 600, 600, 240, 60 }, r.Days.Select(d => d.ExternalMin).ToArray());
            Assert.Equal(new double[] { 0, 540, 180, 0 }, r.Days.Select(d => d.CarriedInMin).ToArray());
        }

        [Fact]
        public void Parallel_bookings_count_once_towards_the_limit()
        {
            // zwei parallele Buchungen über 6 h: nur 6 h Arbeit, nichts wird übertragen
            // (der Überschuss verlängert den Tag nur, er schiebt keine Zeit auf den Folgetag)
            var r = SapBookingCalculator.Calculate(new[]
            {
                In(Mon, 8, 0, 14, 0, true, "A"), In(Mon, 8, 0, 14, 0, true, "B")
            });
            Assert.Single(r.Days);
            Assert.Equal(0, r.Days[0].CarriedOutMin);
            Assert.Equal(0, r.Days[0].CarriedInMin);
        }

        [Fact]
        public void Month_scope_uses_previous_month_carry_but_does_not_report_it()
        {
            var lastOfOct = new DateTime(2026, 10, 30); // Freitag: Übertrag landet am Montag, 2.11.
            var r = SapBookingCalculator.Calculate(new[] { In(lastOfOct, 8, 0, 19, 0), In(new DateTime(2026, 11, 2), 8, 0, 9, 0) }, new DateTime(2026, 11, 1));
            var d = r.Days.Single();
            Assert.Equal(new DateTime(2026, 11, 2), d.Date);
            Assert.Equal(60, d.CarriedInMin);
        }

        [Fact]
        public void Month_scope_drops_carry_beyond_month_end()
        {
            var lastOfNov = new DateTime(2026, 11, 30);
            var r = SapBookingCalculator.Calculate(new[] { In(lastOfNov, 8, 0, 19, 0) }, new DateTime(2026, 11, 1));
            var d = r.Days.Single();
            Assert.Equal(60, d.CarriedOutMin);
            Assert.Equal(600, d.ExternalMin);
        }

        [Theory]
        [InlineData(300, 0)]
        [InlineData(360, 0)]
        [InlineData(361, 30)]
        [InlineData(540, 30)]
        [InlineData(541, 45)]
        [InlineData(600, 45)]
        public void Required_break_follows_legal_rule(int work, int expected)
        {
            Assert.Equal(expected, SapBookingCalculator.RequiredBreakMinutes(work));
        }
    }
}
