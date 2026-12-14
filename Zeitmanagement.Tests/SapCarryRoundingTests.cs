// Target: .NET Framework + C# 7.3
using System;
using System.Linq;
using Xunit;
using Zeitmanagement.Helpers;

namespace Zeitmanagement.Tests
{
    /// <summary>
    /// Rundung zusammen mit dem Übertrag: Die Zeile aus eigener Zeit und Übertrag bleibt eine volle Einheit, die Tagesgrenze
    /// wird dabei nicht überschritten, der Rest wandert auf den nächsten Tag.
    /// </summary>
    public class SapCarryRoundingTests
    {
        private static readonly DateTime Mon = new DateTime(2026, 11, 9);
        private static readonly DateTime Tue = Mon.AddDays(1);
        private static readonly DateTime Wed = Mon.AddDays(2);

        private static int M(int h, int m) { return h * 60 + m; }

        private static SapBookingInput In(DateTime day, int sh, int sm, int eh, int em, string project = "P", int unit = 15, bool external = true)
        {
            return new SapBookingInput
            {
                Date = day, Project = project, Carrier = project, IsExternal = external, RoundingMinutes = unit,
                StartMin = M(sh, sm), EndMin = M(eh, em)
            };
        }

        private static double Booked(SapDayResult day, string project)
        {
            return day.Projects.Where(p => p.Project == project).Sum(p => p.BookedMin);
        }

        [Fact]
        public void Carried_time_is_only_taken_in_whole_units_and_the_day_stays_within_the_limit()
        {
            // Di: 328 min andere Arbeit ohne Rundung und 44 min P, dazu 285 min Übertrag von Mo: es passen nur 4:30 h für P
            var r = SapBookingCalculator.Calculate(new[]
            {
                In(Mon, 7, 0, 12, 0), In(Mon, 12, 45, 22, 30),
                In(Tue, 8, 0, 13, 28, "Q", unit: 0), In(Tue, 13, 28, 14, 12),
                In(Wed, 8, 0, 9, 0, "Q", unit: 0)
            });

            var tue = r.Days[1];
            Assert.Equal(270, Booked(tue, "P"));
            Assert.Equal(598, tue.ExternalMin);
            Assert.Equal(59, tue.CarriedOutMin);
            Assert.Equal(226, tue.CarriedInMin);

            var wed = r.Days[2];
            Assert.Equal(60, Booked(wed, "P")); // 59 min Übertrag, auf die Einheit aufgerundet
        }

        [Fact]
        public void Own_and_carried_time_are_rounded_once_as_a_sum()
        {
            // Mo 10 h 14 min, Di 1 min: zusammen 15 min, nicht 15 min eigene + 14 min Übertrag = 30 min
            var r = SapBookingCalculator.Calculate(new[]
            {
                In(Mon, 8, 0, 18, 0, "Q", unit: 0), In(Mon, 18, 0, 18, 14),
                In(Tue, 8, 0, 8, 1)
            });

            Assert.Equal(15, Booked(r.Days[1], "P"));
        }

        [Fact]
        public void Sum_of_own_and_carried_time_is_rounded_up_when_it_fits()
        {
            var r = SapBookingCalculator.Calculate(new[]
            {
                In(Mon, 8, 0, 18, 0, "Q", unit: 0), In(Mon, 18, 0, 18, 20),
                In(Tue, 8, 0, 9, 0)
            });

            var tue = r.Days[1];
            Assert.Equal(90, Booked(tue, "P")); // 60 + 20 = 80, aufgerundet 90
            Assert.Equal(0, tue.CarriedOutMin);
        }

        [Fact]
        public void A_line_cut_by_the_day_limit_is_rounded_down_and_the_rest_moves_on()
        {
            // 9:40 h Q ohne Rundung, P 30 min: nur 15 min von P passen in ganzen Einheiten
            var r = SapBookingCalculator.Calculate(new[]
            {
                In(Mon, 8, 0, 17, 40, "Q", unit: 0), In(Mon, 17, 40, 18, 10),
                In(Tue, 8, 0, 9, 0, "Q", unit: 0)
            });

            Assert.Equal(15, Booked(r.Days[0], "P"));
            Assert.Equal(595, r.Days[0].ExternalMin);
            Assert.Equal(15, r.Days[0].CarriedOutMin);
            Assert.Equal(15, Booked(r.Days[1], "P"));
        }

        [Fact]
        public void A_day_without_room_for_one_unit_waits_completely()
        {
            // Wochenstunden 9: nach 8:55 h am Montag passt keine Viertelstunde mehr in den Dienstag
            var nextMon = Mon.AddDays(7);
            var r = SapBookingCalculator.Calculate(new[]
            {
                In(Mon, 8, 0, 16, 55, "Q", unit: 0),
                In(Tue, 8, 0, 9, 0),
                In(nextMon, 8, 0, 9, 0)
            }, null, null, maxWeekHours: 9);

            Assert.Equal(new[] { Mon, nextMon }, r.Days.Select(d => d.Date).ToArray());
            Assert.Equal(120, Booked(r.Days[1], "P"));
        }
    }
}
