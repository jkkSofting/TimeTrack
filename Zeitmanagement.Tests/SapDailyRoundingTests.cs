// Target: .NET Framework + C# 7.3
using System;
using System.Linq;
using Xunit;
using Zeitmanagement.Helpers;

namespace Zeitmanagement.Tests
{
    /// <summary>
    /// Rundung der Tagessumme: Alle Buchungen eines Kostenträgers an einem Tag werden samt Übertrag addiert und erst dann
    /// gerundet; ein Tag nimmt dabei nie mehr als 10 Stunden auf.
    /// </summary>
    public class SapDailyRoundingTests
    {
        private static readonly DateTime Mon = new DateTime(2026, 11, 9);
        private static readonly DateTime Tue = Mon.AddDays(1);

        private static SapBookingInput In(DateTime day, int start, int minutes, string project, bool external = true, int unit = 15)
        {
            return new SapBookingInput
            {
                Date = day, Project = project, Carrier = project, IsExternal = external, RoundingMinutes = unit,
                StartMin = start, EndMin = start + minutes
            };
        }

        /// <summary>Lückenlos aufeinanderfolgende Buchungen ab 07:00.</summary>
        private static SapBookingInput[] Row(DateTime day, bool external, params (string Project, int Minutes)[] parts)
        {
            int start = 7 * 60;
            return parts.Select(p =>
            {
                var input = In(day, start, p.Minutes, p.Project, external);
                start += p.Minutes;
                return input;
            }).ToArray();
        }

        private static double Booked(SapDayResult day, string project)
        {
            return day.Projects.Where(p => p.Project == project).Sum(p => p.BookedMin);
        }

        [Theory]
        [InlineData(0, 0)]      // zusammen begonnen
        [InlineData(3, 0)]      // extern später begonnen, zusammen aufgehört
        [InlineData(1, 2)]      // extern mitten in der internen Zeit
        public void Rounded_external_time_covers_the_parallel_internal_time(int lead, int tail)
        {
            // 15 min intern, parallel 12 min extern (13 min im letzten Fall ohne Rest): extern zählt 15 und deckt alles ab
            var r = SapBookingCalculator.Calculate(new[]
            {
                In(Mon, 9 * 60, 15, "Int", external: false),
                In(Mon, 9 * 60 + lead, 15 - lead - tail, "Ext")
            });

            var day = r.Days.Single();
            Assert.Equal(15, Booked(day, "Ext"));
            Assert.Equal(0, Booked(day, "Int"));
            Assert.Equal(15, day.SapTotalMin);
            Assert.Equal(15, day.CoveredByExternalMin);
            Assert.Equal(9 * 60 + 15, day.SapEndMin);
        }

        [Fact]
        public void Internal_time_beyond_the_rounded_external_time_is_still_booked()
        {
            // 20 min intern, parallel 12 min extern: 15 min gedeckt, 5 min intern bleiben und werden gerundet
            var r = SapBookingCalculator.Calculate(new[] { In(Mon, 540, 20, "Int", external: false), In(Mon, 540, 12, "Ext") });

            var day = r.Days.Single();
            Assert.Equal(15, Booked(day, "Ext"));
            Assert.Equal(15, Booked(day, "Int"));
            Assert.Equal(15, day.CoveredByExternalMin);
        }

        [Fact]
        public void Rounded_external_time_does_not_cover_internal_time_worked_separately()
        {
            var r = SapBookingCalculator.Calculate(new[] { In(Mon, 540, 15, "Int", external: false), In(Mon, 600, 12, "Ext") });

            var day = r.Days.Single();
            Assert.Equal(15, Booked(day, "Ext"));
            Assert.Equal(15, Booked(day, "Int"));
            Assert.Equal(0, day.CoveredByExternalMin);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Time_over_ten_hours_is_added_to_the_next_day_before_rounding(bool external)
        {
            var r = SapBookingCalculator.Calculate(
                Row(Mon, external, ("A", 620)).Concat(Row(Tue, external, ("A", 12))));

            Assert.Equal(600, Booked(r.Days[0], "A"));
            Assert.Equal(45, Booked(r.Days[1], "A"));       // 12 + 20 = 32 min
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void The_line_that_no_longer_fits_is_rounded_down(bool external)
        {
            var r = SapBookingCalculator.Calculate(
                Row(Mon, external, ("A", 560), ("B", 39)).Concat(Row(Tue, external, ("Q", 60))));

            Assert.Equal(570, Booked(r.Days[0], "A"));
            Assert.Equal(30, Booked(r.Days[0], "B"));
            Assert.Equal(9, r.Days[0].CarriedOutMin);
            Assert.Equal(15, Booked(r.Days[1], "B"));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Every_line_keeps_its_full_units_before_one_is_rounded_up(bool external)
        {
            var r = SapBookingCalculator.Calculate(
                Row(Mon, external, ("A", 560), ("B", 20), ("C", 20)).Concat(Row(Tue, external, ("Q", 60))));

            Assert.Equal(570, Booked(r.Days[0], "A"));
            Assert.Equal(15, Booked(r.Days[0], "B"));
            Assert.Equal(15, Booked(r.Days[0], "C"));
            Assert.Equal(10, r.Days[0].CarriedOutMin);
            Assert.Equal(15, Booked(r.Days[1], "B"));
            Assert.Equal(15, Booked(r.Days[1], "C"));
        }
    }
}
