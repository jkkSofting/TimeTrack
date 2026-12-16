using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Zeitmanagement.Helpers;
using Zeitmanagement.MVVM;

namespace Zeitmanagement.ViewModel
{
    /// <summary>
    /// Zeigt pro Monat, welche Zeiten im SAP tatsächlich gebucht werden müssen: externe Projekte decken
    /// parallele interne Projekte ab, überschüssige externe Zeit wird bis Monatsende gespeichert und mit
    /// späteren freien internen Zeiten verrechnet. Der Rest sind Überstunden. Die Rechenregeln stehen
    /// in <see cref="SapBookingCalculator"/>.
    /// </summary>
    internal sealed class SapBookingViewModel : BaseViewModel
    {
        private const double TimelineWidth = 1000.0;
        private const double LaneHeight = 18.0;
        private const double SurplusTrackHeight = 8.0;

        /// <summary>
        /// So viele Tage vor dem Monat werden mitgelesen, damit Zeit, die aus dem Vormonat übertragen wird (über die
        /// Tagesgrenze von 10 Stunden oder die Wochenstunden hinaus oder von Wochenenden, Feiertagen und Urlaub), auch am Monatsanfang richtig
        /// ankommt. Fünf Wochen decken auch längeren Urlaub um den Monatswechsel ab.
        /// </summary>
        internal const int CarryLookbackDays = 35;

        /// <summary>Erster Tag, der für die Verrechnung eines Monats gelesen wird: ein Montag, damit keine Woche angeschnitten ist.</summary>
        internal static DateTime CarryStart(DateTime firstOfMonth) => SapBookingCalculator.WeekStart(firstOfMonth.AddDays(-CarryLookbackDays));

        // Farben aus der Kategoriepalette des aktuellen Themes; die Legende der View nutzt
        // dieselben Schlüssel (Theme.Data0..4, Theme.DataNeutral).
        private static Brush ExternalBrush => ThemeManager.GetBrush("Theme.Data0");
        private static Brush InternalBookedBrush => ThemeManager.GetBrush("Theme.Data1");
        private static Brush CoveredExternalBrush => ThemeManager.GetBrush("Theme.Data2");
        private static Brush CoveredSurplusBrush => ThemeManager.GetBrush("Theme.Data3");
        private static Brush SurplusBrush => ThemeManager.GetBrush("Theme.Data4");
        private static Brush DiscardedBrush => ThemeManager.GetBrush("Theme.DataNeutral");
        private static Brush RoundedBrush => ThemeManager.GetBrush("Theme.Data5");

        // Neutrale Markierung (Gesamtwerte) in der Textfarbe des aktuellen Themes.
        private static Brush TextBrush => ThemeManager.GetBrush("Theme.Text");

        private DateTime _month = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);

        public DateTime ReferenceDate
        {
            get => _month;
            set
            {
                var m = new DateTime(value.Year, value.Month, 1);
                if (m == _month) return;
                _month = m;
                RaisePropertyChanged();
                Refresh();
            }
        }

        /// <summary>
        /// Zuletzt gesehene vertikale Scrollposition der Seite. Die View wird bei jedem Seitenwechsel neu
        /// erzeugt, das ViewModel bleibt bestehen und merkt sich deshalb die Position.
        /// </summary>
        public double ScrollOffset { get; set; }

        private string _rangeLabel;
        public string RangeLabel { get => _rangeLabel; private set => SetProperty(ref _rangeLabel, value); }

        private string _statusNote;
        /// <summary>Hinweis unter den Kennzahlen (leer, wenn nichts zu sagen ist).</summary>
        public string StatusNote { get => _statusNote; private set => SetProperty(ref _statusNote, value); }

        private bool _hasDays;
        public bool HasDays { get => _hasDays; private set => SetProperty(ref _hasDays, value); }

        private bool _noExternalProjects;
        /// <summary>True, wenn im Monat gebucht wurde, aber kein Projekt als extern markiert ist.</summary>
        public bool NoExternalProjects { get => _noExternalProjects; private set => SetProperty(ref _noExternalProjects, value); }

        public ObservableCollection<SapDayVM> Days { get; } = new ObservableCollection<SapDayVM>();
        public ObservableCollection<SapKpiVM> Kpis { get; } = new ObservableCollection<SapKpiVM>();
        public ObservableCollection<SapProjectRowVM> MonthProjects { get; } = new ObservableCollection<SapProjectRowVM>();

        private bool _showOverview = Properties.Settings.Default.SapShowOverview;
        /// <summary>Kennzahlen, Legende und Monatssumme über den Tageskarten; wird dauerhaft gemerkt.</summary>
        public bool ShowOverview
        {
            get => _showOverview;
            set
            {
                if (!SetProperty(ref _showOverview, value)) return;
                Properties.Settings.Default.SapShowOverview = value;
                Properties.Settings.Default.Save();
                RaisePropertyChanged(nameof(OverviewToggleText));
            }
        }

        public string OverviewToggleText => _showOverview ? "Übersicht ausblenden" : "Übersicht einblenden";

        public DelegateCommand ToggleOverviewCommand { get; }

        public DelegateCommand PreviousCommand { get; }
        public DelegateCommand NextCommand { get; }
        public DelegateCommand TodayCommand { get; }

        /// <summary>Öffnet einen Tag in der Stundenbuchung (aus der Tageszeile heraus).</summary>
        private readonly Action<DateTime> _openDay;

        public SapBookingViewModel() : this(null) { }

        public SapBookingViewModel(Action<DateTime> openDay)
        {
            _openDay = openDay;
            PreviousCommand = new DelegateCommand(_ => ReferenceDate = _month.AddMonths(-1));
            NextCommand = new DelegateCommand(_ => ReferenceDate = _month.AddMonths(1));
            TodayCommand = new DelegateCommand(_ => ReferenceDate = DateTime.Today);
            ToggleOverviewCommand = new DelegateCommand(_ => ShowOverview = !ShowOverview);

            // Balkenfarben kommen aus dem Theme; erst neu zeichnen, wenn die Seite schon gezeigt wurde.
            ThemeManager.ThemeChanged += (s, e) =>
            {
                if (Days.Count > 0)
                    Refresh();
            };
        }

        public override void Refresh()
        {
            var db = MainViewModel.DbInstance;
            var first = _month;
            var last = first.AddMonths(1).AddDays(-1);
            RangeLabel = first.ToString("MMMM yyyy", CultureInfo.CurrentCulture);

            _projectToKtr.Clear();
            foreach (var p in db.GetProjects())
                _projectToKtr[p.Projektname] = p.Kostentraeger;

            var inputs = new List<SapBookingInput>();
            _projectRounding.Clear();
            _bookingTexts.Clear();
            foreach (var e in db.GetTimeEntriesBetween(CarryStart(first), last))
            {
                if (!TryParseMinutes(e.Startzeit, out var s) || !TryParseMinutes(e.Endzeit, out var en) || en <= s)
                    continue;
                inputs.Add(new SapBookingInput
                {
                    Date = e.Datum,
                    StartMin = s,
                    EndMin = en,
                    Project = e.Projektname,
                    Carrier = e.Projektname != null && _projectToKtr.TryGetValue(e.Projektname, out var ktr) ? ktr : null,
                    IsExternal = e.IstExtern,
                    RoundingMinutes = e.RundungMinuten,
                    BookingId = e.Id
                });
                _bookingTexts[e.Id] = new SapBookingText { Date = e.Datum, StartMin = s, EndMin = en, Project = e.Projektname, IsExternal = e.IstExtern, Text = e.Beschreibung };
                if (e.RundungMinuten > 0 && e.Projektname != null)
                    _projectRounding[e.Projektname] = e.RundungMinuten;
            }

            var result = SapBookingCalculator.Calculate(inputs, _month, db.GetWorkCalendar().IsNonWorkingDay, db.GetMaxWeekHours(),
                db.GetRoundingMode());

            HasDays = result.Days.Count > 0;
            NoExternalProjects = HasDays && result.Projects.All(p => !p.IsExternal);

            _booked = db.GetSapBooked(first, last);

            BuildDays(result);
            BuildKpis(result, last);

            MonthProjects.Clear();
            foreach (var row in ToKtrRows(result.Projects))
                MonthProjects.Add(row);
        }

        private void BuildKpis(SapMonthResult r, DateTime lastDayOfMonth)
        {
            bool monthOpen = DateTime.Today <= lastDayOfMonth;
            Kpis.Clear();
            Kpis.Add(new SapKpiVM("Arbeitszeit", Fmt(r.OwnSpanMin), "gebucht: erste bis letzte Buchung, je Tag", TextBrush));
            if (Math.Abs(r.SapSpanMin - r.OwnSpanMin) > 0.5)
                Kpis.Add(new SapKpiVM("Arbeitszeit im SAP", Fmt(r.SapSpanMin), "inkl. übertragener Zeit, ergänzter Pause, aufgerundeter Zeit und abgebautem Überschuss", TextBrush));
            if (r.RoundingExtendedMin > 0.5)
                Kpis.Add(new SapKpiVM("Tag verlängert", Fmt(r.RoundingExtendedMin), "aufgerundete Zeit, die im SAP gebucht werden muss: nicht mehr als anwesend", RoundedBrush));
            if (r.SurplusExtendedMin > 0.5)
                Kpis.Add(new SapKpiVM("Überschuss abgebaut", Fmt(r.SurplusExtendedMin), "durch Verlängerung des Tages im SAP (am selben oder nächsten Arbeitstag mit Buchungen): wird nicht zu Überstunden", SurplusBrush));
            if (r.RoundedUpMin > 0.5)
                Kpis.Add(new SapKpiVM("Aufgerundet", Fmt(r.RoundedUpMin), "durch die Rundung der Projekte dazugekommen", RoundedBrush));
            if (r.CarriedOutMin > 0.5)
                Kpis.Add(new SapKpiVM("Übertragen", Fmt(r.CarriedOutMin), $"über 10 h am Tag oder {r.MaxWeekMinutes / 60} h in der Woche: auf den nächsten Arbeitstag mit Buchungen gerechnet", TextBrush));
            Kpis.Add(new SapKpiVM("Extern", Fmt(r.ExternalMin), "vom Kunden bezahlt, wird voll gebucht", ExternalBrush));
            Kpis.Add(new SapKpiVM("Intern (Buchungen)", Fmt(r.InternalGrossMin), "alle internen Buchungen brutto", InternalBookedBrush));
            Kpis.Add(new SapKpiVM("Gedeckt durch Extern", Fmt(r.CoveredByExternalMin), "intern, parallel zu extern: entfällt", CoveredExternalBrush));
            Kpis.Add(new SapKpiVM("Gedeckt durch Speicher", Fmt(r.CoveredBySurplusMin), "intern, mit Überschuss verrechnet: entfällt", CoveredSurplusBrush));
            if (r.DiscardedMin > 0.5)
                Kpis.Add(new SapKpiVM("Verworfen", Fmt(r.DiscardedMin), "intern, parallel zu internem Projekt mit weniger Stunden: zählt nicht", DiscardedBrush));
            Kpis.Add(new SapKpiVM("Intern im SAP buchen", Fmt(r.InternalBookedMin), "Rest der internen Zeit", InternalBookedBrush));
            Kpis.Add(new SapKpiVM("Im SAP gesamt", Fmt(r.SapTotalMin), "extern + interner Rest", TextBrush));
            int bookedMin = Days.SelectMany(d => d.Projects).Where(p => p.IsBooked).Sum(p => p.Minutes);
            int totalMin = Days.SelectMany(d => d.Projects).Sum(p => p.Minutes);
            Kpis.Add(new SapKpiVM("Schon eingetragen", $"{Fmt(bookedMin)} / {Fmt(totalMin)}", "im SAP abgehakt, von den zu buchenden Stunden", TextBrush));
            Kpis.Add(new SapKpiVM(monthOpen ? "Überschuss offen" : "Überstunden", Fmt(r.LeftoverMin),
                monthOpen ? "noch verrechenbar bis Monatsende" : "nicht mehr verrechenbar", SurplusBrush));

            if (!HasDays)
                StatusNote = "In diesem Monat gibt es keine Buchungen.";
            else if (r.LeftoverMin < 0.5)
                StatusNote = "Der gesamte Überschuss konnte mit internen Zeiten verrechnet oder durch längere Tage im SAP abgebaut werden.";
            else if (monthOpen)
                StatusNote = $"{Fmt(r.LeftoverMin)} Überschuss sind noch gespeichert. Er wird am nächsten Arbeitstag mit Buchungen mit freier interner Zeit verrechnet " +
                             "oder verlängert diesen Tag; was am Monatsende übrig bleibt, sind Überstunden.";
            else
                StatusNote = $"{Fmt(r.LeftoverMin)} Überschuss ließen sich bis zum Monatsende weder mit internen Zeiten verrechnen " +
                             "noch durch längere Tage abbauen und sind tatsächliche Überstunden.";

            if (r.SurplusExtendedMin > 0.5)
                StatusNote += $" {Fmt(r.SurplusExtendedMin)} Überschuss wurden abgebaut: Die Tage sind im SAP entsprechend länger (höchstens 10 Stunden Arbeit am Tag und {r.MaxWeekMinutes / 60} in der Woche, plus Pause). Passte er an einem Tag nicht mehr hinein, wurde er zum nächsten Arbeitstag mit Buchungen weitergetragen.";
            if (r.CarriedOutMin > 0.5)
                StatusNote += $" {Fmt(r.CarriedOutMin)} Arbeitszeit über 10 Stunden am Tag oder {r.MaxWeekMinutes / 60} Stunden in der Woche wurden auf den jeweils nächsten Arbeitstag mit Buchungen übertragen; die Tageskarten zeigen die angepassten Zeiten.";
            if (r.RoundingExtendedMin > 0.5)
                StatusNote += $" {Fmt(r.RoundingExtendedMin)} aufgerundete Zeit müssen im SAP gebucht werden und verlängern deshalb die Tage, damit nicht mehr gebucht wird als anwesend.";
            if (r.RoundedUpMin > 0.5)
                StatusNote += " Die SAP-Werte enthalten aufgerundete Zeit (Rundung pro Projekt).";
        }

        private void BuildDays(SapMonthResult r)
        {
            Days.Clear();
            double maxPool = Math.Max(1, r.Days.Count == 0 ? 1 : r.Days.Max(d => Math.Max(d.PoolStartMin, d.PoolEndMin)));

            foreach (var d in r.Days)
            {
                double origin = d.FirstStartMin;
                // Skalierung bis zum aufgerundeten bzw. im SAP verlängerten Ende, damit alles auf die Zeitleiste passt
                double span = Math.Max(1, Math.Max(d.DisplayEndMin, d.SapEndMin) - d.FirstStartMin);
                double X(double min) => (min - origin) / span * TimelineWidth;

                var vm = new SapDayVM
                {
                    DateLabel = d.Date.ToString("ddd dd.MM", CultureInfo.CurrentCulture),
                    Date = d.Date,
                    OpenDayCommand = new DelegateCommand(_ => _openDay?.Invoke(d.Date), _ => _openDay != null),
                    SpanText = d.HasOwnBookings ? Fmt(d.OwnSpanMin) : "keine eigenen Buchungen",
                    TransferText = TransferTextOf(d),
                    RangeText = d.HasOwnBookings ? $"{FmtClock(d.OwnStartMin)} – {FmtClock(d.OwnEndMin)}" : null,
                    SapText = d.IsAdjusted ? $"{FmtClock(d.FirstStartMin)} – {FmtClock(d.SapEndMin)} · {Fmt(d.SapSpanMin)}" : null,
                    StartLabel = FmtClock(d.FirstStartMin),
                    // rechter Rand der Zeitleiste = aufgerundetes Ende (ohne Rundung identisch mit dem realen Ende)
                    EndLabel = FmtClock(Math.Max(d.DisplayEndMin, d.SapEndMin)),
                    TimelineHeight = d.LaneCount * LaneHeight + (d.SurplusSpans.Count > 0 ? SurplusTrackHeight + 2 : 0),
                    SapTotalText = Fmt(d.SapTotalMin),
                    PoolText = Fmt(d.PoolEndMin),
                    PoolBarWidth = d.PoolEndMin / maxPool * 100.0,
                    PoolTip = $"Überschuss-Speicher am Tagesende: {Fmt(d.PoolEndMin)} (Tagesbeginn: {Fmt(d.PoolStartMin)})"
                };

                foreach (var seg in d.Segments)
                {
                    vm.Rects.Add(new SapRectVM
                    {
                        Left = X(seg.StartMin),
                        Top = seg.Lane * LaneHeight,
                        Width = Math.Max(2, X(seg.EndMin) - X(seg.StartMin)),
                        Height = LaneHeight - 2,
                        Brush = seg.IsRounding ? RoundedBrush : BrushOf(seg.Kind),
                        ToolTip = seg.IsCarried && !seg.IsRounding
                            ? $"{seg.Project}\nübertragen von {seg.CarriedFrom:ddd dd.MM.} ({CarryReasonShort(seg, r.MaxWeekMinutes)})\n{KindText(seg.Kind)}\n{Fmt(seg.EndMin - seg.StartMin)}"
                            : seg.IsRounding
                            ? $"{seg.Project}\naufgerundet: +{(int)Math.Round(seg.EndMin - seg.StartMin)} min" +
                              (r.RoundingMode == RoundingMode.DailyTotal ? " (auf die Tagessumme)" : _projectRounding.TryGetValue(seg.Project ?? string.Empty, out var unit) ? $" (Rundung {unit} min)" : string.Empty) +
                              $" – {KindText(seg.Kind)}"
                            : $"{seg.Project}\n{KindText(seg.Kind)}\n{Fmt(seg.EndMin - seg.StartMin)}"
                    });
                }
                foreach (var br in d.AddedBreakSpans)
                {
                    int brMin = (int)Math.Round(br.Minutes);
                    string total = d.AddedBreakSpans.Count > 1 ? $"Pause ergänzt: {brMin} min (von insgesamt {(int)Math.Round(d.AddedBreakMin)} min)" : $"Pause ergänzt: {brMin} min";
                    vm.Rects.Add(new SapRectVM
                    {
                        Left = X(br.StartMin),
                        Top = 0,
                        Width = Math.Max(2, X(br.StartMin + br.Minutes) - X(br.StartMin)),
                        Height = d.LaneCount * LaneHeight - 2,
                        Brush = DiscardedBrush,
                        ToolTip = $"{total}\n(nötig {(int)Math.Round(d.RequiredBreakMin)} min, gemacht {(int)Math.Round(d.TakenBreakMin)} min)"
                    });
                }
                if (d.SurplusExtendedMin > 0.5)
                {
                    vm.Rects.Add(new SapRectVM
                    {
                        Left = X(d.SurplusExtendedStartMin),
                        Top = 0,
                        Width = Math.Max(2, X(d.SurplusExtendedStartMin + d.SurplusExtendedMin) - X(d.SurplusExtendedStartMin)),
                        Height = d.LaneCount * LaneHeight - 2,
                        Brush = SurplusBrush,
                        ToolTip = $"Überschuss abgebaut: +{(int)Math.Round(d.SurplusExtendedMin)} min\nTag im SAP verlängert, damit nicht mehr gebucht wird als anwesend (höchstens 10 h Arbeit am Tag und {r.MaxWeekMinutes / 60} h in der Woche)" +
                                  (d.PoolStartMin > 0.5 ? $"\nDavon {Fmt(d.PoolStartMin)} von früheren Tagen weitergetragen" : string.Empty)
                    });
                }
                foreach (var sp in d.SurplusSpans)
                {
                    vm.Rects.Add(new SapRectVM
                    {
                        Left = X(sp.StartMin),
                        Top = d.LaneCount * LaneHeight + 2,
                        Width = Math.Max(2, X(sp.EndMin) - X(sp.StartMin)),
                        Height = SurplusTrackHeight,
                        Brush = SurplusBrush,
                        ToolTip = $"Überschuss entsteht: {Fmt(sp.Minutes)}\n(mehrere externe Projekte laufen parallel)"
                    });
                }

                // Buchungen des Tages mit ihrem Text, auch die von früheren Tagen übernommenen: je Kostenträger-Zeile zum Kopieren
                var dayTexts = d.BookingIds.Where(_bookingTexts.ContainsKey).Select(id => _bookingTexts[id]).ToList();

                foreach (var row in ToKtrRows(d.Projects))
                {
                    row.Date = d.Date;
                    row.Minutes = (int)Math.Round(d.Projects.Where(p => KtrOf(p.Project) == row.Name && p.IsExternal == row.IsExternal).Sum(p => p.BookedMin));
                    // Nur abgehakt, wenn sich die Zeit seither nicht geändert hat
                    row.SetBookedSilently(_booked.TryGetValue(Tuple.Create(d.Date, row.Name, row.IsExternal), out var m) && m == row.Minutes);
                    row.BookedChanged = OnBookedChanged;

                    var rowTexts = dayTexts.Where(t => KtrOf(t.Project) == row.Name && t.IsExternal == row.IsExternal).ToList();
                    row.SetBookingTexts(
                        SapBookingTextBuilder.Build(rowTexts, d.Date, false),
                        SapBookingTextBuilder.Build(rowTexts, d.Date, true),
                        SapBookingTextBuilder.CountWithText(rowTexts),
                        rowTexts.Any(t => t.Date.Date != d.Date.Date));
                    vm.Projects.Add(row);
                }
                vm.UpdateBooked();

                // Erklärung in Klartext, damit jede Zahl nachvollziehbar ist
                if (d.CarriedInMin > 0.5)
                    vm.Lines.Add(new SapLineVM($"+{Fmt(d.CarriedInMin)} von {string.Join(", ", d.CarriedInFrom.Select(f => f.ToString("ddd dd.MM.", CultureInfo.CurrentCulture)))} übertragen ({CarryReasonOf(d, r.MaxWeekMinutes)})", TextBrush));
                if (d.RoundingExtendedMin > 0.5)
                {
                    int ext = (int)Math.Round(d.RoundingExtendedMin);
                    vm.Lines.Add(new SapLineVM($"+{ext} min aufgerundete Zeit im SAP zu buchen: Tag um {ext} min verlängert", RoundedBrush));
                }
                if (d.CarriedOutMin > 0.5)
                    vm.Lines.Add(new SapLineVM($"−{Fmt(d.CarriedOutMin)} über {LimitText(d, r.MaxWeekMinutes)}: auf den nächsten Arbeitstag mit Buchungen übertragen", TextBrush));
                if (d.AddedBreakMin > 0.5)
                    vm.Lines.Add(new SapLineVM($"+{(int)Math.Round(d.AddedBreakMin)} min Pause ergänzt (nötig {(int)Math.Round(d.RequiredBreakMin)} min, gemacht {(int)Math.Round(d.TakenBreakMin)} min): Ende entsprechend später", DiscardedBrush));
                if (d.CoveredByExternalMin > 0.5)
                    vm.Lines.Add(new SapLineVM($"−{Fmt(d.CoveredByExternalMin)} intern parallel zu externer Arbeit: entfällt im SAP", CoveredExternalBrush));
                if (d.SurplusGeneratedMin > 0.5)
                    vm.Lines.Add(new SapLineVM($"+{Fmt(d.SurplusGeneratedMin)} Überschuss, weil mehrere externe Projekte parallel liefen: kommt in den Speicher", SurplusBrush));
                if (d.PoolStartMin > 0.5)
                    vm.Lines.Add(new SapLineVM($"+{Fmt(d.PoolStartMin)} Überschuss von früheren Tagen weitergetragen (dort war der Tag oder die Woche schon voll)", SurplusBrush));
                if (d.SurplusDeferredMin > 0.5)
                    vm.Lines.Add(new SapLineVM($"−{Fmt(d.SurplusDeferredMin)} Überschuss passt nicht mehr in den Tag ({(d.IsWeekLimited ? "Wochenstunden erreicht" : "schon 10 h")}): wird an diesem Tag nicht gebucht, sondern am nächsten Arbeitstag mit Buchungen", SurplusBrush));
                if (d.CoveredBySurplusMin > 0.5)
                    vm.Lines.Add(new SapLineVM($"−{Fmt(d.CoveredBySurplusMin)} freie interne Zeit mit gespeichertem Überschuss verrechnet: entfällt im SAP", CoveredSurplusBrush));
                if (d.SurplusExtendedMin > 0.5)
                {
                    int ext = (int)Math.Round(d.SurplusExtendedMin);
                    vm.Lines.Add(new SapLineVM($"−{ext} min Überschuss abgebaut: Tag im SAP um {ext} min verlängert (höchstens 10 h Arbeit am Tag und {r.MaxWeekMinutes / 60} h in der Woche)", SurplusBrush));
                }
                if (d.DiscardedMin > 0.5)
                    vm.Lines.Add(new SapLineVM($"−{Fmt(d.DiscardedMin)} parallele interne Zeit des Projekts mit mehr Tagesstunden: verworfen, zählt nicht", DiscardedBrush));
                if (d.InternalBookedMin > 0.5)
                    vm.Lines.Add(new SapLineVM($"{Fmt(d.InternalBookedMin)} interne Zeit muss im SAP gebucht werden", InternalBookedBrush));
                if (vm.Lines.Count == 0)
                    vm.Lines.Add(new SapLineVM("Keine Überschneidungen zwischen internen und externen Projekten.", TextBrush));
                if (d.RoundedUpMin > 0.5)
                    vm.Lines.Add(new SapLineVM($"+{Fmt(d.RoundedUpMin)} aufgerundet ({(r.RoundingMode == RoundingMode.DailyTotal ? "Tagessumme je Kostenträger" : "jede Buchung je Projekt")})", RoundedBrush));

                Days.Add(vm);
            }
        }

        /// <summary>Kurzer Hinweis unter der Arbeitszeit eines Tages, dessen Zeiten im SAP angepasst wurden.</summary>
        private static string TransferTextOf(SapDayResult d)
        {
            if (!d.IsAdjusted) return null;
            var parts = new List<string>();
            if (d.CarriedInMin > 0.5) parts.Add($"+{Fmt(d.CarriedInMin)} übertragen");
            if (d.CarriedOutMin > 0.5) parts.Add($"−{Fmt(d.CarriedOutMin)} übertragen");
            if (d.RoundingExtendedMin > 0.5) parts.Add($"+{(int)Math.Round(d.RoundingExtendedMin)} min Aufrundung");
            if (d.SurplusExtendedMin > 0.5) parts.Add($"+{(int)Math.Round(d.SurplusExtendedMin)} min Überschuss");
            if (d.AddedBreakMin > 0.5) parts.Add($"+{(int)Math.Round(d.AddedBreakMin)} min Pause");
            return "↷ " + string.Join(", ", parts);
        }

        private static bool IsWeekend(DateTime day)
        {
            return day.DayOfWeek == DayOfWeek.Saturday || day.DayOfWeek == DayOfWeek.Sunday;
        }

        /// <summary>Die Grenze, die den Tag gekürzt hat, z. B. „10 h Tagesgrenze“.</summary>
        private static string LimitText(SapDayResult d, int maxWeekMinutes)
        {
            return d.IsWeekLimited ? $"{maxWeekMinutes / 60} h Wochenstunden" : "10 h Tagesgrenze";
        }

        /// <summary>Warum ein übertragener Abschnitt nicht an seinem Tag verrechnet wurde (kurz, für Tooltips).</summary>
        private static string CarryReasonShort(SapSegment seg, int maxWeekMinutes)
        {
            switch (seg.CarryReason)
            {
                case SapCarryReason.WeekLimit: return $"über {maxWeekMinutes / 60} h pro Woche";
                case SapCarryReason.FreeDay: return seg.CarriedFrom.HasValue && IsWeekend(seg.CarriedFrom.Value) ? "Wochenende" : "Feiertag oder Urlaub";
                default: return "über 10 h";
            }
        }

        /// <summary>Warum Zeit auf einen Tag übertragen wurde: Wochenende, Feiertag oder Urlaub (dort wird nichts verrechnet), Tagesgrenze oder Wochenstunden.</summary>
        private static string CarryReasonOf(SapDayResult d, int maxWeekMinutes)
        {
            var carried = d.Segments.Where(s => s.IsCarried && s.CarriedFrom.HasValue).ToList();
            var free = new List<string>();
            if (carried.Any(s => s.CarryReason == SapCarryReason.FreeDay && IsWeekend(s.CarriedFrom.Value))) free.Add("Wochenende");
            if (carried.Any(s => s.CarryReason == SapCarryReason.FreeDay && !IsWeekend(s.CarriedFrom.Value))) free.Add("Feiertag oder Urlaub");
            var texts = new List<string>();
            if (free.Count > 0) texts.Add(string.Join(" / ", free) + ": dort wird nichts verrechnet");
            if (carried.Any(s => s.CarryReason == SapCarryReason.DayLimit)) texts.Add("dort mehr als 10 h gearbeitet");
            if (carried.Any(s => s.CarryReason == SapCarryReason.WeekLimit)) texts.Add($"dort {maxWeekMinutes / 60} h Wochenstunden erreicht");
            return string.Join("; ", texts);
        }

        private Dictionary<Tuple<DateTime, string, bool>, int> _booked = new Dictionary<Tuple<DateTime, string, bool>, int>();

        /// <summary>Speichert das Abhaken einer Zeile und aktualisiert Tageskarte und Kennzahl.</summary>
        private void OnBookedChanged(SapProjectRowVM row)
        {
            try
            {
                MainViewModel.DbInstance.SetSapBooked(row.Date, row.Name, row.IsExternal, row.IsBooked ? row.Minutes : -1);
            }
            catch (Exception)
            {
                // Speichern fehlgeschlagen: Anzeige zurücksetzen, damit sie nicht etwas anderes behauptet als die Datenbank.
                Refresh();
                return;
            }
            foreach (var day in Days.Where(d => d.Date == row.Date))
                day.UpdateBooked();
            int bookedMin = Days.SelectMany(d => d.Projects).Where(p => p.IsBooked).Sum(p => p.Minutes);
            int totalMin = Days.SelectMany(d => d.Projects).Sum(p => p.Minutes);
            var kpi = Kpis.FirstOrDefault(k => k.Title == "Schon eingetragen");
            if (kpi != null)
            {
                int i = Kpis.IndexOf(kpi);
                Kpis[i] = new SapKpiVM(kpi.Title, $"{Fmt(bookedMin)} / {Fmt(totalMin)}", kpi.Hint, kpi.Accent);
            }
        }

        /// <summary>Buchungstexte der gelesenen Buchungen (auch der Tage vor dem Monat) nach Buchungs-Id, zum Kopieren je Tag.</summary>
        private readonly Dictionary<int, SapBookingText> _bookingTexts = new Dictionary<int, SapBookingText>();

        private readonly Dictionary<string, string> _projectToKtr = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _projectRounding = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Fasst Projekte mit gleichem Kostenträger (und gleichem Typ) zu einer Zeile zusammen.</summary>
        private string KtrOf(string project)
        {
            return _projectToKtr.TryGetValue(project, out var k) && !string.IsNullOrWhiteSpace(k) ? k : "—";
        }

        private IEnumerable<SapProjectRowVM> ToKtrRows(IEnumerable<SapProjectResult> projects)
        {
            return projects
                .GroupBy(p => new
                {
                    Ktr = KtrOf(p.Project),
                    p.IsExternal
                })
                .Select(g => ToRow(new SapProjectResult
                {
                    Project = g.Key.Ktr,
                    IsExternal = g.Key.IsExternal,
                    GrossMin = g.Sum(p => p.GrossMin),
                    BookedMin = g.Sum(p => p.BookedMin),
                    CoveredByExternalMin = g.Sum(p => p.CoveredByExternalMin),
                    CoveredBySurplusMin = g.Sum(p => p.CoveredBySurplusMin),
                    DiscardedMin = g.Sum(p => p.DiscardedMin),
                    RoundedUpMin = g.Sum(p => p.RoundedUpMin),
                    DeferredMin = g.Sum(p => p.DeferredMin),
                    SurplusDonatedMin = g.Sum(p => p.SurplusDonatedMin),
                    SurplusBookedMin = g.Sum(p => p.SurplusBookedMin)
                }))
                .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase);
        }

        private static SapProjectRowVM ToRow(SapProjectResult p)
        {
            var notes = new List<string>();
            if (p.CoveredByExternalMin > 0.5) notes.Add($"−{Fmt(p.CoveredByExternalMin)} durch Extern");
            if (p.CoveredBySurplusMin > 0.5) notes.Add($"−{Fmt(p.CoveredBySurplusMin)} durch Speicher");
            if (p.DiscardedMin > 0.5) notes.Add($"−{Fmt(p.DiscardedMin)} verworfen");
            if (p.RoundedUpMin > 0.5) notes.Add($"+{Fmt(p.RoundedUpMin)} aufgerundet");
            // Nur in den Tageskarten: in der Monatssumme ist die Zeit am Folgetag schon enthalten
            if (p.DeferredMin > 0.5) notes.Add($"−{Fmt(p.DeferredMin)} passt nicht mehr: nächster Tag");
            // Überschuss (parallel zu einem anderen externen Projekt) wird erst gebucht, wenn er verrechnet wird: am selben oder einem späteren Tag
            double surplusNet = p.SurplusBookedMin - p.SurplusDonatedMin;
            if (surplusNet < -0.5) notes.Add($"−{Fmt(-surplusNet)} Überschuss: wird später gebucht");
            else if (surplusNet > 0.5) notes.Add($"+{Fmt(surplusNet)} Überschuss von früher");
            return new SapProjectRowVM
            {
                Name = p.Project,
                IsExternal = p.IsExternal,
                TypeText = p.IsExternal ? "extern" : "intern",
                TypeBrush = p.IsExternal ? ExternalBrush : InternalBookedBrush,
                GrossText = Fmt(p.GrossMin),
                BookedText = Fmt(p.BookedMin),
                NoteText = string.Join(", ", notes)
            };
        }

        private static Brush BrushOf(SapSegmentKind k)
        {
            switch (k)
            {
                case SapSegmentKind.External: return ExternalBrush;
                case SapSegmentKind.InternalCoveredByExternal: return CoveredExternalBrush;
                case SapSegmentKind.InternalCoveredBySurplus: return CoveredSurplusBrush;
                case SapSegmentKind.InternalDiscarded: return DiscardedBrush;
                default: return InternalBookedBrush;
            }
        }

        private static string KindText(SapSegmentKind k)
        {
            switch (k)
            {
                case SapSegmentKind.External: return "extern: wird im SAP gebucht";
                case SapSegmentKind.InternalCoveredByExternal: return "intern, durch parallele externe Arbeit gedeckt: entfällt";
                case SapSegmentKind.InternalCoveredBySurplus: return "intern, mit gespeichertem Überschuss verrechnet: entfällt";
                case SapSegmentKind.InternalDiscarded: return "intern, parallel zu internem Projekt mit weniger Stunden: verworfen";
                default: return "intern: muss im SAP gebucht werden";
            }
        }

        private static bool TryParseMinutes(string hhmm, out int minutes)
        {
            minutes = 0;
            if (!TimeSpan.TryParseExact(hhmm, new[] { @"hh\:mm", @"h\:mm" }, CultureInfo.InvariantCulture, out var ts))
                return false;
            minutes = (int)ts.TotalMinutes;
            return true;
        }

        /// <summary>Minuten als "h:mm".</summary>
        private static string Fmt(double minutes)
        {
            int total = (int)Math.Round(minutes);
            return $"{total / 60}:{total % 60:D2} h";
        }

        private static string FmtClock(double minutes)
        {
            int total = (int)Math.Round(minutes);
            return $"{total / 60:D2}:{total % 60:D2}";
        }
    }

    internal sealed class SapKpiVM
    {
        public SapKpiVM(string title, string value, string hint, Brush accent)
        {
            Title = title; Value = value; Hint = hint; Accent = accent;
        }
        public string Title { get; }
        public string Value { get; }
        public string Hint { get; }
        public Brush Accent { get; }
    }

    internal sealed class SapRectVM
    {
        public double Left { get; set; }
        public double Top { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public Brush Brush { get; set; }
        public string ToolTip { get; set; }
    }

    internal sealed class SapLineVM
    {
        public SapLineVM(string text, Brush brush) { Text = text; Brush = brush; }
        public string Text { get; }
        public Brush Brush { get; }
    }

    internal sealed class SapProjectRowVM : BindableBase
    {
        private static readonly TimeSpan CopiedFlash = TimeSpan.FromMilliseconds(1200);

        public SapProjectRowVM()
        {
            CopyCommand = new DelegateCommand(Copy, which => TextFor(which).Length > 0);
            CopyTextsCommand = new DelegateCommand(CopyTexts, _ => HasBookingTexts);
        }

        public string Name { get; set; }
        public bool IsExternal { get; set; }
        /// <summary>Tag der Zeile (nur in den Tageskarten gesetzt).</summary>
        public DateTime Date { get; set; }
        /// <summary>Zu buchende Minuten, auf ganze Minuten gerundet.</summary>
        public int Minutes { get; set; }
        /// <summary>Wird aufgerufen, wenn der Nutzer die Zeile ab- oder wieder abhakt; null in der Monatssumme.</summary>
        public Action<SapProjectRowVM> BookedChanged { get; set; }
        public bool CanCheck => BookedChanged != null;

        private bool _isBooked;
        /// <summary>Im SAP schon eingetragen (vom Nutzer abgehakt).</summary>
        public bool IsBooked
        {
            get => _isBooked;
            set
            {
                if (SetProperty(ref _isBooked, value))
                    BookedChanged?.Invoke(this);
            }
        }

        public void SetBookedSilently(bool value)
        {
            _isBooked = value;
            RaisePropertyChanged(nameof(IsBooked));
        }

        public string TypeText { get; set; }
        public Brush TypeBrush { get; set; }
        public string GrossText { get; set; }
        public string BookedText { get; set; }
        public string NoteText { get; set; }

        /// <summary>Linksklick auf den Kostenträger: die Bezeichnung ohne "(KTR-ID)".</summary>
        public string CopyNameText => CarrierLabel.StripId(Name);

        /// <summary>Mausradklick auf den Kostenträger: nur die KTR-ID, leer wenn es keine gibt.</summary>
        public string CopyIdText => CarrierLabel.ExtractId(Name);

        /// <summary>Linksklick auf die Stunden: "h:mm" ohne Einheit, passend für das SAP-Feld.</summary>
        public string CopyHoursText => (BookedText ?? string.Empty).Replace(" h", string.Empty).Trim();

        public string NameToolTip =>
            "Linksklick: „" + CopyNameText + "“ kopieren" + Environment.NewLine +
            "Rechtsklick: alles kopieren" +
            (CopyIdText.Length > 0 ? Environment.NewLine + "Mausradklick: ID „" + CopyIdText + "“ kopieren" : string.Empty);

        public string HoursToolTip =>
            "Linksklick: " + CopyHoursText + " kopieren" + Environment.NewLine +
            "Rechtsklick: " + (BookedText ?? string.Empty) + " kopieren (mit Einheit)";

        private bool _nameCopied;
        /// <summary>Kurz true nach dem Kopieren, damit die View eine Rückmeldung zeigen kann.</summary>
        public bool NameCopied { get => _nameCopied; private set => SetProperty(ref _nameCopied, value); }

        private bool _hoursCopied;
        public bool HoursCopied { get => _hoursCopied; private set => SetProperty(ref _hoursCopied, value); }

        /// <summary>Parameter: "name", "nameAll", "id", "hours" oder "hoursAll".</summary>
        public DelegateCommand CopyCommand { get; }

        private string TextFor(object which)
        {
            switch (which as string)
            {
                case "name": return CopyNameText;
                case "nameAll": return (Name ?? string.Empty).Trim();
                case "id": return CopyIdText;
                case "hours": return CopyHoursText;
                case "hoursAll": return (BookedText ?? string.Empty).Trim();
                default: return string.Empty;
            }
        }

        private DispatcherTimer _flashTimer;

        private void Copy(object which)
        {
            string text = TextFor(which);
            if (text.Length == 0) return;
            bool name = !(which as string ?? string.Empty).StartsWith("hours", StringComparison.Ordinal);

            if (!TrySetClipboard(text)) return;

            NameCopied = name;
            HoursCopied = !name;
            TextsCopied = false;
            StartFlash();
        }

        // ---------- Buchungstexte dieses Kostenträgers an diesem Tag kopieren ----------

        private string _plainTexts = string.Empty;
        private string _detailedTexts = string.Empty;
        private int _textCount;
        private bool _hasForeignTexts;

        public void SetBookingTexts(string plain, string detailed, int count, bool hasForeign)
        {
            _plainTexts = plain ?? string.Empty;
            _detailedTexts = detailed ?? string.Empty;
            _textCount = count;
            _hasForeignTexts = hasForeign;
            RaisePropertyChanged(nameof(HasBookingTexts));
            RaisePropertyChanged(nameof(CopyTextsToolTip));
            CopyTextsCommand.RaiseCanExecuteChanged();
        }

        /// <summary>Hat mindestens eine Buchung dieses Kostenträgers an diesem Tag einen Text (sonst gibt es nichts zu kopieren).</summary>
        public bool HasBookingTexts => _plainTexts.Length > 0;

        /// <summary>Parameter: "plain" (nur die Texte) oder "detailed" (mit Uhrzeit und Projekt).</summary>
        public DelegateCommand CopyTextsCommand { get; }

        private bool _textsCopied;
        public bool TextsCopied
        {
            get => _textsCopied;
            private set
            {
                if (SetProperty(ref _textsCopied, value))
                    RaisePropertyChanged(nameof(CopyTextsLabel));
            }
        }

        public string CopyTextsLabel => _textsCopied ? "✓ Kopiert" : "Buchungstexte kopieren";

        public string CopyTextsToolTip =>
            "Linksklick: die Buchungstexte dieses Kostenträgers kopieren, eine Zeile je Buchung (" + _textCount + (_textCount == 1 ? " Buchung" : " Buchungen") + " mit Text)" + Environment.NewLine +
            "Rechtsklick: mit Uhrzeit und Projekt kopieren" +
            (_hasForeignTexts ? Environment.NewLine + "Enthält auch Buchungen, die von früheren Tagen übernommen wurden." : string.Empty);

        private void CopyTexts(object which)
        {
            string text = (which as string) == "detailed" ? _detailedTexts : _plainTexts;
            if (text.Length == 0 || !TrySetClipboard(text)) return;

            NameCopied = false;
            HoursCopied = false;
            TextsCopied = true;
            StartFlash();
        }

        private static bool TrySetClipboard(string text)
        {
            try
            {
                Clipboard.SetText(text);
                return true;
            }
            catch (Exception)
            {
                // Zwischenablage gerade von einem anderen Programm belegt: keine Rückmeldung zeigen.
                return false;
            }
        }

        /// <summary>Lässt die Rückmeldung „kopiert“ kurz stehen und nimmt sie dann zurück.</summary>
        private void StartFlash()
        {
            if (_flashTimer == null)
            {
                _flashTimer = new DispatcherTimer { Interval = CopiedFlash };
                _flashTimer.Tick += (s, e) =>
                {
                    _flashTimer.Stop();
                    NameCopied = false;
                    HoursCopied = false;
                    TextsCopied = false;
                };
            }
            _flashTimer.Stop();
            _flashTimer.Start();
        }
    }

    internal sealed class SapDayVM : BindableBase
    {
        public string DateLabel { get; set; }
        public DateTime Date { get; set; }
        public DelegateCommand OpenDayCommand { get; set; }
        public string SpanText { get; set; }
        /// <summary>Hinweis auf übertragene Zeit / ergänzte Pause (null = Tag unverändert).</summary>
        public string TransferText { get; set; }
        public bool HasTransfer => !string.IsNullOrEmpty(TransferText);
        public string RangeText { get; set; }
        public bool HasRange => !string.IsNullOrEmpty(RangeText);
        /// <summary>Neue Zeiten im SAP (inkl. übertragener Zeit und Pause); null = Tag unverändert.</summary>
        public string SapText { get; set; }
        public bool HasSapText => !string.IsNullOrEmpty(SapText);
        public string StartLabel { get; set; }
        public string EndLabel { get; set; }
        public double TimelineHeight { get; set; }
        public string SapTotalText { get; set; }
        public string PoolText { get; set; }
        public double PoolBarWidth { get; set; }
        public string PoolTip { get; set; }
        public ObservableCollection<SapRectVM> Rects { get; } = new ObservableCollection<SapRectVM>();
        public ObservableCollection<SapLineVM> Lines { get; } = new ObservableCollection<SapLineVM>();
        public ObservableCollection<SapProjectRowVM> Projects { get; } = new ObservableCollection<SapProjectRowVM>();

        private bool _allBooked;
        /// <summary>True, wenn der Tag Zeilen hat und alle im SAP eingetragen sind.</summary>
        public bool AllBooked { get => _allBooked; private set => SetProperty(ref _allBooked, value); }

        public void UpdateBooked()
        {
            AllBooked = Projects.Count > 0 && Projects.All(p => p.IsBooked);
        }

    }
}
