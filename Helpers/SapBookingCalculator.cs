using System;
using System.Collections.Generic;
using System.Linq;

namespace Zeitmanagement.Helpers
{
    /// <summary>Eine Buchung als Eingabe für die SAP-Verrechnung (Zeiten in Minuten seit 00:00).</summary>
    internal sealed class SapBookingInput
    {
        public DateTime Date { get; set; }
        public int StartMin { get; set; }
        public int EndMin { get; set; }
        public string Project { get; set; }
        public bool IsExternal { get; set; }
        /// <summary>
        /// Rundungseinheit des Projekts in Minuten (0 = Aus; sonst 5, 10, 15, 60 - siehe <see cref="RoundingOptions"/>).
        /// Die Buchung gilt für die gesamte Verrechnung als auf das nächste volle Vielfache aufgerundet; die
        /// Aufrundung wird ans ENDE der Buchung gehängt (Start bleibt, Ende verlängert sich).
        /// </summary>
        public int RoundingMinutes { get; set; }
    }

    internal enum SapSegmentKind
    {
        /// <summary>Externe Zeit: wird im SAP voll gebucht.</summary>
        External,
        /// <summary>Interne Zeit, die im SAP gebucht werden muss.</summary>
        InternalBooked,
        /// <summary>Interne Zeit, die parallel zu externer Arbeit lief und deshalb entfällt.</summary>
        InternalCoveredByExternal,
        /// <summary>Interne Zeit, die mit gespeichertem Überschuss verrechnet wurde und deshalb entfällt.</summary>
        InternalCoveredBySurplus,
        /// <summary>Interne Zeit, die parallel zu einem anderen internen Projekt mit weniger Tagesstunden lief: wird verworfen.</summary>
        InternalDiscarded
    }

    /// <summary>Ein Abschnitt einer Buchung mit seinem Verrechnungsstatus (für die Zeitleiste).</summary>
    internal sealed class SapSegment
    {
        public string Project { get; set; }
        public int Lane { get; set; }
        public double StartMin { get; set; }
        public double EndMin { get; set; }
        /// <summary>Verrechnungsstatus des Abschnitts (gilt auch für aufgerundete Zeit).</summary>
        public SapSegmentKind Kind { get; set; }
        /// <summary>
        /// true = dieser Abschnitt liegt in der Aufrundung am Ende der Buchung (also hinter dem realen Ende).
        /// <see cref="Kind"/> bleibt dabei erhalten (die aufgerundete Zeit wird wie reale Zeit verrechnet);
        /// die Darstellung färbt solche Abschnitte mit der Rundungsfarbe. Ein Abschnitt ist nie teils real,
        /// teils aufgerundet: der Rechner teilt am realen Ende.
        /// </summary>
        public bool IsRounding { get; set; }
        /// <summary>Abschnitt wurde von einem früheren Tag übernommen (Tageshöchstgrenze überschritten).</summary>
        public bool IsCarried { get; set; }
        /// <summary>Tag, von dem der übernommene Abschnitt stammt (nur bei <see cref="IsCarried"/>).</summary>
        public DateTime? CarriedFrom { get; set; }
    }

    /// <summary>Zeitraum, in dem Überschuss entsteht (mehrere externe Projekte laufen parallel).</summary>
    internal sealed class SapSurplusSpan
    {
        public double StartMin { get; set; }
        public double EndMin { get; set; }
        public double Minutes { get; set; }
    }

    internal sealed class SapProjectResult
    {
        public string Project { get; set; }
        public bool IsExternal { get; set; }
        public double GrossMin { get; set; }
        public double BookedMin { get; set; }
        public double CoveredByExternalMin { get; set; }
        public double CoveredBySurplusMin { get; set; }
        public double DiscardedMin { get; set; }
        /// <summary>Durch Aufrundung hinzugekommene Minuten (bereits in GrossMin enthalten).</summary>
        public double RoundedUpMin { get; set; }
    }

    /// <summary>Ergänzte Pause an einer Stelle der Zeitleiste.</summary>
    internal sealed class SapBreakSpan
    {
        public double StartMin { get; set; }
        public double Minutes { get; set; }
    }

    internal sealed class SapDayResult
    {
        public DateTime Date { get; set; }
        public int FirstStartMin { get; set; }
        /// <summary>Ende der letzten Buchung (REAL, ohne Aufrundung).</summary>
        public int LastEndMin { get; set; }
        /// <summary>Spätestes Ende inkl. Aufrundung (für die Zeitleiste); ohne Rundung = LastEndMin.</summary>
        public int DisplayEndMin { get; set; }
        /// <summary>Arbeitszeit: erste Buchung bis Ende letzte Buchung (real, ohne Aufrundung).</summary>
        public double SpanMin => LastEndMin - FirstStartMin;
        /// <summary>true, wenn der Tag eigene Buchungen hat (sonst besteht er nur aus übertragener Zeit).</summary>
        public bool HasOwnBookings { get; set; }
        /// <summary>Erste eigene Buchung des Tages, wie gebucht (Minuten seit 00:00).</summary>
        public int OwnStartMin { get; set; }
        /// <summary>Ende der letzten eigenen Buchung des Tages, wie gebucht (ohne Rundung, Übertrag und Pause).</summary>
        public int OwnEndMin { get; set; }
        /// <summary>Tatsächlich gebuchte Arbeitszeit: erste bis letzte eigene Buchung (0 an Tagen ohne eigene Buchung).</summary>
        public double OwnSpanMin => HasOwnBookings ? OwnEndMin - OwnStartMin : 0;
        /// <summary>
        /// Zeit, um die der Tag verlängert wurde, weil die aufgerundete Zeit nach Überschneidungsauflösung mehr Buchungszeit ergibt
        /// als reale Anwesenheit (aufgerundete, im SAP zu buchende Zeit hinter bzw. zwischen der realen Arbeitszeit).
        /// </summary>
        public double RoundingExtendedMin { get; set; }
        /// <summary>
        /// Ende des Tages im SAP: reale Arbeitszeit samt übernommener Zeit, verlängert um die im SAP zu buchende Aufrundung,
        /// den am selben Tag abgebauten Überschuss und ergänzte Pause (Minuten seit 00:00). Ohne Anpassung gleich <see cref="LastEndMin"/>.
        /// </summary>
        public int SapEndMin { get; set; }
        /// <summary>Dauer des Tages im SAP: <see cref="FirstStartMin"/> bis <see cref="SapEndMin"/>.</summary>
        public double SapSpanMin => SapEndMin - FirstStartMin;
        /// <summary>Summe aller Buchungen inkl. Aufrundung (parallele Zeit zählt mehrfach).</summary>
        public double GrossMin { get; set; }
        /// <summary>Durch Aufrundung hinzugekommene Minuten (bereits in GrossMin enthalten).</summary>
        public double RoundedUpMin { get; set; }
        public double ExternalMin { get; set; }
        public double InternalGrossMin { get; set; }
        public double InternalBookedMin { get; set; }
        public double CoveredByExternalMin { get; set; }
        public double CoveredBySurplusMin { get; set; }
        public double SurplusGeneratedMin { get; set; }
        /// <summary>
        /// Überschuss dieses Tages, der noch am selben Tag abgebaut wurde, indem der Tag im SAP verlängert wurde
        /// (wie bei der Aufrundung; höchstens bis 10 h Arbeit, die nötige Pause wird ergänzt). Er verlässt den Speicher
        /// (<see cref="PoolEndMin"/>) und zählt nicht als Überstunden; <see cref="SurplusGeneratedMin"/> bleibt unverändert.
        /// </summary>
        public double SurplusExtendedMin { get; set; }
        /// <summary>Beginn der Verlängerung durch den abgebauten Überschuss (Minuten seit 00:00; nur bei <see cref="SurplusExtendedMin"/> &gt; 0).</summary>
        public double SurplusExtendedStartMin { get; set; }
        public double DiscardedMin { get; set; }
        public double PoolStartMin { get; set; }
        public double PoolEndMin { get; set; }
        public int LaneCount { get; set; }
        public double SapTotalMin => ExternalMin + InternalBookedMin;
        /// <summary>Minuten, die von früheren Tagen hierher übertragen wurden (Tagesgrenze überschritten).</summary>
        public double CarriedInMin { get; set; }
        /// <summary>Tage, von denen Zeit übernommen wurde.</summary>
        public List<DateTime> CarriedInFrom { get; } = new List<DateTime>();
        /// <summary>Minuten über der Tagesgrenze, die auf den nächsten Tag übertragen wurden.</summary>
        public double CarriedOutMin { get; set; }
        /// <summary>Pause, die für die SAP-Zeiten ergänzt wurde, weil sie nicht gemacht wurde (0 = keine Ergänzung; Summe aller <see cref="AddedBreakSpans"/>).</summary>
        public double AddedBreakMin { get; set; }
        /// <summary>Beginn der (ersten) ergänzten Pause (Minuten seit 00:00).</summary>
        public double AddedBreakStartMin { get; set; }
        /// <summary>
        /// Die ergänzte Pause an ihren Stellen in der Zeitleiste: eine, wenn sie auf einmal dazukam, zwei, wenn zusätzlich zur
        /// Pause vor übernommener Zeit wegen eines abgebauten Überschusses (<see cref="SurplusExtendedMin"/>) noch Pause hinter
        /// dem verlängerten Ende nötig wurde.
        /// </summary>
        public List<SapBreakSpan> AddedBreakSpans { get; } = new List<SapBreakSpan>();
        /// <summary>Gesetzlich nötige Pause bei der Arbeitszeit des Tages (nur auf angepassten Tagen gesetzt).</summary>
        public double RequiredBreakMin { get; set; }
        /// <summary>Tatsächlich gemachte Pause (Lücken zwischen den Buchungen; nur auf angepassten Tagen gesetzt).</summary>
        public double TakenBreakMin { get; set; }
        /// <summary>Beginn und Ende des Tages wurden durch Übertrag, Pausenergänzung oder Verlängerung (Aufrundung, abgebauter Überschuss) angepasst.</summary>
        public bool IsAdjusted => CarriedInMin > 0.5 || CarriedOutMin > 0.5 || AddedBreakMin > 0.5 || RoundingExtendedMin > 0.5 || SurplusExtendedMin > 0.5;
        public List<SapSegment> Segments { get; } = new List<SapSegment>();
        public List<SapSurplusSpan> SurplusSpans { get; } = new List<SapSurplusSpan>();
        public List<SapProjectResult> Projects { get; } = new List<SapProjectResult>();
    }

    internal sealed class SapMonthResult
    {
        public List<SapDayResult> Days { get; } = new List<SapDayResult>();
        public List<SapProjectResult> Projects { get; } = new List<SapProjectResult>();
        public double SpanMin => Days.Sum(d => d.SpanMin);
        /// <summary>Tatsächlich gebuchte Arbeitszeit (erste bis letzte eigene Buchung je Tag), ohne Übertrag und Pausenergänzung.</summary>
        public double OwnSpanMin => Days.Sum(d => d.OwnSpanMin);
        /// <summary>Dauer der Tage im SAP (inkl. übertragener Zeit, verlängert um Aufrundung, abgebauten Überschuss und ergänzte Pause).</summary>
        public double SapSpanMin => Days.Sum(d => d.SapSpanMin);
        /// <summary>Zeit, um die Tage wegen der Aufrundung verlängert wurden.</summary>
        public double RoundingExtendedMin => Days.Sum(d => d.RoundingExtendedMin);
        public double GrossMin => Days.Sum(d => d.GrossMin);
        public double ExternalMin => Days.Sum(d => d.ExternalMin);
        public double InternalGrossMin => Days.Sum(d => d.InternalGrossMin);
        public double InternalBookedMin => Days.Sum(d => d.InternalBookedMin);
        public double CoveredByExternalMin => Days.Sum(d => d.CoveredByExternalMin);
        public double CoveredBySurplusMin => Days.Sum(d => d.CoveredBySurplusMin);
        public double SurplusGeneratedMin => Days.Sum(d => d.SurplusGeneratedMin);
        /// <summary>Überschuss, der am selben Tag durch Verlängerung des Tages abgebaut wurde (zählt nicht als Überstunden).</summary>
        public double SurplusExtendedMin => Days.Sum(d => d.SurplusExtendedMin);
        public double DiscardedMin => Days.Sum(d => d.DiscardedMin);
        /// <summary>Durch Aufrundung hinzugekommene Minuten (bereits in GrossMin enthalten).</summary>
        public double RoundedUpMin => Days.Sum(d => d.RoundedUpMin);
        /// <summary>Wegen der Tagesgrenze auf einen Folgetag übertragene Minuten.</summary>
        public double CarriedOutMin => Days.Sum(d => d.CarriedOutMin);
        public double SapTotalMin => ExternalMin + InternalBookedMin;
        /// <summary>Am Monatsende nicht verrechneter Überschuss = tatsächliche Überstunden.</summary>
        public double LeftoverMin { get; set; }
    }

    /// <summary>
    /// Berechnet, welche Zeiten im SAP gebucht werden müssen, wenn parallel auf mehreren Projekten
    /// gebucht wird. Die Zeit wird an jeder Stelle in Abschnitte zerlegt, in denen dieselben Projekte
    /// gleichzeitig laufen. Pro Abschnitt der Länge L mit e externen und i internen Projekten gilt:
    /// <list type="bullet">
    /// <item>e ≥ 1: Die reale Zeit L wird vom Kunden bezahlt. Alle internen Projekte im Abschnitt entfallen
    /// im SAP. Von den e externen Buchungen trägt eine die reale Zeit, die übrigen (e−1)·L sind Überschuss
    /// und wandern in den Speicher.</item>
    /// <item>e = 0, i ≥ 1: Interne Zeit ist "frei". Sie wird mit dem gespeicherten Überschuss verrechnet
    /// (entfällt im SAP), soweit der Speicher reicht; der Rest wird gebucht.</item>
    /// </list>
    /// Laufen ohne externes Projekt mehrere interne Projekte parallel, zählt nur das Projekt, das an diesem
    /// Kalendertag insgesamt weniger Stunden gebucht hat (bei Gleichstand das alphabetisch erste). Die
    /// parallele Zeit der anderen internen Projekte wird verworfen, als hätte sie nie existiert.
    /// Der Speicher wirkt nur auf später liegende Abschnitte (auch an späteren Tagen). Am Monatsende
    /// verfällt der Rest und zählt als Überstunden. Übergeben werden darf daher nur ein Kalendermonat.
    /// <para>Rundung: Hat ein Projekt eine Rundungseinheit (<see cref="SapBookingInput.RoundingMinutes"/>), wird jede
    /// Buchung vor allen Berechnungen am Ende auf das nächste volle Vielfache verlängert. Die Aufrundung gilt als
    /// echte, abrechenbare Zeit (Abdeckung, Überschuss, Verwerfen, GrossMin usw.). Abschnitte hinter dem realen Ende
    /// tragen <see cref="SapSegment.IsRounding"/>. Arbeitszeit (Span, FirstStart/LastEnd) bleibt real.</para>
    /// </summary>
    internal static class SapBookingCalculator
    {
        private const double Eps = 1e-9;

        /// <summary>Buchung mit bereits aufgerundetem Ende (interne Arbeitsform).</summary>
        private sealed class Entry
        {
            public string Project;
            public bool IsExternal;
            public int StartMin;
            /// <summary>Ende inkl. Aufrundung.</summary>
            public int EndMin;
            /// <summary>Reales Ende (Beginn der Aufrundung).</summary>
            public int RealEndMin;
            public int Padding => EndMin - RealEndMin;
            public bool Carried;
            public DateTime? CarriedFrom;
            public Entry Copy() { return (Entry)MemberwiseClone(); }
        }

        /// <summary>Höchste Arbeitszeit eines Tages in Minuten; alles darüber wird auf den nächsten Tag gerechnet.</summary>
        public const int MaxDayMinutes = 600;

        /// <summary>So viele Tage hinter der letzten Buchung wird höchstens nach einem Arbeitstag für den Übertrag gesucht.</summary>
        private const int MaxCarryDays = 120;

        /// <summary>Gesetzlich nötige Pause: über 9 h 45 min, über 6 h 30 min, sonst keine.</summary>
        public static int RequiredBreakMinutes(int workMinutes)
        {
            return workMinutes > 540 ? 45 : workMinutes > 360 ? 30 : 0;
        }

        /// <summary>Ein Tag nach Anwendung der Tagesgrenze: seine Buchungen (inkl. übernommener) und die Anpassungen.</summary>
        private sealed class DayPlan
        {
            public DateTime Date;
            public List<Entry> Entries = new List<Entry>();
            public int CarriedInMin;
            public List<DateTime> CarriedInFrom = new List<DateTime>();
            public int CarriedOutMin;
            public int AddedBreakMin;
            public int AddedBreakStartMin;
            public int TrailingBreakMin;
            public int RequiredBreakMin;
            public int TakenBreakMin;
            public bool HasOwn;
            public int OwnStartMin;
            public int OwnEndMin;
            /// <summary>Die Pause wurde bei der Planung (Tagesgrenze/Übertrag) bereits geprüft und ggf. ergänzt.</summary>
            public bool BreakHandled;
        }

        /// <summary>Zusammenhängende belegte Zeitspannen (parallele Buchungen werden verschmolzen).</summary>
        private static List<int[]> Union(IEnumerable<Entry> entries)
        {
            var merged = new List<int[]>();
            foreach (var e in entries.OrderBy(x => x.StartMin))
            {
                if (merged.Count > 0 && e.StartMin <= merged[merged.Count - 1][1])
                    merged[merged.Count - 1][1] = Math.Max(merged[merged.Count - 1][1], e.EndMin);
                else
                    merged.Add(new[] { e.StartMin, e.EndMin });
            }
            return merged;
        }

        private static int Coverage(IEnumerable<Entry> entries) { return Union(entries).Sum(u => u[1] - u[0]); }

        /// <summary>Summe der Lücken zwischen erster und letzter Buchung.</summary>
        private static int Gaps(IEnumerable<Entry> entries)
        {
            var u = Union(entries);
            int gaps = 0;
            for (int i = 1; i < u.Count; i++) gaps += u[i][0] - u[i - 1][1];
            return gaps;
        }

        /// <summary>Zeitpunkt, bis zu dem genau <paramref name="limit"/> Minuten belegt sind.</summary>
        private static int CutPoint(IEnumerable<Entry> entries, int limit)
        {
            int left = limit;
            foreach (var u in Union(entries))
            {
                if (u[1] - u[0] >= left) return u[0] + left;
                left -= u[1] - u[0];
            }
            return int.MaxValue;
        }

        /// <summary>Schneidet bei <paramref name="cut"/>: vorderer Teil bleibt, der Rest wird (als übertragen markiert) zurückgegeben.</summary>
        private static List<Entry> SplitAt(List<Entry> entries, int cut, DateTime date, out List<Entry> remainder)
        {
            var kept = new List<Entry>();
            remainder = new List<Entry>();
            foreach (var e in entries)
            {
                if (e.StartMin >= cut)
                {
                    var r = e.Copy(); r.Carried = true; r.CarriedFrom = e.CarriedFrom ?? date;
                    remainder.Add(r);
                }
                else if (e.EndMin > cut)
                {
                    var head = e.Copy();
                    head.EndMin = cut;
                    head.RealEndMin = Math.Min(e.RealEndMin, cut);
                    kept.Add(head);
                    var tail = e.Copy();
                    tail.StartMin = cut;
                    tail.RealEndMin = Math.Max(e.RealEndMin, cut);
                    tail.Carried = true; tail.CarriedFrom = e.CarriedFrom ?? date;
                    remainder.Add(tail);
                }
                else kept.Add(e);
            }
            return kept;
        }

        /// <summary>Hängt <paramref name="more"/> hinter <paramref name="first"/> an (zeitlich verschoben, Aufbau bleibt erhalten).</summary>
        private static List<Entry> Append(List<Entry> first, List<Entry> more)
        {
            if (first.Count == 0) return more;
            if (more.Count == 0) return first;
            var result = new List<Entry>(first);
            result.AddRange(Shift(more, first.Max(x => x.EndMin) - more.Min(x => x.StartMin)));
            return result;
        }

        private static List<Entry> Shift(IEnumerable<Entry> entries, int delta)
        {
            return entries.Select(e =>
            {
                var c = e.Copy();
                c.StartMin += delta; c.EndMin += delta; c.RealEndMin += delta;
                return c;
            }).ToList();
        }

        /// <summary>
        /// Wendet die Tagesgrenze an: Arbeitet man an einem Tag mehr als <see cref="MaxDayMinutes"/>, wird alles danach auf
        /// den nächsten Kalendertag gerechnet (dort hinter die eigenen Buchungen). Auf angepassten Tagen wird die nötige
        /// Pause ergänzt, soweit sie nicht gemacht wurde; Beginn und Ende verschieben sich entsprechend.
        /// Buchungen an Samstag, Sonntag, Feiertagen und Urlaubstagen werden nicht dort verrechnet: Sie gelten als übertragene
        /// Zeit, warten auf den nächsten möglichen Arbeitstag und werden dort wie jeder Übertrag eingerechnet (inklusive
        /// Tagesgrenze und Pause); reicht der Tag nicht, wandert der Rest weiter.
        /// </summary>
        private static List<DayPlan> PlanDays(Dictionary<DateTime, List<Entry>> byDay, DateTime? lastAllowedDay, Func<DateTime, bool> isNonWorkingDay)
        {
            var plans = new List<DayPlan>();
            if (byDay.Count == 0) return plans;

            var date = byDay.Keys.Min();
            var lastData = byDay.Keys.Max();
            var carry = new List<Entry>();
            int carryDayStart = 0; // Tagesbeginn des Tages, von dem der Übertrag stammt

            var held = new List<Entry>(); // Übertrag, der über ein Wochenende wartet
            while (date <= lastData || carry.Count > 0 || held.Count > 0)
            {
                if (lastAllowedDay.HasValue && date > lastAllowedDay.Value) break;
                if (date > lastData.AddDays(MaxCarryDays)) break; // Schutz, falls (fast) jeder Tag gesperrt ist

                // Samstag, Sonntag, Feiertage und Urlaub sind keine Verrechnungstage.
                bool blocked = date.DayOfWeek == DayOfWeek.Saturday || date.DayOfWeek == DayOfWeek.Sunday
                               || (isNonWorkingDay != null && isNonWorkingDay(date));

                // Auf solche Tage wird nichts übertragen: der Übertrag wartet bis zum nächsten freien Arbeitstag.
                if (carry.Count > 0 || held.Count > 0)
                {
                    var combined = Append(held, carry);
                    if (blocked) { held = combined; carry = new List<Entry>(); }
                    else { carry = combined; held = new List<Entry>(); }
                }

                List<Entry> own;
                if (!byDay.TryGetValue(date, out own)) own = new List<Entry>();

                // An solchen Tagen wird auch nichts verrechnet: Die Buchungen wandern wie übertragene Zeit (in ihrer Reihenfolge,
                // nach dem, was schon wartet) zum nächsten möglichen Arbeitstag und wirken dort auf Beginn, Ende und Pause des Tages.
                if (own.Count > 0 && blocked)
                {
                    var moved = own.Select(e => { var c = e.Copy(); c.Carried = true; c.CarriedFrom = e.CarriedFrom ?? date; return c; }).ToList();
                    if (held.Count == 0) carryDayStart = moved.Min(x => x.StartMin); // Tagesbeginn des Quelltags, falls der Zielarbeitstag sonst leer ist
                    held = Append(held, moved);
                    own = new List<Entry>();
                }
                var cin = carry;
                carry = new List<Entry>();

                if (own.Count == 0 && cin.Count == 0) { date = date.AddDays(1); continue; }

                var plan = new DayPlan { Date = date };
                plans.Add(plan);
                if (own.Count > 0)
                {
                    plan.HasOwn = true;
                    plan.OwnStartMin = own.Min(x => x.StartMin);
                    plan.OwnEndMin = own.Max(x => x.RealEndMin);
                }
                int n0 = Coverage(own);

                if (cin.Count == 0 && n0 <= MaxDayMinutes)
                {
                    plan.Entries = own;
                    date = date.AddDays(1);
                    continue;
                }

                List<Entry> remainder;
                if (n0 > MaxDayMinutes)
                {
                    // Der Tag ist allein schon zu lang: Rest samt bereits übernommener Zeit wandert weiter
                    plan.Entries = SplitAt(own, CutPoint(own, MaxDayMinutes), date, out remainder);
                    plan.BreakHandled = true;
                    plan.TakenBreakMin = Gaps(plan.Entries);
                    plan.RequiredBreakMin = RequiredBreakMinutes(MaxDayMinutes);
                    plan.AddedBreakMin = Math.Max(0, plan.RequiredBreakMin - plan.TakenBreakMin);
                    plan.TrailingBreakMin = plan.AddedBreakMin;
                    plan.AddedBreakStartMin = plan.Entries.Max(x => x.EndMin);
                    plan.CarriedOutMin = Coverage(remainder);
                    if (cin.Count > 0)
                    {
                        int anchor = remainder.Max(x => x.EndMin);
                        remainder.AddRange(Shift(cin, anchor - cin.Min(x => x.StartMin)));
                    }
                    carry = remainder;
                }
                else
                {
                    int c = Coverage(cin);
                    int netFinal = Math.Min(MaxDayMinutes, n0 + c);
                    plan.BreakHandled = true;
                    plan.TakenBreakMin = Gaps(own);
                    plan.RequiredBreakMin = RequiredBreakMinutes(netFinal);
                    int b = own.Count == 0 ? 0 : Math.Max(0, plan.RequiredBreakMin - plan.TakenBreakMin);
                    int lastEnd = own.Count > 0 ? own.Max(x => x.EndMin) : carryDayStart;
                    plan.AddedBreakMin = b;
                    plan.AddedBreakStartMin = lastEnd;
                    var all = new List<Entry>(own);
                    all.AddRange(Shift(cin, lastEnd + b - cin.Min(x => x.StartMin)));
                    if (n0 + c > MaxDayMinutes)
                    {
                        plan.Entries = SplitAt(all, CutPoint(all, MaxDayMinutes), date, out remainder);
                        plan.CarriedOutMin = Coverage(remainder);
                        carry = remainder;
                    }
                    else plan.Entries = all;
                    plan.CarriedInMin = Coverage(plan.Entries.Where(e => e.Carried));
                    foreach (var f in plan.Entries.Where(e => e.Carried && e.CarriedFrom.HasValue).Select(e => e.CarriedFrom.Value).Distinct().OrderBy(x => x))
                        plan.CarriedInFrom.Add(f);
                }

                if (carry.Count > 0) carryDayStart = plan.Entries.Min(x => x.StartMin);
                date = date.AddDays(1);
            }
            return plans;
        }

        public static SapMonthResult Calculate(IEnumerable<SapBookingInput> inputs)
        {
            return Calculate(inputs, null, null);
        }

        public static SapMonthResult Calculate(IEnumerable<SapBookingInput> inputs, DateTime? month)
        {
            return Calculate(inputs, month, null);
        }

        /// <param name="month">
        /// Wenn gesetzt, werden nur Tage dieses Kalendermonats berechnet; Buchungen davor (z. B. die letzten Tage des
        /// Vormonats) dienen nur dazu, übertragene Zeit korrekt einzurechnen. Zeit, die über das Monatsende hinaus
        /// übertragen würde, wird am letzten Tag als übertragen ausgewiesen, aber nicht mehr verrechnet.
        /// </param>
        /// <param name="isNonWorkingDay">
        /// Tage, an denen nichts verrechnet wird (Feiertage, Urlaub); Samstag und Sonntag gelten immer. Eigene Buchungen
        /// auf solchen Tagen und übertragene Zeit warten auf den nächsten Tag, der nicht zählt.
        /// </param>
        public static SapMonthResult Calculate(IEnumerable<SapBookingInput> inputs, DateTime? month, Func<DateTime, bool> isNonWorkingDay)
        {
            var result = new SapMonthResult();
            var monthProjects = new Dictionary<string, SapProjectResult>(StringComparer.OrdinalIgnoreCase);
            double pool = 0;

            var byDay = inputs
                .Where(x => x != null && x.EndMin > x.StartMin)
                .Select(x => new { x.Date, Entry = ToEntry(x) })
                .GroupBy(x => x.Date.Date)
                .ToDictionary(g => g.Key, g => g.Select(x => x.Entry).OrderBy(x => x.StartMin).ThenBy(x => x.EndMin).ToList());

            DateTime? monthStart = month.HasValue ? new DateTime(month.Value.Year, month.Value.Month, 1) : (DateTime?)null;
            DateTime? monthEnd = monthStart.HasValue ? monthStart.Value.AddMonths(1).AddDays(-1) : (DateTime?)null;

            foreach (var plan in PlanDays(byDay, monthEnd, isNonWorkingDay))
            {
                bool inMonth = !monthStart.HasValue || plan.Date >= monthStart.Value;
                if (!inMonth) continue; // Tage vor dem Monat dienen nur dem Übertrag; ihr Speicher zählt nicht

                var entries = plan.Entries.OrderBy(x => x.StartMin).ThenBy(x => x.EndMin).ToList();
                var day = ComputeDay(plan, entries, ref pool);
                ExtendDay(plan, entries, day, ref pool);
                result.Days.Add(day);

                foreach (var p in day.Projects)
                {
                    if (!monthProjects.TryGetValue(p.Project, out var mp))
                    {
                        mp = new SapProjectResult { Project = p.Project, IsExternal = p.IsExternal };
                        monthProjects[p.Project] = mp;
                    }
                    mp.GrossMin += p.GrossMin;
                    mp.RoundedUpMin += p.RoundedUpMin;
                    mp.BookedMin += p.BookedMin;
                    mp.CoveredByExternalMin += p.CoveredByExternalMin;
                    mp.CoveredBySurplusMin += p.CoveredBySurplusMin;
                    mp.DiscardedMin += p.DiscardedMin;
                }
            }

            result.LeftoverMin = pool;
            result.Projects.AddRange(monthProjects.Values
                .OrderByDescending(p => p.IsExternal)
                .ThenBy(p => p.Project, StringComparer.CurrentCultureIgnoreCase));
            return result;
        }

        /// <summary>Zusammenhängende Zeitspannen, die wirklich (ohne Aufrundung) gearbeitet wurden.</summary>
        private static List<int[]> RealUnion(IEnumerable<Entry> entries)
        {
            var merged = new List<int[]>();
            foreach (var e in entries.OrderBy(x => x.StartMin))
            {
                if (merged.Count > 0 && e.StartMin <= merged[merged.Count - 1][1])
                    merged[merged.Count - 1][1] = Math.Max(merged[merged.Count - 1][1], e.RealEndMin);
                else
                    merged.Add(new[] { e.StartMin, e.RealEndMin });
            }
            return merged;
        }

        /// <summary>
        /// Man kann an einem Tag nicht mehr buchen, als man anwesend war: Aufgerundete Zeit, die hinter die reale Arbeitszeit
        /// (in Lücken oder hinter die letzte Buchung) ragt und nach der Überschneidungsauflösung im SAP tatsächlich gebucht
        /// werden müsste (extern oder nicht durch den Speicher gedeckter interner Rest), verlängert den Tag
        /// (<see cref="SapDayResult.RoundingExtendedMin"/>). Die Tagesgrenze (Übertrag auf den Folgetag) wurde bereits mit der
        /// aufgerundeten Zeit angewendet; gedeckte Aufrundung verlängert den Tag nicht.
        /// <para>Ebenso wird der Überschuss, der an diesem Tag entstanden ist und nach der Verrechnung mit interner Zeit noch im
        /// Speicher liegt, am selben Tag abgebaut: Der Tag wird um ihn verlängert (<see cref="SapDayResult.SurplusExtendedMin"/>),
        /// soweit der Tag danach nicht mehr als <see cref="MaxDayMinutes"/> Arbeit hat. Was nicht mehr hineinpasst, bleibt im
        /// Speicher. Älterer Überschuss aus Vortagen wird nicht abgebaut, sondern wirkt weiter auf spätere interne Zeit.</para>
        /// Ist der Tag dadurch länger als die gemachte Pause erlaubt, wird die nötige Pause ergänzt (wie auf Tagen mit Übertrag).
        /// </summary>
        private static void ExtendDay(DayPlan plan, List<Entry> entries, SapDayResult day, ref double pool)
        {
            var real = RealUnion(entries);
            var extra = new List<int[]>(); // im SAP zu buchende Aufrundung außerhalb der realen Arbeitszeit
            int bookedEnd = 0;
            foreach (var seg in day.Segments)
            {
                if (seg.Kind != SapSegmentKind.External && seg.Kind != SapSegmentKind.InternalBooked) continue;
                bookedEnd = Math.Max(bookedEnd, (int)Math.Round(seg.EndMin));
                if (!seg.IsRounding) continue;
                // Teile des Abschnitts herausschneiden, die in realer Arbeitszeit liegen
                double t = seg.StartMin;
                foreach (var u in real)
                {
                    if (u[1] <= t) continue;
                    if (u[0] >= seg.EndMin) break;
                    if (u[0] > t) { extra.Add(new[] { (int)Math.Round(t), (int)Math.Round(Math.Min(u[0], seg.EndMin)) }); }
                    t = Math.Max(t, u[1]);
                    if (t >= seg.EndMin) break;
                }
                if (t < seg.EndMin - Eps) extra.Add(new[] { (int)Math.Round(t), (int)Math.Round(seg.EndMin) });
            }

            // Vereinigung der Zusatzzeiten (parallele Buchungen zählen einmal)
            extra.Sort((x, y) => x[0].CompareTo(y[0]));
            int ext = 0, curEnd = int.MinValue;
            foreach (var x in extra)
            {
                int from = Math.Max(x[0], curEnd);
                if (x[1] > from) ext += x[1] - from;
                curEnd = Math.Max(curEnd, x[1]);
            }
            day.RoundingExtendedMin = ext;

            int sapEnd = Math.Max(day.LastEndMin, bookedEnd + plan.TrailingBreakMin);

            // Überschuss dieses Tages, der noch im Speicher liegt, am selben Tag abbauen: Tag um ihn verlängern
            int surplusExt = SurplusExtension(entries, day, pool);
            if (surplusExt > 0)
            {
                pool -= surplusExt;
                day.PoolEndMin = pool;
                day.SurplusExtendedMin = surplusExt;
                day.SurplusExtendedStartMin = sapEnd;
                sapEnd += surplusExt;
            }

            // Auf Tagen ohne Übertrag wird die Pause erst durch eine Verlängerung geprüft; auf Tagen mit Übertrag war sie schon
            // geplant und muss nur nachgezogen werden, wenn die Verlängerung durch Überschuss mehr Pause verlangt.
            if (plan.BreakHandled ? surplusExt > 0 : (ext > 0 || surplusExt > 0))
            {
                int net = Math.Min(MaxDayMinutes, Coverage(entries) + surplusExt);
                int required = RequiredBreakMinutes(net);
                int onTimeline = Gaps(entries) + plan.TrailingBreakMin; // Pausen, die schon in der Zeitleiste stecken
                int add = Math.Max(0, required - onTimeline);
                int breakStart = Math.Max(sapEnd, day.DisplayEndMin);
                if (!plan.BreakHandled)
                {
                    day.RequiredBreakMin = required;
                    day.TakenBreakMin = onTimeline;
                    day.AddedBreakStartMin = breakStart;
                }
                if (add > 0)
                {
                    if (plan.BreakHandled)
                    {
                        day.RequiredBreakMin = required;
                        if (day.AddedBreakMin <= 0.5) day.AddedBreakStartMin = breakStart;
                    }
                    day.AddedBreakMin += add;
                    day.AddedBreakSpans.Add(new SapBreakSpan { StartMin = breakStart, Minutes = add });
                    sapEnd = breakStart + add;
                    day.LastEndMin += add;
                    day.DisplayEndMin = breakStart + add;
                }
            }
            day.SapEndMin = sapEnd;
        }

        /// <summary>
        /// Wie viele Minuten Überschuss dieses Tages durch Verlängerung des Tages abgebaut werden: der an diesem Tag entstandene
        /// Überschuss, soweit er nach der Verrechnung noch im Speicher ist (älterer Überschuss wird zuerst verrechnet), begrenzt
        /// durch die Arbeitszeit, die der Tag bis zur Tagesgrenze noch aufnimmt (die Pause zählt nicht mit).
        /// </summary>
        private static int SurplusExtension(List<Entry> entries, SapDayResult day, double pool)
        {
            double open = Math.Min(day.SurplusGeneratedMin, pool);
            if (open < 1 - Eps) return 0;
            int room = MaxDayMinutes - Coverage(entries);
            if (room <= 0) return 0;
            return (int)Math.Min(Math.Floor(open + Eps), room);
        }

        /// <summary>Verrechnet einen Tag (Zerlegung in Abschnitte, Abdeckung, Überschuss-Speicher). <paramref name="pool"/> ist Ein- und Ausgabe.</summary>
        private static SapDayResult ComputeDay(DayPlan plan, List<Entry> entries, ref double pool)
        {
            var day = new SapDayResult
            {
                Date = plan.Date,
                FirstStartMin = entries.Min(x => x.StartMin),
                LastEndMin = entries.Max(x => x.RealEndMin) + plan.TrailingBreakMin,
                DisplayEndMin = entries.Max(x => x.EndMin) + plan.TrailingBreakMin,
                HasOwnBookings = plan.HasOwn,
                OwnStartMin = plan.OwnStartMin,
                OwnEndMin = plan.OwnEndMin,
                PoolStartMin = pool,
                CarriedInMin = plan.CarriedInMin,
                CarriedOutMin = plan.CarriedOutMin,
                AddedBreakMin = plan.AddedBreakMin,
                AddedBreakStartMin = plan.AddedBreakStartMin,
                RequiredBreakMin = plan.RequiredBreakMin,
                TakenBreakMin = plan.TakenBreakMin
            };
            day.CarriedInFrom.AddRange(plan.CarriedInFrom);
            if (plan.AddedBreakMin > 0)
                day.AddedBreakSpans.Add(new SapBreakSpan { StartMin = plan.AddedBreakStartMin, Minutes = plan.AddedBreakMin });

            // Spuren (Lanes) für die Darstellung parallel laufender Buchungen
            var laneOf = new int[entries.Count];
            var laneEnds = new List<int>();
            for (int k = 0; k < entries.Count; k++)
            {
                int lane = laneEnds.FindIndex(end => end <= entries[k].StartMin);
                if (lane < 0) { laneEnds.Add(0); lane = laneEnds.Count - 1; }
                laneEnds[lane] = entries[k].EndMin;
                laneOf[k] = lane;
            }
            day.LaneCount = laneEnds.Count;

            var projects = new Dictionary<string, SapProjectResult>(StringComparer.OrdinalIgnoreCase);
            SapProjectResult ProjectOf(Entry e)
            {
                if (!projects.TryGetValue(e.Project, out var p))
                {
                    p = new SapProjectResult { Project = e.Project, IsExternal = e.IsExternal };
                    projects[e.Project] = p;
                }
                return p;
            }

            foreach (var e in entries)
            {
                double len = e.EndMin - e.StartMin;
                ProjectOf(e).GrossMin += len;
                ProjectOf(e).RoundedUpMin += e.Padding;
                day.RoundedUpMin += e.Padding;
                day.GrossMin += len;
                if (e.IsExternal) day.ExternalMin += len; else day.InternalGrossMin += len;
            }

            var bounds = entries.SelectMany(x => new[] { x.StartMin, x.EndMin }).Distinct().OrderBy(x => x).ToList();
            for (int b = 0; b + 1 < bounds.Count; b++)
            {
                int a = bounds[b], z = bounds[b + 1];
                double len = z - a;
                var active = new List<int>();
                for (int k = 0; k < entries.Count; k++)
                    if (entries[k].StartMin <= a && entries[k].EndMin >= z) active.Add(k);
                if (active.Count == 0) continue; // Pause

                var ext = active.Where(k => entries[k].IsExternal).ToList();
                var inte = active.Where(k => !entries[k].IsExternal).ToList();

                foreach (var k in ext)
                {
                    ProjectOf(entries[k]).BookedMin += len;
                    AddSegment(day, entries[k], laneOf[k], a, z, SapSegmentKind.External);
                }

                if (ext.Count >= 1)
                {
                    foreach (var k in inte)
                    {
                        ProjectOf(entries[k]).CoveredByExternalMin += len;
                        day.CoveredByExternalMin += len;
                        AddSegment(day, entries[k], laneOf[k], a, z, SapSegmentKind.InternalCoveredByExternal);
                    }

                    double surplus = (ext.Count - 1) * len;
                    if (surplus > Eps)
                    {
                        pool += surplus;
                        day.SurplusGeneratedMin += surplus;
                        day.SurplusSpans.Add(new SapSurplusSpan { StartMin = a, EndMin = z, Minutes = surplus });
                    }
                }
                else if (inte.Count >= 1)
                {
                    if (inte.Count > 1)
                    {
                        // Nur das Projekt mit den wenigsten Tagesstunden bleibt, die anderen entfallen
                        var keep = inte
                            .OrderBy(k => projects[entries[k].Project].GrossMin)
                            .ThenBy(k => entries[k].Project, StringComparer.CurrentCultureIgnoreCase)
                            .First();
                        foreach (var k in inte.Where(k => k != keep))
                        {
                            var dp = ProjectOf(entries[k]);
                            dp.DiscardedMin += len;
                            day.DiscardedMin += len;
                            AddSegment(day, entries[k], laneOf[k], a, z, SapSegmentKind.InternalDiscarded);
                        }
                        inte = new List<int> { keep };
                    }

                    double demand = inte.Count * len;
                    double absorbed = Math.Min(pool, demand);
                    pool -= absorbed;
                    double perEntry = absorbed / inte.Count;       // Minuten pro interner Buchung
                    double split = a + perEntry;                    // Darstellung: erst verrechnet, dann gebucht

                    foreach (var k in inte)
                    {
                        var p = ProjectOf(entries[k]);
                        p.CoveredBySurplusMin += perEntry;
                        p.BookedMin += len - perEntry;
                        if (perEntry > Eps)
                            AddSegment(day, entries[k], laneOf[k], a, split, SapSegmentKind.InternalCoveredBySurplus);
                        if (len - perEntry > Eps)
                            AddSegment(day, entries[k], laneOf[k], split, z, SapSegmentKind.InternalBooked);
                    }
                    day.CoveredBySurplusMin += absorbed;
                    day.InternalBookedMin += demand - absorbed;
                }
            }

            day.PoolEndMin = pool;
            day.Projects.AddRange(projects.Values
                .OrderByDescending(p => p.IsExternal)
                .ThenBy(p => p.Project, StringComparer.CurrentCultureIgnoreCase));
            return day;
        }

        private static Entry ToEntry(SapBookingInput x)
        {
            int rounded = RoundingOptions.RoundUp(x.EndMin - x.StartMin, x.RoundingMinutes);
            return new Entry
            {
                Project = x.Project,
                IsExternal = x.IsExternal,
                StartMin = x.StartMin,
                RealEndMin = x.EndMin,
                EndMin = x.StartMin + rounded
            };
        }

        /// <summary>
        /// Erzeugt den Abschnitt; reicht er über das reale Ende der Buchung hinaus, wird er dort geteilt und der
        /// hintere Teil als Aufrundung (<see cref="SapSegment.IsRounding"/>) gekennzeichnet.
        /// </summary>
        private static void AddSegment(SapDayResult day, Entry e, int lane, double start, double end, SapSegmentKind kind)
        {
            int before = day.Segments.Count;
            AddSegmentCore(day, e, lane, start, end, kind);
            for (int i = before; i < day.Segments.Count; i++)
            {
                if (!e.Carried) continue;
                day.Segments[i].IsCarried = true;
                day.Segments[i].CarriedFrom = e.CarriedFrom;
            }
        }

        private static void AddSegmentCore(SapDayResult day, Entry e, int lane, double start, double end, SapSegmentKind kind)
        {
            if (e.Padding > 0 && end > e.RealEndMin + Eps)
            {
                if (start < e.RealEndMin - Eps)
                {
                    day.Segments.Add(new SapSegment { Project = e.Project, Lane = lane, StartMin = start, EndMin = e.RealEndMin, Kind = kind });
                    start = e.RealEndMin;
                }
                day.Segments.Add(new SapSegment { Project = e.Project, Lane = lane, StartMin = start, EndMin = end, Kind = kind, IsRounding = true });
                return;
            }
            day.Segments.Add(new SapSegment { Project = e.Project, Lane = lane, StartMin = start, EndMin = end, Kind = kind });
        }
    }
}
