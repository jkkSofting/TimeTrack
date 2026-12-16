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
        /// <summary>Kostenträger des Projekts (leer: keiner); für die Rundung der Tagessumme.</summary>
        public string Carrier { get; set; }
        public bool IsExternal { get; set; }
        /// <summary>
        /// Rundungseinheit des Projekts in Minuten (0 = Aus; sonst 5, 10, 15, 60 - siehe <see cref="RoundingOptions"/>).
        /// Je nach <see cref="RoundingMode"/> wird die Tagessumme des Kostenträgers oder jede Buchung auf das nächste volle
        /// Vielfache aufgerundet; die Aufrundung wird ans ENDE einer Buchung gehängt (Start bleibt, Ende verlängert sich).
        /// </summary>
        public int RoundingMinutes { get; set; }
        /// <summary>
        /// Kennung der Buchung (Datenbank-Id; 0 = keine). Sie wird nur durchgereicht: <see cref="SapDayResult.BookingIds"/> nennt
        /// pro Tag, welche Buchungen darin stecken, auch die von früheren Tagen übernommenen.
        /// </summary>
        public int BookingId { get; set; }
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

    /// <summary>Warum Zeit nicht an dem Tag verrechnet wurde, an dem sie gebucht ist.</summary>
    internal enum SapCarryReason
    {
        None,
        /// <summary>Wochenende, Feiertag oder Urlaub: dort wird nichts verrechnet.</summary>
        FreeDay,
        /// <summary>Über der Tagesgrenze (<see cref="SapBookingCalculator.MaxDayMinutes"/>).</summary>
        DayLimit,
        /// <summary>Über den Wochenstunden, die höchstens gearbeitet werden dürfen.</summary>
        WeekLimit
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
        /// <summary>Abschnitt wurde von einem früheren Tag übernommen (Grund: <see cref="CarryReason"/>).</summary>
        public bool IsCarried { get; set; }
        /// <summary>Tag, von dem der übernommene Abschnitt stammt (nur bei <see cref="IsCarried"/>).</summary>
        public DateTime? CarriedFrom { get; set; }
        /// <summary>Warum der Abschnitt den Tag <see cref="CarriedFrom"/> verlassen hat.</summary>
        public SapCarryReason CarryReason { get; set; }
        /// <summary>Externer Abschnitt, der parallel zu einem anderen externen Projekt lief und hier nicht gebucht wird (Überschuss).</summary>
        public bool IsDonated { get; set; }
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
        /// <summary>
        /// Überschuss, den dieses Projekt an diesem Tag verursacht hat: Zeit, die parallel zu einem anderen externen Projekt lief
        /// (in GrossMin enthalten, aber noch nicht in BookedMin). Sie wird erst gebucht, wenn der Überschuss verrechnet oder der Tag
        /// um ihn verlängert wird, am selben Tag oder an einem späteren.
        /// </summary>
        public double SurplusDonatedMin { get; set; }
        /// <summary>Überschuss dieses Projekts, der an diesem Tag gebucht wurde (in BookedMin enthalten), auch der von früheren Tagen.</summary>
        public double SurplusBookedMin { get; set; }
        /// <summary>
        /// Rest unter der vollen Rundungseinheit, der nicht mehr in den Tag passte und auf den nächsten Arbeitstag wandert
        /// (nicht mehr in GrossMin und BookedMin enthalten; nur bei <see cref="RoundingMode.DailyTotal"/>).
        /// </summary>
        public double DeferredMin { get; set; }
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
        /// <summary>
        /// true, wenn der Tag eigene Buchungen hat. Übertragene Zeit kommt nur auf Tage mit eigenen Buchungen; es entstehen
        /// keine Tage, die nur aus übertragener Zeit bestehen, der Wert ist daher immer true.
        /// </summary>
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
        /// Überschuss, der abgebaut wurde, indem der Tag im SAP verlängert wurde (wie bei der Aufrundung; höchstens bis
        /// <see cref="LimitMin"/> Minuten Arbeit, die nötige Pause wird ergänzt). Es ist der Überschuss dieses Tages und der von früheren Tagen, der dort
        /// nicht mehr hineinpasste und bis hierher weitergetragen wurde (<see cref="PoolStartMin"/>). Er verlässt den Speicher
        /// (<see cref="PoolEndMin"/>) und zählt nicht als Überstunden; <see cref="SurplusGeneratedMin"/> bleibt unverändert.
        /// </summary>
        public double SurplusExtendedMin { get; set; }
        /// <summary>
        /// Überschuss dieses Tages, der weder mit interner Zeit verrechnet noch durch Verlängerung des Tages abgebaut werden
        /// konnte (Tag oder Woche sind schon voll): Er wird an diesem Tag nicht gebucht, sondern bleibt im Speicher (<see cref="PoolEndMin"/>)
        /// und wird am nächsten Tag mit Buchungen gebucht.
        /// </summary>
        public double SurplusDeferredMin { get; set; }
        /// <summary>Überschuss von früheren Tagen, der an diesem Tag gebucht wurde (verrechnet mit interner Zeit oder als Verlängerung).</summary>
        public double SurplusReleasedMin { get; set; }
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
        /// <summary>Minuten über der Grenze des Tages (<see cref="LimitMin"/>), die auf den nächsten Tag übertragen wurden.</summary>
        public double CarriedOutMin { get; set; }
        /// <summary>
        /// Höchste Arbeitszeit, die dieser Tag aufnehmen durfte: die Tagesgrenze oder, wenn kleiner, was von den Wochenstunden
        /// noch übrig war.
        /// </summary>
        public int LimitMin { get; set; }
        /// <summary>true, wenn die Wochenstunden den Tag enger begrenzt haben als die Tagesgrenze.</summary>
        public bool IsWeekLimited => LimitMin < SapBookingCalculator.MaxDayMinutes;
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
        /// <summary>
        /// Kennungen (<see cref="SapBookingInput.BookingId"/>) aller Buchungen, die auf diesem Tag verrechnet wurden: die eigenen
        /// und die von früheren Tagen übernommenen (Tagesgrenze, Wochenende, Feiertag, Urlaub). Eine Buchung, die über die
        /// Tagesgrenze geteilt wurde, steht an beiden Tagen; was ganz auf einen späteren Tag wanderte, nur dort.
        /// </summary>
        public List<int> BookingIds { get; } = new List<int>();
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
        /// <summary>Überschuss, der durch Verlängerung der Tage abgebaut wurde, am selben oder dem nächsten Tag mit Buchungen (zählt nicht als Überstunden).</summary>
        public double SurplusExtendedMin => Days.Sum(d => d.SurplusExtendedMin);
        public double DiscardedMin => Days.Sum(d => d.DiscardedMin);
        /// <summary>Durch Aufrundung hinzugekommene Minuten (bereits in GrossMin enthalten).</summary>
        public double RoundedUpMin => Days.Sum(d => d.RoundedUpMin);
        /// <summary>Wegen der Tagesgrenze oder der Wochenstunden auf einen Folgetag übertragene Minuten.</summary>
        public double CarriedOutMin => Days.Sum(d => d.CarriedOutMin);
        /// <summary>Höchste Arbeitszeit pro Woche in Minuten, mit der gerechnet wurde.</summary>
        public int MaxWeekMinutes { get; set; }
        /// <summary>Worauf die Rundung der Projekte angewendet wurde.</summary>
        public RoundingMode RoundingMode { get; set; }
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
    /// <para>Grenzen: Ein Tag nimmt höchstens <see cref="MaxDayMinutes"/> Minuten Arbeit auf, eine Woche (Montag bis Sonntag)
    /// höchstens die eingestellten Wochenstunden. Was darüber liegt, wandert auf den nächsten Tag mit eigenen Buchungen. Die
    /// Tage werden der Reihe nach gefüllt, gekürzt wird also am Freitag bzw. am letzten Arbeitstag der Woche.</para>
    /// <para>Rundung der Tagessumme (<see cref="RoundingMode.DailyTotal"/>): Der Tag wird zuerst mit den echten Zeiten berechnet
    /// (Tagesgrenze, Abdeckung, Überschuss). Erst am Ende wird je Kostenträger und Typ addiert, was an diesem Tag zu buchen ist,
    /// samt Übertrag, und die Summe gerundet (<c>RoundDay</c>). Ein Tag bleibt dabei in seiner Grenze: Jede Zeile behält ihre
    /// vollen Einheiten, aufgerundet werden die Zeilen mit der meisten Zeit zuerst, solange eine Einheit hineinpasst. Der Rest
    /// der übrigen Zeilen wandert auf den nächsten Arbeitstag und wird dort vor dem Runden dazugezählt. Aufgerundete externe
    /// Zeit deckt interne Zeit ab, die parallel zu ihr lief.</para>
    /// <para>Rundung je Buchung (<see cref="RoundingMode.PerBooking"/>): Jede Buchung wird vor allen Berechnungen verlängert, die
    /// Aufrundung gilt als echte Zeit; kommt Übertrag auf einen Tag, bleiben die Zeilen volle Einheiten (<c>RoundLines</c>).</para>
    /// <para>Aufgerundete Zeit trägt <see cref="SapSegment.IsRounding"/>. Arbeitszeit (Span, FirstStart/LastEnd) bleibt real.</para>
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
            /// <summary>Zeile der SAP-Verrechnung (<see cref="RoundingOptions.LineKey"/>).</summary>
            public Tuple<bool, string, bool> Line;
            /// <summary>Rundungseinheit in Minuten (0 = aus).</summary>
            public int Unit;
            public bool Carried;
            public DateTime? CarriedFrom;
            public SapCarryReason CarryReason;
            public int BookingId;
            public Entry Copy() { return (Entry)MemberwiseClone(); }

            /// <summary>Markiert die Buchung als übertragen; Herkunft und Grund des ersten Übertrags bleiben erhalten.</summary>
            public Entry MarkCarried(DateTime date, SapCarryReason reason)
            {
                Carried = true;
                if (!CarriedFrom.HasValue)
                {
                    CarriedFrom = date;
                    CarryReason = reason;
                }
                return this;
            }
        }

        /// <summary>Überschuss im Speicher: Zeit, die ein paralleles externes Projekt gebucht hat, ohne dass sie in die Anwesenheit passt.</summary>
        private sealed class PoolItem
        {
            /// <summary>Das Projekt, dessen Buchung den Überschuss verursacht hat (läuft parallel zu einem anderen externen Projekt).</summary>
            public string Project;
            public int BookingId;
            public double Minutes;
            /// <summary>true = an dem Tag entstanden, der gerade berechnet wird.</summary>
            public bool IsNew;
        }

        /// <summary>
        /// Der Überschuss-Speicher. Jeder Überschuss kennt sein Projekt, denn gebucht wird die Zeit erst, wenn sie verrechnet oder
        /// der Tag um sie verlängert wird (am selben oder einem späteren Tag): dann steht sie in den Zeilen des Projekts an diesem
        /// Tag. Ältester Überschuss wird zuerst verbraucht.
        /// </summary>
        private sealed class SurplusPool
        {
            public readonly List<PoolItem> Items = new List<PoolItem>();

            public double Total { get { return Items.Sum(i => i.Minutes); } }

            public void Add(string project, int bookingId, double minutes)
            {
                Items.Add(new PoolItem { Project = project, BookingId = bookingId, Minutes = minutes, IsNew = true });
            }

            /// <summary>Entnimmt <paramref name="minutes"/> (ältester Überschuss zuerst) und gibt zurück, woraus sie bestanden.</summary>
            public List<PoolItem> Take(double minutes)
            {
                var taken = new List<PoolItem>();
                double left = minutes;
                while (left > Eps && Items.Count > 0)
                {
                    var item = Items[0];
                    if (item.Minutes <= left + Eps)
                    {
                        taken.Add(item);
                        left -= item.Minutes;
                        Items.RemoveAt(0);
                    }
                    else
                    {
                        taken.Add(new PoolItem { Project = item.Project, BookingId = item.BookingId, Minutes = left, IsNew = item.IsNew });
                        item.Minutes -= left;
                        left = 0;
                    }
                }
                return taken;
            }
        }

        /// <summary>Höchste Arbeitszeit eines Tages in Minuten; alles darüber wird auf den nächsten Tag gerechnet.</summary>
        public const int MaxDayMinutes = 600;

        /// <summary>Höchste Arbeitszeit pro Woche in Stunden, solange nichts anderes eingestellt ist.</summary>
        public const int DefaultMaxWeekHours = 48;

        /// <summary>Montag der Woche, in der <paramref name="day"/> liegt.</summary>
        public static DateTime WeekStart(DateTime day)
        {
            return day.Date.AddDays(-(((int)day.DayOfWeek + 6) % 7));
        }

        /// <summary>Was von den Wochenstunden je Woche schon verplant ist.</summary>
        private sealed class WeekBudget
        {
            private readonly int _maxMinutes;
            private readonly Dictionary<DateTime, int> _used = new Dictionary<DateTime, int>();

            public WeekBudget(int maxMinutes) { _maxMinutes = maxMinutes; }

            public int Remaining(DateTime day)
            {
                _used.TryGetValue(WeekStart(day), out var used);
                return Math.Max(0, _maxMinutes - used);
            }

            public void Add(DateTime day, int minutes)
            {
                var week = WeekStart(day);
                _used.TryGetValue(week, out var used);
                _used[week] = used + minutes;
            }
        }

        /// <summary>Gesetzlich nötige Pause: über 9 h 45 min, über 6 h 30 min, sonst keine.</summary>
        public static int RequiredBreakMinutes(int workMinutes)
        {
            return workMinutes > 540 ? 45 : workMinutes > 360 ? 30 : 0;
        }

        /// <summary>Ein Tag nach Anwendung der Grenzen: seine Buchungen (inkl. übernommener) und die Anpassungen.</summary>
        private sealed class DayPlan
        {
            public DateTime Date;
            /// <summary>Höchste Arbeitszeit dieses Tages (Tagesgrenze oder Rest der Wochenstunden).</summary>
            public int LimitMin;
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
            /// <summary>Zeit wurde auf den nächsten Tag geschoben, damit die Zeilen volle Rundungseinheiten bleiben.</summary>
            public bool Trimmed;
            /// <summary>Beim Runden der Tagessumme (nach der Berechnung des Tages) auf den nächsten Tag verschobene Zeit.</summary>
            public List<Entry> Deferred = new List<Entry>();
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
        private static List<Entry> SplitAt(List<Entry> entries, int cut, DateTime date, SapCarryReason reason, out List<Entry> remainder)
        {
            var kept = new List<Entry>();
            remainder = new List<Entry>();
            foreach (var e in entries)
            {
                if (e.StartMin >= cut)
                {
                    remainder.Add(e.Copy().MarkCarried(date, reason));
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
                    remainder.Add(tail.MarkCarried(date, reason));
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
        /// Nur bei Rundung je Buchung: Bringt die Zeilen eines Tages, auf den Übertrag kommt oder von dem Zeit weggeht, wieder auf
        /// volle Rundungseinheiten. Die Summe aus eigener Zeit und Übertrag wird aufgerundet, wenn das noch in die Grenze des Tages passt. Sonst wird sie
        /// abgerundet, und der Rest wandert vor die übrige wartende Zeit (<paramref name="rest"/>) auf den nächsten Tag.
        /// Ob Zeit verschoben wurde, ist der Rückgabewert.
        /// </summary>
        private static bool RoundLines(List<Entry> kept, List<Entry> rest, int limit, DateTime date, SapCarryReason reason)
        {
            var lines = kept.Where(e => e.Unit > 0)
                .GroupBy(e => e.Line)
                .Where(g => g.Any(e => e.Carried) || rest.Any(r => r.Unit > 0 && r.Line.Equals(g.Key)))
                .Select(g => g.ToList())
                // Zeilen mit wenig Übertrag zuerst: Bei den übrigen lässt sich eher noch etwas verschieben
                .OrderBy(g => g.Where(e => e.Carried).Sum(e => e.EndMin - e.StartMin))
                .ToList();
            if (lines.Count == 0) return false;

            int cursor = rest.Count > 0 ? rest.Min(e => e.StartMin) : kept.Max(e => e.EndMin);
            bool moved = false;
            foreach (var line in lines)
            {
                int unit = line.Max(e => e.Unit);
                int sum = line.Sum(e => e.EndMin - e.StartMin);
                int add = RoundingOptions.AddedMinutes(sum, unit);
                if (add == 0) continue;

                if (Coverage(kept) + add <= limit)
                {
                    int dayEnd = kept.Max(e => e.EndMin);
                    var last = line.OrderByDescending(e => e.EndMin).First();
                    if (last.EndMin == dayEnd) last.EndMin += add;
                    else
                    {
                        // Hinten anhängen, damit die Aufrundung nicht parallel zu anderen Buchungen läuft
                        var padding = last.Copy();
                        padding.StartMin = padding.RealEndMin = dayEnd;
                        padding.EndMin = dayEnd + add;
                        kept.Add(padding);
                    }
                    continue;
                }

                int excess = unit - add;
                foreach (var e in line.OrderByDescending(x => x.EndMin))
                {
                    int take = Math.Min(excess, e.EndMin - e.StartMin);
                    if (take <= 0) continue;
                    int newEnd = e.EndMin - take;
                    var piece = e.Copy().MarkCarried(date, reason);
                    cursor -= take;
                    piece.StartMin = cursor;
                    piece.EndMin = cursor + take;
                    piece.RealEndMin = cursor + Math.Max(0, e.RealEndMin - newEnd);
                    rest.Add(piece);
                    e.EndMin = newEnd;
                    e.RealEndMin = Math.Min(e.RealEndMin, newEnd);
                    excess -= take;
                    moved = true;
                    if (excess == 0) break;
                }
            }
            kept.RemoveAll(e => e.EndMin <= e.StartMin);
            return moved;
        }

        /// <summary>
        /// Wendet Tagesgrenze und Wochenstunden an: Arbeitet man an einem Tag mehr als <see cref="MaxDayMinutes"/> Minuten oder
        /// mehr, als von den Wochenstunden noch übrig ist, wird alles danach auf den nächsten Tag gerechnet (dort hinter die
        /// eigenen Buchungen, und dort gelten wieder dieselben Grenzen). Ist von den Wochenstunden nichts mehr übrig, wartet der
        /// ganze Tag wie ein freier Tag. Auf angepassten Tagen wird die nötige
        /// Pause ergänzt, soweit sie nicht gemacht wurde; Beginn und Ende verschieben sich entsprechend.
        /// Buchungen an Samstag, Sonntag, Feiertagen und Urlaubstagen werden nicht dort verrechnet: Sie gelten als übertragene
        /// Zeit und werden wie jeder Übertrag eingerechnet (inklusive Tagesgrenze und Pause).
        /// Übertragene Zeit kommt nur auf Tage, an denen eigene Buchungen vorliegen (und die kein Wochenende, Feiertag oder
        /// Urlaub sind): Sie wartet auf den nächsten solchen Tag, und reicht der Tag nicht (ist er schon bei 10 Stunden voll),
        /// wandert der Rest wieder zum nächsten. Es entstehen keine Tage, die nur aus übertragener Zeit bestehen; Zeit, hinter
        /// der kein solcher Tag mehr kommt, bleibt unverrechnet.
        /// <para>Bei Rundung je Buchung bleiben die Zeilen eines Tages mit Übertrag oder Schnitt volle Rundungseinheiten
        /// (<see cref="RoundLines"/>).</para>
        /// <para>Die Tage werden einzeln geliefert: Bevor der nächste geplant wird, muss der Aufrufer die Arbeitszeit des
        /// gelieferten Tages in <paramref name="weeks"/> eintragen und beim Runden verschobene Zeit in <see cref="DayPlan.Deferred"/>
        /// ablegen.</para>
        /// </summary>
        private static IEnumerable<DayPlan> PlanDays(Dictionary<DateTime, List<Entry>> byDay, DateTime? lastAllowedDay,
            Func<DateTime, bool> isNonWorkingDay, WeekBudget weeks, RoundingMode roundingMode)
        {
            var pending = new List<Entry>(); // Übertrag, der auf den nächsten Tag mit eigenen Buchungen wartet

            foreach (var date in byDay.Keys.OrderBy(d => d))
            {
                if (lastAllowedDay.HasValue && date > lastAllowedDay.Value) break;
                var own = byDay[date];

                // Samstag, Sonntag, Feiertage und Urlaub sind keine Verrechnungstage: Die Buchungen wandern wie übertragene Zeit
                // (in ihrer Reihenfolge, nach dem, was schon wartet) zum nächsten Tag mit eigenen Buchungen.
                bool blocked = date.DayOfWeek == DayOfWeek.Saturday || date.DayOfWeek == DayOfWeek.Sunday
                               || (isNonWorkingDay != null && isNonWorkingDay(date));
                if (blocked)
                {
                    pending = Append(pending, own.Select(e => e.Copy().MarkCarried(date, SapCarryReason.FreeDay)).ToList());
                    continue;
                }

                int limit = Math.Min(MaxDayMinutes, weeks.Remaining(date));
                var reason = limit < MaxDayMinutes ? SapCarryReason.WeekLimit : SapCarryReason.DayLimit;
                if (limit <= 0)
                {
                    pending = Append(pending, own.Select(e => e.Copy().MarkCarried(date, reason)).ToList());
                    continue;
                }

                var cin = pending;
                pending = new List<Entry>();

                var plan = new DayPlan
                {
                    Date = date,
                    LimitMin = limit,
                    HasOwn = true,
                    OwnStartMin = own.Min(x => x.StartMin),
                    OwnEndMin = own.Max(x => x.RealEndMin)
                };
                int n0 = Coverage(own);

                if (cin.Count == 0 && n0 <= limit)
                {
                    plan.Entries = own;
                    yield return plan;
                    pending = plan.Deferred;
                    continue;
                }

                List<Entry> remainder;
                if (n0 > limit)
                {
                    // Der Tag ist allein schon zu lang: Rest samt bereits übernommener Zeit wandert weiter
                    plan.Entries = SplitAt(own, CutPoint(own, limit), date, reason, out remainder);
                    plan.BreakHandled = true;
                    plan.TakenBreakMin = Gaps(plan.Entries);
                    if (roundingMode == RoundingMode.PerBooking)
                    {
                        plan.Trimmed = RoundLines(plan.Entries, remainder, limit, date, reason);
                    }
                    if (plan.Entries.Count == 0)
                    {
                        // Nicht einmal eine Rundungseinheit passt mehr hinein: Der ganze Tag wartet
                        pending = Append(cin, remainder);
                        continue;
                    }
                    plan.RequiredBreakMin = RequiredBreakMinutes(limit);
                    plan.AddedBreakMin = Math.Max(0, plan.RequiredBreakMin - plan.TakenBreakMin);
                    plan.TrailingBreakMin = plan.AddedBreakMin;
                    plan.AddedBreakStartMin = plan.Entries.Max(x => x.EndMin);
                    plan.CarriedOutMin = Coverage(remainder);
                    if (cin.Count > 0)
                    {
                        int anchor = remainder.Max(x => x.EndMin);
                        remainder.AddRange(Shift(cin, anchor - cin.Min(x => x.StartMin)));
                    }
                    pending = remainder;
                }
                else
                {
                    int c = Coverage(cin);
                    int netFinal = Math.Min(limit, n0 + c);
                    plan.BreakHandled = true;
                    plan.TakenBreakMin = Gaps(own);
                    plan.RequiredBreakMin = RequiredBreakMinutes(netFinal);
                    int b = Math.Max(0, plan.RequiredBreakMin - plan.TakenBreakMin);
                    int lastEnd = own.Max(x => x.EndMin);
                    plan.AddedBreakMin = b;
                    plan.AddedBreakStartMin = lastEnd;
                    var all = new List<Entry>(own);
                    all.AddRange(Shift(cin, lastEnd + b - cin.Min(x => x.StartMin)));
                    if (n0 + c > limit)
                    {
                        plan.Entries = SplitAt(all, CutPoint(all, limit), date, reason, out remainder);
                        // Füllen die eigenen Buchungen den Tag schon aus (genau seine Grenze), kommt von der übertragenen Zeit nichts mehr
                        // hinein: Alles wandert weiter, und die nötige Pause steht hinter dem Tagesende.
                        if (b > 0 && plan.Entries.Max(x => x.EndMin) <= lastEnd) plan.TrailingBreakMin = b;
                    }
                    else
                    {
                        plan.Entries = all;
                        remainder = new List<Entry>();
                    }
                    if (roundingMode == RoundingMode.PerBooking)
                    {
                        plan.Trimmed = RoundLines(plan.Entries, remainder, limit, date, reason);
                    }
                    plan.CarriedOutMin = Coverage(remainder);
                    pending = remainder;
                    plan.CarriedInMin = Coverage(plan.Entries.Where(e => e.Carried));
                    foreach (var f in plan.Entries.Where(e => e.Carried && e.CarriedFrom.HasValue).Select(e => e.CarriedFrom.Value).Distinct().OrderBy(x => x))
                        plan.CarriedInFrom.Add(f);
                }
                yield return plan;
                pending = Append(plan.Deferred, pending);
            }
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
        /// <param name="maxWeekHours">Höchste Arbeitszeit pro Woche (Montag bis Sonntag) in Stunden.</param>
        /// <param name="roundingMode">Ob die Tagessumme je Kostenträger oder jede Buchung aufgerundet wird.</param>
        public static SapMonthResult Calculate(IEnumerable<SapBookingInput> inputs, DateTime? month, Func<DateTime, bool> isNonWorkingDay,
            int maxWeekHours = DefaultMaxWeekHours, RoundingMode roundingMode = RoundingMode.DailyTotal)
        {
            var result = new SapMonthResult { MaxWeekMinutes = maxWeekHours * 60, RoundingMode = roundingMode };
            var weeks = new WeekBudget(result.MaxWeekMinutes);
            var monthProjects = new Dictionary<string, SapProjectResult>(StringComparer.OrdinalIgnoreCase);
            var pool = new SurplusPool();
            DateTime? poolMonth = null;

            var bookings = inputs.Where(x => x != null && x.EndMin > x.StartMin).ToList();
            // Die Tagessumme wird erst nach der Berechnung des Tages gerundet (RoundDay), die einzelne Buchung schon vorher
            bool dailyTotal = roundingMode == RoundingMode.DailyTotal;
            var added = dailyTotal
                ? new int[bookings.Count]
                : RoundingOptions.AddedMinutesPerBooking(
                    bookings.Select(x => new RoundingItem(x.Project, x.Carrier, x.IsExternal, x.Date, x.StartMin, x.EndMin - x.StartMin, x.RoundingMinutes)).ToList(),
                    roundingMode);
            var byDay = bookings
                .Select((x, i) => new { x.Date, Entry = ToEntry(x, added[i]) })
                .GroupBy(x => x.Date.Date)
                .ToDictionary(g => g.Key, g => g.Select(x => x.Entry).OrderBy(x => x.StartMin).ThenBy(x => x.EndMin).ToList());
            // Zeile und Rundungseinheit je Projekt (auch für Überschuss, dessen Projekt am Tag selbst nicht gebucht hat)
            var projectInfo = byDay.Values.SelectMany(x => x)
                .GroupBy(e => e.Project, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(e => e.Unit).First(), StringComparer.OrdinalIgnoreCase);

            DateTime? monthStart = month.HasValue ? new DateTime(month.Value.Year, month.Value.Month, 1) : (DateTime?)null;
            DateTime? monthEnd = monthStart.HasValue ? monthStart.Value.AddMonths(1).AddDays(-1) : (DateTime?)null;

            foreach (var plan in PlanDays(byDay, monthEnd, isNonWorkingDay, weeks, roundingMode))
            {
                // Auch die Tage vor dem Monat werden verrechnet, weil ein abgebauter Überschuss zu den Wochenstunden zählt.
                // Der Speicher gilt je Kalendermonat, sie geben also nichts davon an den Monat weiter.
                var planMonth = new DateTime(plan.Date.Year, plan.Date.Month, 1);
                if (monthStart.HasValue && poolMonth != planMonth)
                {
                    pool = new SurplusPool();
                    poolMonth = planMonth;
                }

                var entries = plan.Entries.OrderBy(x => x.StartMin).ThenBy(x => x.EndMin).ToList();
                var day = ComputeDay(plan, entries, pool);
                ExtendBySurplus(plan, entries, day, pool);
                var timeline = entries;
                bool rounded = dailyTotal && RoundDay(plan, entries, day, projectInfo);
                if (rounded) timeline = TimelineOf(day);
                FinishDay(plan, timeline, day, rounded);
                weeks.Add(plan.Date, Coverage(timeline) + (int)Math.Round(day.SurplusExtendedMin));

                // Überschuss dieses Tages, der übrig blieb (der Tag war voll), wird an diesem Tag nicht gebucht und einen Tag weitergetragen
                day.SurplusDeferredMin = pool.Items.Where(i => i.IsNew).Sum(i => i.Minutes);
                foreach (var item in pool.Items) item.IsNew = false;
                if (monthStart.HasValue && plan.Date < monthStart.Value) continue; // dient nur Übertrag und Wochenstunden
                // Nicht einmal eine Rundungseinheit passte mehr hinein: Der ganze Tag wartet auf den nächsten
                if (rounded && day.Segments.Count == 0 && day.SapTotalMin < 0.5) continue;

                result.Days.Add(day);
                result.LeftoverMin = pool.Total;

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
                    mp.SurplusDonatedMin += p.SurplusDonatedMin;
                    mp.SurplusBookedMin += p.SurplusBookedMin;
                }
            }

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
        /// Baut den Überschuss ab, der nach der Verrechnung mit interner Zeit noch im Speicher liegt: Der Tag wird um ihn verlängert
        /// (<see cref="SapDayResult.SurplusExtendedMin"/>), soweit er danach nicht mehr Arbeit hat als seine Grenze
        /// (<see cref="SapDayResult.LimitMin"/>). Was nicht mehr hineinpasst (Tag oder Woche voll), bleibt im Speicher und wird einen
        /// Tag weitergetragen: Der nächste Tag mit eigenen Buchungen verrechnet ihn zuerst mit freier interner Zeit und verlängert
        /// sich um den Rest.
        /// </summary>
        private static void ExtendBySurplus(DayPlan plan, List<Entry> entries, SapDayResult day, SurplusPool pool)
        {
            // Wurde Zeit verschoben, um volle Einheiten zu buchen, bleibt die Lücke frei: Überschuss füllte sie sonst krumm auf
            int surplusExt = plan.Trimmed ? 0 : SurplusExtension(entries, plan.LimitMin, pool.Total);
            if (surplusExt <= 0) return;
            BookReleased(day, pool.Take(surplusExt));  // die verlängerte Zeit wird im SAP auf die Verursacher gebucht
            day.PoolEndMin = pool.Total;
            day.SurplusExtendedMin = surplusExt;
        }

        /// <summary>Eine Zeile der SAP-Verrechnung mit Rundung an einem Tag.</summary>
        private sealed class OpenLine
        {
            public List<SapProjectResult> Projects;
            public int Unit;
            public bool IsExternal => Projects[0].IsExternal;
            public int Minutes => (int)Math.Round(Projects.Sum(p => p.BookedMin));
            public int Rest => Minutes % Unit;
        }

        /// <summary>Gebuchte interne Zeit, die aufgerundete externe Zeit abdeckt.</summary>
        private sealed class Cover
        {
            public SapSegment Segment;
            public int Minutes;
            /// <summary>true = vom Anfang des Abschnitts her (die externe Buchung liegt davor), sonst von seinem Ende her.</summary>
            public bool FromStart;
        }

        /// <summary>
        /// Die zu buchende interne Zeit, die eine externe Zeile mit ihrer Aufrundung abdecken kann (höchstens
        /// <paramref name="max"/> Minuten): der Rest interner Buchungen, neben denen eine externe Buchung der Zeile lief.
        /// Getrennt gearbeitete interne Zeit gehört nicht dazu.
        /// </summary>
        private static List<Cover> CoverableBy(List<Entry> entries, SapDayResult day, OpenLine line, int max)
        {
            var result = new List<Cover>();
            if (!line.IsExternal) return result;
            var external = entries.Where(e => line.Projects.Any(p => Same(p.Project, e.Project))).ToList();
            foreach (var s in day.Segments.Where(s => s.Kind == SapSegmentKind.InternalBooked && !s.IsRounding).OrderBy(s => s.StartMin))
            {
                if (max <= 0) break;
                var beside = external.FirstOrDefault(x => entries.Any(i => !i.IsExternal && Same(i.Project, s.Project)
                    && i.StartMin <= s.StartMin && i.EndMin >= s.EndMin && x.StartMin < i.EndMin && x.EndMin > i.StartMin));
                if (beside == null) continue;
                int take = (int)Math.Round(Math.Min(max, s.EndMin - s.StartMin));
                if (take <= 0) continue;
                result.Add(new Cover { Segment = s, Minutes = take, FromStart = beside.EndMin <= s.StartMin });
                max -= take;
            }
            return result;
        }

        /// <summary>Um wie viel die vollen Einheiten aller Zeilen sinken (≤ 0), wenn diese interne Zeit entfällt.</summary>
        private static int FloorChange(List<OpenLine> open, List<Cover> covers)
        {
            int change = 0;
            foreach (var group in covers.GroupBy(c => open.FirstOrDefault(l => l.Projects.Any(p => Same(p.Project, c.Segment.Project)))))
            {
                int minutes = group.Sum(c => c.Minutes);
                var line = group.Key;
                // Ohne Rundung zählt jede Minute, sonst nur die vollen Einheiten
                if (line == null) change -= minutes;
                else change += (line.Minutes - minutes) / line.Unit * line.Unit - (line.Minutes - line.Rest);
            }
            return change;
        }

        /// <summary>Die interne Zeit entfällt, an ihrer Stelle steht parallel die aufgerundete externe Zeit.</summary>
        private static void ApplyCover(SapDayResult day, Cover cover, SapSegment external)
        {
            var s = cover.Segment;
            double from = cover.FromStart ? s.StartMin : s.EndMin - cover.Minutes;
            double to = from + cover.Minutes;
            if (s.EndMin - s.StartMin > cover.Minutes + Eps)
            {
                if (cover.FromStart) s.StartMin = to;
                else s.EndMin = from;
                day.Segments.Add(new SapSegment
                {
                    Project = s.Project, Lane = s.Lane, StartMin = from, EndMin = to, Kind = SapSegmentKind.InternalCoveredByExternal,
                    IsCarried = s.IsCarried, CarriedFrom = s.CarriedFrom, CarryReason = s.CarryReason
                });
            }
            else s.Kind = SapSegmentKind.InternalCoveredByExternal;

            var project = day.Projects.First(p => Same(p.Project, s.Project));
            project.BookedMin -= cover.Minutes;
            project.CoveredByExternalMin += cover.Minutes;
            day.InternalBookedMin -= cover.Minutes;
            day.CoveredByExternalMin += cover.Minutes;
            day.Segments.Add(new SapSegment
            {
                Project = external.Project, Lane = external.Lane, StartMin = from, EndMin = to,
                Kind = SapSegmentKind.External, IsRounding = true
            });
        }

        /// <summary>
        /// Rundet am Ende des Tages je Kostenträger und Typ die Summe dessen, was an diesem Tag zu buchen ist (eigene Zeit,
        /// Übertrag und abgebauter Überschuss). Der Tag bleibt in seiner Grenze: Jede Zeile behält ihre vollen Einheiten, die
        /// Zeilen mit der meisten Zeit werden zuerst aufgerundet, solange noch eine Einheit hineinpasst. Bei den übrigen wandert
        /// der Rest auf den nächsten Arbeitstag (<see cref="DayPlan.Deferred"/>). Aufgerundete externe Zeit deckt parallel
        /// gelaufene interne Zeit ab (<see cref="CoverableBy"/>). Rückgabe: ob etwas geändert wurde.
        /// </summary>
        private static bool RoundDay(DayPlan plan, List<Entry> entries, SapDayResult day, Dictionary<string, Entry> projectInfo)
        {
            // Projekte ohne Rundung zählen auch auf demselben Kostenträger nicht zur Summe
            var open = day.Projects
                .Where(p => projectInfo[p.Project].Unit > 0)
                .GroupBy(p => projectInfo[p.Project].Line)
                .Select(g => new OpenLine
                {
                    Projects = g.ToList(),
                    Unit = g.Max(p => projectInfo[p.Project].Unit)
                })
                .ToList();
            if (open.All(l => l.Rest == 0)) return false;

            // Zuerst zählen überall nur die vollen Einheiten, dann wird verteilt, was bis zur Grenze noch frei ist. Externe
            // Zeilen, die interne Zeit abdecken können, kommen zuerst: Das Abdecken ändert die internen Summen.
            int total = (int)Math.Round(day.SapTotalMin) - open.Sum(l => l.Rest);
            var ordered = open
                .OrderByDescending(l => l.Rest != 0 && CoverableBy(entries, day, l, l.Unit - l.Rest).Count > 0)
                .ThenByDescending(l => l.Minutes)
                .ThenBy(l => entries.Where(e => l.Projects.Any(p => Same(p.Project, e.Project))).Select(e => e.StartMin).DefaultIfEmpty(int.MaxValue).Min())
                .ThenBy(l => l.Projects[0].Project, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            var up = new List<Tuple<OpenLine, List<Cover>>>();
            var down = new List<OpenLine>();
            foreach (var line in ordered)
            {
                if (line.Rest == 0) continue;
                var covers = CoverableBy(entries, day, line, line.Unit - line.Rest);
                int change = FloorChange(open, covers);
                if (total + line.Unit + change <= plan.LimitMin)
                {
                    total += line.Unit + change;
                    var segment = day.Segments.LastOrDefault(s => !s.IsRounding && line.Projects.Any(p => Same(p.Project, s.Project)));
                    foreach (var cover in covers)
                        ApplyCover(day, cover, segment);
                    up.Add(Tuple.Create(line, covers));
                }
                else down.Add(line);
            }

            var reason = plan.LimitMin < MaxDayMinutes ? SapCarryReason.WeekLimit : SapCarryReason.DayLimit;
            foreach (var line in down)
                Defer(plan, entries, day, line, projectInfo, reason);

            // Die Zeitleiste wird dabei nie länger als die Grenze des Tages (abgedeckte Zeit zählt zur Anwesenheit, wird aber
            // nicht gebucht: dann kann vor der gebuchten Zeit die Anwesenheit an die Grenze stoßen)
            int toPlace = (int)Math.Round(Math.Max(0, plan.LimitMin - Coverage(TimelineOf(day)) - day.SurplusExtendedMin));
            foreach (var item in up)
            {
                var line = item.Item1;
                int add = line.Unit - line.Rest;
                var last = day.Segments
                    .Where(s => !s.IsRounding && line.Projects.Any(p => Same(p.Project, s.Project)))
                    .OrderByDescending(s => IsBookedSegment(s))
                    .ThenByDescending(s => s.EndMin)
                    .FirstOrDefault();
                var project = line.Projects.FirstOrDefault(p => last != null && Same(p.Project, last.Project))
                              ?? line.Projects.OrderByDescending(p => p.BookedMin).First();
                Change(day, project, add);
                project.RoundedUpMin += add;
                day.RoundedUpMin += add;

                // Was interne Zeit abdeckt, liegt schon parallel zu ihr auf der Zeitleiste
                int place = Math.Min(add - item.Item2.Sum(c => c.Minutes), toPlace);
                toPlace -= place;
                if (place > 0 && last != null)
                    PlaceRounding(plan, day, last, project, place);
            }
            return true;
        }

        private static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        private static bool IsBookedSegment(SapSegment s)
        {
            return s.Kind == SapSegmentKind.InternalBooked || (s.Kind == SapSegmentKind.External && !s.IsDonated);
        }

        /// <summary>Verändert die zu buchende Zeit eines Projekts und die Summen des Tages um <paramref name="minutes"/>.</summary>
        private static void Change(SapDayResult day, SapProjectResult project, double minutes)
        {
            project.BookedMin += minutes;
            project.GrossMin = Math.Max(0, project.GrossMin + minutes);
            day.GrossMin = Math.Max(0, day.GrossMin + minutes);
            if (project.IsExternal) day.ExternalMin += minutes;
            else
            {
                day.InternalBookedMin += minutes;
                day.InternalGrossMin = Math.Max(0, day.InternalGrossMin + minutes);
            }
        }

        /// <summary>
        /// Nimmt den Rest einer Zeile vom Tag: die zuletzt gebuchte Zeit (zuerst solche, die nicht parallel zu anderem lief),
        /// und legt sie als übertragene Zeit für den nächsten Arbeitstag bereit.
        /// </summary>
        private static void Defer(DayPlan plan, List<Entry> entries, SapDayResult day, OpenLine line,
            Dictionary<string, Entry> projectInfo, SapCarryReason reason)
        {
            int left = line.Rest;
            while (left > 0)
            {
                var segment = day.Segments
                    .Where(s => IsBookedSegment(s) && s.EndMin - s.StartMin > Eps && line.Projects.Any(p => Same(p.Project, s.Project)))
                    .OrderByDescending(s => IsExclusive(day, s, Math.Min(left, s.EndMin - s.StartMin)))
                    .ThenByDescending(s => s.EndMin)
                    .FirstOrDefault();
                if (segment == null) break;

                int take = (int)Math.Round(Math.Min(left, segment.EndMin - segment.StartMin));
                if (take <= 0) break;
                bool exclusive = IsExclusive(day, segment, take);
                double end = segment.EndMin;
                segment.EndMin -= take;
                if (segment.EndMin - segment.StartMin < Eps) day.Segments.Remove(segment);
                // Keine Lücke lassen (sie zählte sonst als Pause): alles danach rückt auf
                if (exclusive) ShiftFrom(day, end, -take);

                var project = line.Projects.First(p => Same(p.Project, segment.Project));
                Change(day, project, -take);
                AddDeferred(plan, entries, projectInfo, project, take, reason);
                left -= take;
            }

            // Zeit ohne eigenen Abschnitt: am Tag gebuchter Überschuss
            foreach (var project in line.Projects.OrderByDescending(p => p.SurplusBookedMin))
            {
                int take = (int)Math.Round(Math.Min(left, project.BookedMin));
                if (take <= 0) continue;
                Change(day, project, -take);
                project.SurplusBookedMin = Math.Max(0, project.SurplusBookedMin - take);
                day.SurplusExtendedMin = Math.Max(0, day.SurplusExtendedMin - take);
                AddDeferred(plan, entries, projectInfo, project, take, reason);
                left -= take;
            }
        }

        private static void AddDeferred(DayPlan plan, List<Entry> entries, Dictionary<string, Entry> projectInfo,
            SapProjectResult project, int minutes, SapCarryReason reason)
        {
            project.DeferredMin += minutes;
            plan.CarriedOutMin += minutes;
            var source = entries.Where(e => Same(e.Project, project.Project)).OrderByDescending(e => e.EndMin).FirstOrDefault()
                         ?? projectInfo[project.Project];
            var piece = source.Copy().MarkCarried(plan.Date, reason);
            piece.StartMin = plan.Deferred.Count == 0 ? source.StartMin : plan.Deferred.Max(e => e.EndMin);
            piece.EndMin = piece.RealEndMin = piece.StartMin + minutes;
            plan.Deferred.Add(piece);
        }

        private static bool IsExclusive(SapDayResult day, SapSegment segment, double minutes)
        {
            double from = segment.EndMin - minutes;
            return !day.Segments.Any(o => o != segment && o.StartMin < segment.EndMin - Eps && o.EndMin > from + Eps);
        }

        /// <summary>Verschiebt alles, was ab <paramref name="from"/> auf der Zeitleiste liegt.</summary>
        private static void ShiftFrom(SapDayResult day, double from, double delta)
        {
            foreach (var s in day.Segments.Where(s => s.StartMin >= from - Eps))
            {
                s.StartMin += delta;
                s.EndMin += delta;
            }
            foreach (var s in day.SurplusSpans.Where(s => s.StartMin >= from - Eps))
            {
                s.StartMin += delta;
                s.EndMin += delta;
            }
            foreach (var b in day.AddedBreakSpans.Where(b => b.StartMin >= from - Eps))
                b.StartMin += delta;
            if (day.AddedBreakSpans.Count > 0)
                day.AddedBreakStartMin = day.AddedBreakSpans[0].StartMin;
        }

        /// <summary>
        /// Legt aufgerundete Zeit auf die Zeitleiste: in die freie Zeit nach der letzten Buchung der Zeile, auf Tagen mit
        /// Übertrag oder Schnitt ans Ende des Tages (eine ergänzte Pause dahinter rückt mit).
        /// </summary>
        private static void PlaceRounding(DayPlan plan, SapDayResult day, SapSegment last, SapProjectResult project, int minutes)
        {
            bool atDayEnd = plan.BreakHandled || plan.Deferred.Count > 0;
            double from = atDayEnd ? day.Segments.Max(s => s.EndMin) : last.EndMin;
            if (atDayEnd) ShiftFrom(day, from, minutes);

            double left = minutes;
            while (left > Eps)
            {
                var busy = day.Segments.Where(s => s.StartMin <= from + Eps && s.EndMin > from + Eps).ToList();
                if (busy.Count > 0)
                {
                    from = busy.Max(s => s.EndMin);
                    continue;
                }
                double next = day.Segments.Where(s => s.StartMin > from + Eps).Select(s => s.StartMin).DefaultIfEmpty(double.MaxValue).Min();
                double piece = Math.Min(left, next - from);
                day.Segments.Add(new SapSegment
                {
                    Project = project.Project,
                    Lane = last.Lane,
                    StartMin = from,
                    EndMin = from + piece,
                    Kind = project.IsExternal ? SapSegmentKind.External : SapSegmentKind.InternalBooked,
                    IsRounding = true
                });
                from += piece;
                left -= piece;
            }
        }

        /// <summary>Die belegte Zeit eines Tages nach dem Runden, aus seinen Abschnitten (in deren Reihenfolge).</summary>
        private static List<Entry> TimelineOf(SapDayResult day)
        {
            return day.Segments.Select(s =>
            {
                int start = (int)Math.Round(s.StartMin), end = (int)Math.Round(s.EndMin);
                return new Entry { StartMin = start, EndMin = end, RealEndMin = s.IsRounding ? start : end };
            }).ToList();
        }

        /// <summary>
        /// Schließt den Tag ab. Man kann an einem Tag nicht mehr buchen, als man anwesend war: Aufgerundete Zeit, die hinter die
        /// reale Arbeitszeit (in Lücken oder hinter die letzte Buchung) ragt und im SAP tatsächlich gebucht werden muss, verlängert
        /// den Tag (<see cref="SapDayResult.RoundingExtendedMin"/>), ebenso abgebauter Überschuss. Ist der Tag dadurch länger als
        /// die gemachte Pause erlaubt, wird die nötige Pause ergänzt (wie auf Tagen mit Übertrag).
        /// </summary>
        private static void FinishDay(DayPlan plan, List<Entry> entries, SapDayResult day, bool rounded)
        {
            bool moved = plan.Deferred.Count > 0;
            if (rounded)
            {
                // Nur wirklich gearbeitete Abschnitte: aufgerundete haben keine reale Dauer
                day.LastEndMin = entries.Where(x => x.RealEndMin > x.StartMin).Select(x => x.RealEndMin).DefaultIfEmpty(day.FirstStartMin).Max() + plan.TrailingBreakMin;
                day.DisplayEndMin = (entries.Count == 0 ? day.FirstStartMin : entries.Max(x => x.EndMin)) + plan.TrailingBreakMin;
            }
            if (moved)
            {
                var carried = day.Segments.Where(s => s.IsCarried && s.CarriedFrom.HasValue).ToList();
                day.CarriedInMin = Coverage(TimelineOf(day).Where((e, i) => day.Segments[i].IsCarried));
                day.CarriedInFrom.Clear();
                day.CarriedInFrom.AddRange(carried.Select(s => s.CarriedFrom.Value).Distinct().OrderBy(x => x));
                day.CarriedOutMin = plan.CarriedOutMin;
            }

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

            int surplusExt = (int)Math.Round(day.SurplusExtendedMin);
            if (surplusExt > 0)
            {
                day.SurplusExtendedStartMin = sapEnd;
                sapEnd += surplusExt;
            }

            // Auf Tagen ohne Übertrag wird die Pause erst durch eine Verlängerung oder verschobene Zeit geprüft; auf Tagen mit
            // Übertrag war sie schon geplant und muss nur nachgezogen werden, wenn der Tag danach noch länger wurde.
            if (plan.BreakHandled ? (surplusExt > 0 || rounded) : (ext > 0 || surplusExt > 0 || moved))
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
        /// Wie viele Minuten Überschuss durch Verlängerung des Tages abgebaut werden: der Überschuss, der nach der Verrechnung mit
        /// interner Zeit noch im Speicher ist, begrenzt durch die Arbeitszeit, die der Tag bis zu seiner Grenze noch aufnimmt (die
        /// Pause zählt nicht mit). Das ist der Überschuss dieses Tages und der, der an einem früheren Tag nicht mehr hineinpasste
        /// (Tag oder Woche waren schon voll): Er wird zum nächsten Tag mit eigenen Buchungen weitergetragen. Der Speicher ist nach
        /// jedem Tag, der noch Platz hatte, leer; was darin liegt, ist also immer solcher weitergetragener Überschuss.
        /// </summary>
        private static int SurplusExtension(List<Entry> entries, int limit, double pool)
        {
            double open = pool;
            if (open < 1 - Eps) return 0;
            int room = limit - Coverage(entries);
            if (room <= 0) return 0;
            return (int)Math.Min(Math.Floor(open + Eps), room);
        }

        /// <summary>
        /// Bucht verbrauchten Überschuss an diesem Tag: Er steht in den Zeilen seines Projekts (BookedMin, ExternalMin des Tages).
        /// Stammt er von einem früheren Tag, kommt dessen Buchung zu den Buchungen des Tages dazu und das Projekt ggf. neu in die Zeilen.
        /// </summary>
        private static void BookReleased(SapDayResult day, IEnumerable<PoolItem> items)
        {
            foreach (var item in items)
            {
                var p = day.Projects.FirstOrDefault(x => string.Equals(x.Project, item.Project, StringComparison.OrdinalIgnoreCase));
                if (p == null)
                {
                    p = new SapProjectResult { Project = item.Project, IsExternal = true };
                    day.Projects.Add(p);
                }
                p.BookedMin += item.Minutes;
                p.SurplusBookedMin += item.Minutes;
                day.ExternalMin += item.Minutes;
                if (!item.IsNew) day.SurplusReleasedMin += item.Minutes;
                if (item.BookingId != 0 && !day.BookingIds.Contains(item.BookingId)) day.BookingIds.Add(item.BookingId);
            }
            day.Projects.Sort((x, y) =>
            {
                int c = y.IsExternal.CompareTo(x.IsExternal);
                return c != 0 ? c : StringComparer.CurrentCultureIgnoreCase.Compare(x.Project, y.Project);
            });
        }

        /// <summary>Verrechnet einen Tag (Zerlegung in Abschnitte, Abdeckung, Überschuss-Speicher). <paramref name="pool"/> ist Ein- und Ausgabe.</summary>
        private static SapDayResult ComputeDay(DayPlan plan, List<Entry> entries, SurplusPool pool)
        {
            var day = new SapDayResult
            {
                Date = plan.Date,
                LimitMin = plan.LimitMin,
                FirstStartMin = entries.Min(x => x.StartMin),
                LastEndMin = entries.Max(x => x.RealEndMin) + plan.TrailingBreakMin,
                DisplayEndMin = entries.Max(x => x.EndMin) + plan.TrailingBreakMin,
                HasOwnBookings = plan.HasOwn,
                OwnStartMin = plan.OwnStartMin,
                OwnEndMin = plan.OwnEndMin,
                PoolStartMin = pool.Total,
                CarriedInMin = plan.CarriedInMin,
                CarriedOutMin = plan.CarriedOutMin,
                AddedBreakMin = plan.AddedBreakMin,
                AddedBreakStartMin = plan.AddedBreakStartMin,
                RequiredBreakMin = plan.RequiredBreakMin,
                TakenBreakMin = plan.TakenBreakMin
            };
            day.CarriedInFrom.AddRange(plan.CarriedInFrom);
            day.BookingIds.AddRange(entries.Where(e => e.BookingId != 0).Select(e => e.BookingId).Distinct());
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
                if (!e.IsExternal) day.InternalGrossMin += len; // die gebuchte externe Zeit (ExternalMin) ergibt sich unten aus den Abschnitten
            }

            var released = new List<PoolItem>(); // Überschuss, der an diesem Tag mit interner Zeit verrechnet wird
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

                // Laufen mehrere externe Projekte parallel, trägt eins die reale Zeit (das mit den meisten Tagesstunden, bei Gleichstand
                // das früher begonnene, dann das alphabetisch erste). Die Zeit der übrigen ist Überschuss: Sie wird nicht jetzt gebucht,
                // sondern erst, wenn sie mit interner Zeit verrechnet oder der Tag um sie verlängert wird (am selben oder einem späteren Tag).
                int carrier = ext.Count == 0 ? -1 : ext
                    .OrderByDescending(k => projects[entries[k].Project].GrossMin)
                    .ThenBy(k => entries[k].StartMin)
                    .ThenBy(k => entries[k].Project, StringComparer.CurrentCultureIgnoreCase)
                    .First();
                foreach (var k in ext)
                {
                    if (k == carrier)
                    {
                        ProjectOf(entries[k]).BookedMin += len;
                        day.ExternalMin += len;
                    }
                    else
                    {
                        ProjectOf(entries[k]).SurplusDonatedMin += len;
                        pool.Add(entries[k].Project, entries[k].BookingId, len);
                        day.SurplusGeneratedMin += len;
                    }
                    int first = day.Segments.Count;
                    AddSegment(day, entries[k], laneOf[k], a, z, SapSegmentKind.External);
                    if (k != carrier)
                        for (int i = first; i < day.Segments.Count; i++) day.Segments[i].IsDonated = true;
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
                        day.SurplusSpans.Add(new SapSurplusSpan { StartMin = a, EndMin = z, Minutes = surplus });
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
                    double absorbed = Math.Min(pool.Total, demand);
                    released.AddRange(pool.Take(absorbed));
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

            day.PoolEndMin = pool.Total;
            day.Projects.AddRange(projects.Values
                .OrderByDescending(p => p.IsExternal)
                .ThenBy(p => p.Project, StringComparer.CurrentCultureIgnoreCase));
            BookReleased(day, released);
            return day;
        }

        private static Entry ToEntry(SapBookingInput x, int addedMin)
        {
            return new Entry
            {
                Project = x.Project,
                IsExternal = x.IsExternal,
                BookingId = x.BookingId,
                Line = RoundingOptions.LineKey(x.Project, x.Carrier, x.IsExternal),
                Unit = RoundingOptions.Normalize(x.RoundingMinutes),
                StartMin = x.StartMin,
                RealEndMin = x.EndMin,
                EndMin = x.EndMin + addedMin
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
                day.Segments[i].CarryReason = e.CarryReason;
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
