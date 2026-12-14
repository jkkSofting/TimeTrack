// Target: .NET Framework + C# 7.3
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Zeitmanagement.Helpers;

namespace Zeitmanagement.Tests
{
    /// <summary>
    /// Wochenstunden der SAP-Verrechnung: Was über die höchste Arbeitszeit pro Woche (Standard 48 h) hinausgeht, wird am
    /// letzten Arbeitstag der Woche abgeschnitten und auf den nächsten Tag mit Buchungen gerechnet.
    /// </summary>
    public class SapWeekLimitTests
    {
        private static readonly DateTime Mon = new DateTime(2026, 11, 9);
        private static DateTime Fri => Mon.AddDays(4);
        private static DateTime NextMon => Mon.AddDays(7);

        private static int M(int h, int m) { return h * 60 + m; }

        private static SapBookingInput In(DateTime day, int sh, int sm, int eh, int em, string project = "P")
        {
            return new SapBookingInput { Date = day, Project = project, IsExternal = true, StartMin = M(sh, sm), EndMin = M(eh, em) };
        }

        /// <summary>Je Tag ab Montag <paramref name="hours"/> Stunden ab 08:00 am Stück.</summary>
        private static IEnumerable<SapBookingInput> Days(int count, int hours, DateTime? first = null)
        {
            return Enumerable.Range(0, count).Select(i => In((first ?? Mon).AddDays(i), 8, 0, 8 + hours, 0));
        }

        private static SapMonthResult Calc(IEnumerable<SapBookingInput> inputs, int maxWeekHours)
        {
            return SapBookingCalculator.Calculate(inputs, null, null, maxWeekHours);
        }

        [Fact]
        public void Default_is_48_hours()
        {
            Assert.Equal(48, SapBookingCalculator.DefaultMaxWeekHours);
            var r = SapBookingCalculator.Calculate(Days(5, 10).Concat(new[] { In(NextMon, 8, 0, 9, 0) }));
            Assert.Equal(48 * 60, r.MaxWeekMinutes);

            var fri = r.Days[4];
            Assert.Equal(8 * 60, fri.LimitMin);
            Assert.True(fri.IsWeekLimited);
            Assert.Equal(8 * 60, fri.ExternalMin);
            Assert.Equal(2 * 60, fri.CarriedOutMin);
            Assert.All(r.Days.Take(4), d => Assert.Equal(10 * 60, d.ExternalMin));
            Assert.All(r.Days.Take(4), d => Assert.False(d.IsWeekLimited));

            var mon = r.Days[5];
            Assert.Equal(NextMon, mon.Date);
            Assert.Equal(2 * 60, mon.CarriedInMin);
            Assert.Equal(new[] { Fri }, mon.CarriedInFrom.ToArray());
            Assert.All(mon.Segments.Where(s => s.IsCarried), s => Assert.Equal(SapCarryReason.WeekLimit, s.CarryReason));
            Assert.Equal(51 * 60, r.ExternalMin);       // nichts geht verloren
        }

        [Fact]
        public void Week_of_exactly_the_limit_is_untouched()
        {
            var r = Calc(Days(4, 10).Concat(new[] { In(Fri, 8, 0, 16, 0) }), 48);
            Assert.All(r.Days, d => Assert.False(d.IsAdjusted));
        }

        [Fact]
        public void Cut_day_gets_the_break_of_the_shortened_work_time()
        {
            // 40 h Wochenstunden, Mo-Do je 8 h 30: für Freitag bleiben 6 h, dafür ist keine Pause nötig
            var inputs = Enumerable.Range(0, 4).Select(i => In(Mon.AddDays(i), 8, 0, 16, 30))
                .Concat(new[] { In(Fri, 8, 0, 17, 0) });
            var fri = Calc(inputs, 40).Days[4];
            Assert.Equal(3 * 60, fri.CarriedOutMin);
            Assert.Equal(0, fri.AddedBreakMin);
            Assert.Equal(M(14, 0), fri.SapEndMin);
        }

        [Fact]
        public void Last_day_with_bookings_is_cut_when_friday_is_free()
        {
            var r = Calc(Days(4, 10), 36);
            Assert.Equal(6 * 60, r.Days[3].ExternalMin);    // Donnerstag
            Assert.Equal(4 * 60, r.Days[3].CarriedOutMin);
        }

        [Fact]
        public void Days_after_a_used_up_week_are_moved_entirely()
        {
            var r = Calc(Days(5, 10).Concat(new[] { In(NextMon, 8, 0, 9, 0) }), 40);
            Assert.Equal(new[] { Mon, Mon.AddDays(1), Mon.AddDays(2), Mon.AddDays(3), NextMon }, r.Days.Select(d => d.Date).ToArray());

            var mon = r.Days[4];
            Assert.Equal(10 * 60, mon.ExternalMin);         // 1 h eigene Zeit + 9 h vom Freitag, Tagesgrenze
            Assert.Equal(9 * 60, mon.CarriedInMin);
            Assert.Equal(60, mon.CarriedOutMin);
            Assert.False(mon.IsWeekLimited);
        }

        [Fact]
        public void Carried_time_counts_towards_the_week_it_lands_in()
        {
            // Die erste Woche gibt 2 h ab; die zweite (5 x 10 h) hat dadurch am Freitag 4 h zu viel
            var inputs = Days(5, 10).Concat(Days(5, 10, NextMon)).Concat(new[] { In(Mon.AddDays(14), 8, 0, 9, 0) });
            var r = Calc(inputs, 48);
            var secondFri = r.Days.Single(d => d.Date == Fri.AddDays(7));
            Assert.Equal(8 * 60, secondFri.ExternalMin);
            Assert.Equal(48 * 60, r.Days.Where(d => d.Date >= NextMon && d.Date < Mon.AddDays(14)).Sum(d => d.ExternalMin));
            Assert.Equal(101 * 60, r.ExternalMin);
        }

        [Fact]
        public void Weekend_work_counts_towards_the_week_it_is_settled_in()
        {
            // 45 h in der Woche + 5 h am Samstag: die Woche bleibt unter 48 h, der Samstag kommt in die nächste
            var inputs = Days(5, 9).Concat(new[] { In(Mon.AddDays(5), 8, 0, 13, 0), In(NextMon, 8, 0, 9, 0) });
            var r = Calc(inputs, 48);
            Assert.All(r.Days.Take(5), d => Assert.Equal(0, d.CarriedOutMin));
            Assert.Equal(5 * 60, r.Days[5].CarriedInMin);
            Assert.All(r.Days[5].Segments.Where(s => s.IsCarried), s => Assert.Equal(SapCarryReason.FreeDay, s.CarryReason));
        }

        [Fact]
        public void Surplus_does_not_extend_a_day_beyond_the_week_limit()
        {
            // Freitag: 8 h füllen die Woche, parallel 1 h zweites externes Projekt
            var inputs = Days(4, 10).Concat(new[]
            {
                In(Fri, 8, 0, 16, 0), In(Fri, 8, 0, 9, 0, "Q"),
                In(NextMon, 8, 0, 9, 0)
            });
            var r = Calc(inputs, 48);
            var fri = r.Days[4];
            Assert.Equal(0, fri.SurplusExtendedMin);
            Assert.Equal(60, fri.SurplusDeferredMin);
            Assert.Equal(8 * 60, fri.ExternalMin);

            var mon = r.Days[5];
            Assert.Equal(60, mon.SurplusExtendedMin);
            Assert.Equal(60, mon.SurplusReleasedMin);
            Assert.Equal(0, r.LeftoverMin);
        }

        [Fact]
        public void Week_across_the_month_boundary_counts_the_days_of_the_previous_month()
        {
            // Mo 30.11. bis Do 3.12.: je 10 h, Freitag 4.12. bleiben 8 h
            var first = new DateTime(2026, 11, 30);
            var r = SapBookingCalculator.Calculate(Days(5, 10, first), new DateTime(2026, 12, 1), null);
            var fri = r.Days.Single(d => d.Date == new DateTime(2026, 12, 4));
            Assert.Equal(8 * 60, fri.ExternalMin);
            Assert.Equal(2 * 60, fri.CarriedOutMin);
        }

        [Fact]
        public void Surplus_extension_of_the_previous_month_counts_towards_the_boundary_week()
        {
            // Mo 30.11.: 8 h plus 2 h paralleles Projekt = 10 h im SAP; Di-Do je 10 h, für Freitag bleiben 8 h
            var first = new DateTime(2026, 11, 30);
            var inputs = new[] { In(first, 8, 0, 16, 0), In(first, 8, 0, 10, 0, "Q") }
                .Concat(Days(4, 10, first.AddDays(1)));
            var r = SapBookingCalculator.Calculate(inputs, new DateTime(2026, 12, 1), null);
            Assert.Equal(8 * 60, r.Days.Single(d => d.Date == new DateTime(2026, 12, 4)).ExternalMin);
            Assert.Equal(0, r.SurplusExtendedMin);      // die Verlängerung selbst gehört in den November
        }

        [Theory]
        [InlineData(2026, 11, 9)]   // Montag
        [InlineData(2026, 11, 13)]  // Freitag
        [InlineData(2026, 11, 15)]  // Sonntag
        public void Week_starts_on_monday(int year, int month, int day)
        {
            Assert.Equal(Mon, SapBookingCalculator.WeekStart(new DateTime(year, month, day)));
        }
    }
}
