// Target: .NET Framework + C# 7.3
using System;
using System.Globalization;
using System.Linq;
using Xunit;
using Zeitmanagement.Helpers;

namespace Zeitmanagement.Tests
{
    /// <summary>
    /// Buchungstexte kopieren: Der Rechner nennt je Tag die Kennungen der Buchungen darin (auch die übernommenen), der Baustein
    /// macht daraus den Text für die Zwischenablage.
    /// </summary>
    public class SapBookingTextTests
    {
        private static readonly DateTime Mon = new DateTime(2026, 11, 9);
        private static readonly DateTime Sat = Mon.AddDays(5);

        private static int M(int h, int m) { return h * 60 + m; }

        private static SapBookingInput In(int id, DateTime day, int sh, int sm, int eh, int em, bool external = true)
        {
            return new SapBookingInput { BookingId = id, Date = day, Project = "P" + id, IsExternal = external, StartMin = M(sh, sm), EndMin = M(eh, em) };
        }

        private static SapBookingText Text(DateTime day, int sh, int sm, int eh, int em, string project, string text)
        {
            return new SapBookingText { Date = day, StartMin = M(sh, sm), EndMin = M(eh, em), Project = project, Text = text };
        }

        // ---------- Welche Buchungen stecken in einem Tag ----------

        [Fact]
        public void A_day_lists_its_own_bookings()
        {
            var d = SapBookingCalculator.Calculate(new[] { In(1, Mon, 8, 0, 10, 0), In(2, Mon, 10, 0, 12, 0) }).Days.Single();
            Assert.Equal(new[] { 1, 2 }, d.BookingIds.OrderBy(x => x).ToArray());
        }

        [Fact]
        public void Bookings_without_an_id_are_not_listed()
        {
            var d = SapBookingCalculator.Calculate(new[] { In(0, Mon, 8, 0, 10, 0), In(2, Mon, 10, 0, 12, 0) }).Days.Single();
            Assert.Equal(new[] { 2 }, d.BookingIds.ToArray());
        }

        [Fact]
        public void A_booking_that_is_split_over_the_day_limit_is_listed_on_both_days()
        {
            // Mo 11 h in einer Buchung: 10 h bleiben, 1 h geht auf den Dienstag, der eine eigene Buchung hat
            var r = SapBookingCalculator.Calculate(new[] { In(1, Mon, 8, 0, 19, 0), In(2, Mon.AddDays(1), 9, 0, 10, 0) });
            Assert.Equal(new[] { 1 }, r.Days[0].BookingIds.ToArray());
            Assert.Equal(new[] { 1, 2 }, r.Days[1].BookingIds.OrderBy(x => x).ToArray());
        }

        [Fact]
        public void A_booking_that_moves_completely_to_a_later_day_is_listed_only_there()
        {
            // Mo schon 10 h, die Samstagsbuchung passt nicht mehr hinein und geht auf den Dienstag
            var r = SapBookingCalculator.Calculate(new[]
            {
                In(1, Sat, 8, 0, 12, 0),
                In(2, Mon.AddDays(7), 8, 0, 18, 0),
                In(3, Mon.AddDays(8), 8, 0, 9, 0)
            });
            Assert.Equal(new[] { 2 }, r.Days[0].BookingIds.ToArray());
            Assert.Equal(new[] { 1, 3 }, r.Days[1].BookingIds.OrderBy(x => x).ToArray());
        }

        [Fact]
        public void Weekend_and_holiday_bookings_are_listed_on_the_day_that_settles_them()
        {
            var tue = Mon.AddDays(1);
            var r = SapBookingCalculator.Calculate(new[]
            {
                In(1, Mon, 8, 0, 12, 0),                    // Feiertag
                In(2, tue, 8, 0, 9, 0)
            }, null, x => x == Mon);
            var d = r.Days.Single();
            Assert.Equal(tue, d.Date);
            Assert.Equal(new[] { 1, 2 }, d.BookingIds.OrderBy(x => x).ToArray());
        }

        [Fact]
        public void Covered_internal_bookings_are_listed_too()
        {
            var d = SapBookingCalculator.Calculate(new[]
            {
                In(1, Mon, 8, 0, 12, 0, true),
                In(2, Mon, 9, 0, 10, 0, false)             // intern, durch Extern gedeckt
            }).Days.Single();
            Assert.Equal(new[] { 1, 2 }, d.BookingIds.OrderBy(x => x).ToArray());
        }

        // ---------- Der Text ----------

        [Fact]
        public void Plain_text_has_one_line_per_booking_in_time_order()
        {
            string text = SapBookingTextBuilder.Build(new[]
            {
                Text(Mon, 13, 0, 15, 0, "B", "Review"),
                Text(Mon, 8, 0, 10, 0, "A", "Konzept")
            }, Mon, false);
            Assert.Equal("Konzept" + Environment.NewLine + "Review", text);
        }

        [Fact]
        public void Bookings_without_a_text_are_skipped()
        {
            var bookings = new[]
            {
                Text(Mon, 8, 0, 10, 0, "A", "Konzept"),
                Text(Mon, 10, 0, 11, 0, "A", null),
                Text(Mon, 11, 0, 12, 0, "A", "   ")
            };
            Assert.Equal("Konzept", SapBookingTextBuilder.Build(bookings, Mon, false));
            Assert.Equal(1, SapBookingTextBuilder.CountWithText(bookings));
        }

        [Fact]
        public void No_texts_give_an_empty_string()
        {
            Assert.Equal(string.Empty, SapBookingTextBuilder.Build(new[] { Text(Mon, 8, 0, 10, 0, "A", "") }, Mon, false));
            Assert.Equal(0, SapBookingTextBuilder.CountWithText(new SapBookingText[0]));
        }

        [Fact]
        public void A_text_with_line_breaks_stays_one_line()
        {
            string text = SapBookingTextBuilder.Build(new[] { Text(Mon, 8, 0, 10, 0, "A", "Konzept\r\n  Entwurf\nFeinschliff ") }, Mon, false);
            Assert.Equal("Konzept Entwurf Feinschliff", text);
        }

        [Fact]
        public void Bookings_of_earlier_days_come_first_and_are_included()
        {
            // Die Buchung vom Freitag wurde auf den Montag übernommen: ihr Text steht vor denen des Montags
            var fri = Mon.AddDays(-3);
            string text = SapBookingTextBuilder.Build(new[]
            {
                Text(Mon, 8, 0, 9, 0, "A", "Montag"),
                Text(fri, 17, 0, 19, 0, "B", "Freitag")
            }, Mon, false);
            Assert.Equal("Freitag" + Environment.NewLine + "Montag", text);
        }

        [Fact]
        public void Detailed_text_has_time_and_project_and_the_date_only_for_other_days()
        {
            var fri = Mon.AddDays(-3);
            string text = SapBookingTextBuilder.Build(new[]
            {
                Text(Mon, 8, 0, 9, 30, "Alpha", "Konzept"),
                Text(fri, 17, 0, 19, 0, "Beta", "Freitag")
            }, Mon, true);
            string friday = fri.ToString("ddd dd.MM.", CultureInfo.CurrentCulture);
            Assert.Equal(friday + " 17:00–19:00 · Beta: Freitag" + Environment.NewLine + "08:00–09:30 · Alpha: Konzept", text);
        }

        [Fact]
        public void Detailed_text_without_a_project_name_has_no_stray_colon()
        {
            string text = SapBookingTextBuilder.Build(new[] { Text(Mon, 8, 0, 9, 0, null, "Konzept") }, Mon, true);
            Assert.Equal("08:00–09:00 · Konzept", text);
        }
    }
}
