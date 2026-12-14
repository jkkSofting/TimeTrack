// Target: .NET Framework + C# 7.3
using System;
using System.Linq;
using Xunit;
using Zeitmanagement.Helpers;

namespace Zeitmanagement.Tests
{
    /// <summary>Feiertage je Bundesland, Urlaub und der Arbeitskalender für die SAP-Verrechnung.</summary>
    public class WorkCalendarTests
    {
        [Theory]
        [InlineData(2024, 3, 31)]
        [InlineData(2025, 4, 20)]
        [InlineData(2026, 4, 5)]
        [InlineData(2027, 3, 28)]
        public void Easter_sunday_is_computed(int year, int month, int day)
        {
            Assert.Equal(new DateTime(year, month, day), GermanHolidays.EasterSunday(year));
        }

        [Fact]
        public void National_holidays_2026_apply_everywhere()
        {
            foreach (var state in new[] { "", "BY", "NW", "SN" })
            {
                Assert.Equal("Neujahr", GermanHolidays.NameOf(new DateTime(2026, 1, 1), state));
                Assert.Equal("Karfreitag", GermanHolidays.NameOf(new DateTime(2026, 4, 3), state));
                Assert.Equal("Ostermontag", GermanHolidays.NameOf(new DateTime(2026, 4, 6), state));
                Assert.Equal("Tag der Arbeit", GermanHolidays.NameOf(new DateTime(2026, 5, 1), state));
                Assert.Equal("Christi Himmelfahrt", GermanHolidays.NameOf(new DateTime(2026, 5, 14), state));
                Assert.Equal("Pfingstmontag", GermanHolidays.NameOf(new DateTime(2026, 5, 25), state));
                Assert.Equal("Tag der Deutschen Einheit", GermanHolidays.NameOf(new DateTime(2026, 10, 3), state));
                Assert.Equal("2. Weihnachtstag", GermanHolidays.NameOf(new DateTime(2026, 12, 26), state));
            }
        }

        [Theory]
        [InlineData("BY", 2026, 6, 4, true)]     // Fronleichnam
        [InlineData("BE", 2026, 6, 4, false)]
        [InlineData("", 2026, 6, 4, false)]
        [InlineData("BY", 2026, 1, 6, true)]     // Heilige Drei Könige
        [InlineData("NW", 2026, 1, 6, false)]
        [InlineData("BE", 2026, 3, 8, true)]     // Frauentag
        [InlineData("SN", 2026, 11, 18, true)]   // Buß- und Bettag
        [InlineData("BY", 2026, 11, 18, false)]
        [InlineData("NI", 2026, 10, 31, true)]   // Reformationstag
        [InlineData("BY", 2026, 10, 31, false)]
        [InlineData("NW", 2026, 11, 1, true)]    // Allerheiligen
        [InlineData("SL", 2026, 8, 15, true)]    // Mariä Himmelfahrt
        [InlineData("TH", 2026, 9, 20, true)]    // Weltkindertag
        public void State_specific_holidays(string state, int y, int m, int d, bool expected)
        {
            Assert.Equal(expected, GermanHolidays.IsHoliday(new DateTime(y, m, d), state));
        }

        [Fact]
        public void Unknown_state_is_treated_as_national_only()
        {
            Assert.Equal(string.Empty, GermanHolidays.NormalizeState("XX"));
            Assert.Equal("BY", GermanHolidays.NormalizeState(" by "));
            Assert.False(GermanHolidays.IsHoliday(new DateTime(2026, 1, 6), "XX"));
        }

        [Fact]
        public void All_states_are_listed_once()
        {
            Assert.Equal(17, GermanHolidays.States.Count);
            Assert.Equal(17, GermanHolidays.States.Select(s => s.Code).Distinct().Count());
        }

        [Fact]
        public void Calendar_blocks_weekends_holidays_and_vacation_but_not_normal_workdays()
        {
            var cal = new WorkCalendar("BY", new[]
            {
                new VacationPeriod { From = new DateTime(2026, 11, 16), To = new DateTime(2026, 11, 18) }
            });
            Assert.True(cal.IsNonWorkingDay(new DateTime(2026, 11, 14)));   // Samstag
            Assert.True(cal.IsNonWorkingDay(new DateTime(2026, 11, 1)));    // Allerheiligen (BY), Sonntag
            Assert.True(cal.IsNonWorkingDay(new DateTime(2026, 6, 4)));     // Fronleichnam
            Assert.True(cal.IsNonWorkingDay(new DateTime(2026, 11, 17)));   // Urlaub
            Assert.False(cal.IsNonWorkingDay(new DateTime(2026, 11, 19)));
            Assert.False(cal.IsNonWorkingDay(new DateTime(2026, 11, 13)));
        }
    }

    /// <summary>Bundesland und Urlaub in der Datenbank.</summary>
    public class CalendarRepositoryTests
    {
        [Fact]
        public void Federal_state_defaults_to_empty_and_round_trips()
        {
            using (var t = new TestDb())
            {
                Assert.Equal(string.Empty, t.Db.GetFederalState());
                t.Db.SetFederalState("by");
                t.Restart();
                Assert.Equal("BY", t.Db.GetFederalState());
                t.Db.SetFederalState("irgendwas");
                Assert.Equal(string.Empty, t.Db.GetFederalState());
            }
        }

        [Fact]
        public void Max_week_hours_default_to_48_and_round_trip_within_bounds()
        {
            using (var t = new TestDb())
            {
                Assert.Equal(48, t.Db.GetMaxWeekHours());
                t.Db.SetMaxWeekHours(40);
                t.Restart();
                Assert.Equal(40, t.Db.GetMaxWeekHours());
                t.Db.SetMaxWeekHours(0);
                Assert.Equal(1, t.Db.GetMaxWeekHours());
                t.Db.SetMaxWeekHours(1000);
                Assert.Equal(168, t.Db.GetMaxWeekHours());
            }
        }

        [Fact]
        public void Rounding_mode_defaults_to_the_daily_total_and_round_trips()
        {
            using (var t = new TestDb())
            {
                Assert.Equal(RoundingMode.DailyTotal, t.Db.GetRoundingMode());
                t.Db.SetRoundingMode(RoundingMode.PerBooking);
                t.Restart();
                Assert.Equal(RoundingMode.PerBooking, t.Db.GetRoundingMode());
                t.Db.SetRoundingMode(RoundingMode.DailyTotal);
                Assert.Equal(RoundingMode.DailyTotal, t.Db.GetRoundingMode());
            }
        }

        [Fact]
        public void Vacation_can_be_added_listed_and_deleted()
        {
            using (var t = new TestDb())
            {
                var a = t.Db.AddVacation(new DateTime(2026, 12, 28), new DateTime(2026, 12, 23), "Weihnachten");
                t.Db.AddVacation(new DateTime(2026, 8, 3), new DateTime(2026, 8, 14), "  ");
                t.Restart();

                var list = t.Db.GetVacations();
                Assert.Equal(2, list.Count);
                Assert.Equal(new DateTime(2026, 8, 3), list[0].From);
                Assert.Null(list[0].Note);
                Assert.Equal(new DateTime(2026, 12, 23), list[1].From);   // verkehrte Reihenfolge wurde getauscht
                Assert.Equal(new DateTime(2026, 12, 28), list[1].To);
                Assert.Equal("Weihnachten", list[1].Note);

                t.Db.DeleteVacation(a);
                Assert.Single(t.Db.GetVacations());
            }
        }
    }
}
