using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Zeitmanagement.Helpers;
using Zeitmanagement.MVVM;

namespace Zeitmanagement.ViewModel
{
    internal sealed class EntriesViewModel : BaseViewModel
    {
        // --- Tabellen-Daten ---
        public ObservableCollection<EntryItemVM> Entries { get; } = new ObservableCollection<EntryItemVM>();

        public ObservableCollection<string> ProjectNames { get; } = new ObservableCollection<string>();

        // --- Sidebar-Übersichten ---
        public ObservableCollection<SummaryItem> SumByProject { get; } = new ObservableCollection<SummaryItem>();

        public ObservableCollection<SummaryItem> SumByKTR { get; } = new ObservableCollection<SummaryItem>();

        // --- Git-Graph-Timeline (visuelle Zusammenfassung des ausgewählten Tages) ---
        public ObservableCollection<GraphEdge> GraphEdges { get; } = new ObservableCollection<GraphEdge>();
        public ObservableCollection<GraphNode> GraphNodes { get; } = new ObservableCollection<GraphNode>();
        public ObservableCollection<GraphLabel> GraphLabels { get; } = new ObservableCollection<GraphLabel>();

        private double _graphWidth;
        public double GraphWidth { get => _graphWidth; private set => SetProperty(ref _graphWidth, value); }

        private double _graphHeight;
        public double GraphHeight { get => _graphHeight; private set => SetProperty(ref _graphHeight, value); }

        private bool _hasGraphEntries;

        /// <summary>True, wenn der ausgewählte Tag Buchungen hat (steuert Graph- vs. Leer-Anzeige).</summary>
        public bool HasGraphEntries
        {
            get => _hasGraphEntries;
            private set
            {
                if (SetProperty(ref _hasGraphEntries, value))
                    RaisePropertyChanged(nameof(HasNoGraphEntries));
            }
        }

        public bool HasNoGraphEntries => !HasGraphEntries;

        // --- Datumsauswahl ---
        private string _selectedDate = DateTime.Today.ToString("dd.MM.yyyy");

        public string SelectedDate
        {
            get => _selectedDate;
            set
            {
                SetProperty(ref _selectedDate, value);
                Refresh();
            }
        }

        // --- Header-Text ---
        private string _headerSubtitle = "Buchungen pro Tag verwalten (hinzufügen, bearbeiten, löschen)";

        public string HeaderSubtitle
        {
            get => _headerSubtitle;
            set => SetProperty(ref _headerSubtitle, value);
        }

        // --- HEUTE KPIs ---
        private double _todayTotalHours;

        private int _todayEntryCount;

        /// <summary>Gesamtstunden aller Buchungen am heutigen Datum.</summary>
        public double TodayTotalHours
        {
            get => _todayTotalHours;
            private set => SetProperty(ref _todayTotalHours, value);
        }

        /// <summary>Anzahl der heutigen Buchungen.</summary>
        public int TodayEntryCount
        {
            get => _todayEntryCount;
            private set => SetProperty(ref _todayEntryCount, value);
        }

        // --- Pausen ---
        private double _totalBreakHours;

        /// <summary>Summe aller Pausen (Zeiten ohne jede laufende Buchung zwischen erster und letzter Buchung) am ausgewählten Tag.</summary>
        public double TotalBreakHours
        {
            get => _totalBreakHours;
            private set => SetProperty(ref _totalBreakHours, value);
        }

        // --- Warnungen / Überschneidungen ---
        private int _overlapCount;

        private bool _hasOverlaps;

        /// <summary>Anzahl der Buchungen am ausgewählten Tag, die beginnen, während noch eine frühere Buchung läuft.</summary>
        public int OverlapCount
        {
            get => _overlapCount;
            private set => SetProperty(ref _overlapCount, value);
        }

        /// <summary>True, wenn mindestens eine Überschneidung vorliegt (steuert die Warnanzeige).</summary>
        public bool HasOverlaps
        {
            get => _hasOverlaps;
            private set => SetProperty(ref _hasOverlaps, value);
        }

        // --- Arbeitstag: Beginn und Ende wie gebucht ---
        private bool _hasWorkDay;
        private string _workDayStart, _workDayEnd, _workDayReal;

        /// <summary>True, wenn der ausgewählte Tag gültige Buchungen hat (steuert die Arbeitstag-Kacheln).</summary>
        public bool HasWorkDay { get => _hasWorkDay; private set => SetProperty(ref _hasWorkDay, value); }

        /// <summary>Beginn der ersten Buchung des Tages (HH:mm).</summary>
        public string WorkDayStart { get => _workDayStart; private set => SetProperty(ref _workDayStart, value); }

        /// <summary>Real gearbeitete Zeit: Beginn bis Ende ohne Pausen, parallel gebuchte Zeit zählt nur einmal.</summary>
        public string WorkDayReal { get => _workDayReal; private set => SetProperty(ref _workDayReal, value); }

        /// <summary>Spätestes gebuchtes Ende des Tages (HH:mm).</summary>
        public string WorkDayEnd { get => _workDayEnd; private set => SetProperty(ref _workDayEnd, value); }

        // --- Rundungen (Aufrundung je Projekt; nur sichtbar, wenn der Schalter an ist) ---
        private bool _showRounding = Properties.Settings.Default.ShowRoundingInBookings;

        private bool _hasRoundingExtra;
        private string _roundingExtraText;

        /// <summary>Schalter „Rundungen anzeigen“. Wird dauerhaft in den User-Settings gespeichert.</summary>
        public bool ShowRounding
        {
            get => _showRounding;
            set
            {
                if (!SetProperty(ref _showRounding, value)) return;

                Properties.Settings.Default.ShowRoundingInBookings = value;
                Properties.Settings.Default.Save();
                Refresh();
            }
        }

        /// <summary>True, wenn der Schalter an ist und der Tag durch Rundung Zeit dazubekommt.</summary>
        public bool HasRoundingExtra { get => _hasRoundingExtra; private set => SetProperty(ref _hasRoundingExtra, value); }

        /// <summary>Summe der Aufrundungen des Tages, z. B. "+1h 05m" (nur gesetzt, wenn HasRoundingExtra).</summary>
        public string RoundingExtraText { get => _roundingExtraText; private set => SetProperty(ref _roundingExtraText, value); }

        // --- Add-Form ---
        private string _newProjektname, _newStart, _newEnd, _newBeschreibung;

        public string NewProjektname { get => _newProjektname; set => SetProperty(ref _newProjektname, value); }
        public string NewStart { get => _newStart; set => SetProperty(ref _newStart, value); }
        public string NewEnd { get => _newEnd; set => SetProperty(ref _newEnd, value); }
        public string NewBeschreibung { get => _newBeschreibung; set => SetProperty(ref _newBeschreibung, value); }

        // --- Bearbeiten (Overlay) ---
        private int? _editingEntryId;

        /// <summary>Id der Buchung, die gerade im Bearbeiten-Overlay offen ist; sonst null. Steuert die Graph-Hervorhebung.</summary>
        public int? EditingEntryId
        {
            get => _editingEntryId;
            private set
            {
                if (SetProperty(ref _editingEntryId, value))
                    UpdateGraphSelection();
            }
        }

        // --- Commands ---
        public DelegateCommand RefreshCommand { get; }

        public DelegateCommand TodayCommand { get; }
        public DelegateCommand AddEntryCommand { get; }
        public DelegateCommand ResetNewFormCommand { get; }
        public DelegateCommand EditEntryCommand { get; }
        public DelegateCommand GoToNextDayCommand { get; }
        public DelegateCommand GoToLastDayCommand { get; }

        public EntriesViewModel()
        {
            RefreshCommand = new DelegateCommand(_ => Refresh());
            ThemeManager.ThemeChanged += (s, e) => BuildGraph();
            TodayCommand = new DelegateCommand(_ => SelectedDate = DateTime.Today.ToString("dd.MM.yyyy"));

            AddEntryCommand = new DelegateCommand(_ => AddEntry(), _ => CanAdd());
            ResetNewFormCommand = new DelegateCommand(_ => ResetNewForm());

            EditEntryCommand = new DelegateCommand(o => BeginEdit(o as EntryItemVM), o => o is EntryItemVM);
            // Jedes geschlossene Overlay (Speichern, Löschen, Abbrechen, Esc) hebt die Graph-Hervorhebung auf.
            OverlayService.Instance.Closed += (s, e) => EditingEntryId = null;

            GoToNextDayCommand = new DelegateCommand(_ =>
            {
                var date = DateTime.TryParseExact(SelectedDate, "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)
                    ? dt
                    : DateTime.Today;
                SelectedDate = date.AddDays(1).ToString("dd.MM.yyyy");
            });

            GoToLastDayCommand = new DelegateCommand(_ =>
            {
                var date = DateTime.TryParseExact(SelectedDate, "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)
                    ? dt
                    : DateTime.Today;
                SelectedDate = date.AddDays(-1).ToString("dd.MM.yyyy");
            });

            // sinnvolle Defaults fürs Hinzufügen
            NewStart = "09:00";
            NewEnd = "10:00";

            // initial laden
            Refresh();
        }

        public override void Refresh()
        {
            var db = MainViewModel.DbInstance;

            // Projekte neu laden (für Dropdowns) und Rundung je Projekt merken
            ProjectNames.Clear();
            var projectsByName = new Dictionary<string, TimeTracker.ProjectRow>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in db.GetProjects())
            {
                ProjectNames.Add(p.Projektname);
                projectsByName[p.Projektname] = p;
            }

            // Einträge des ausgewählten Tages neu laden
            Entries.Clear();

            var date = DateTime.TryParseExact(SelectedDate, "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)
                ? dt
                : DateTime.Today;

            foreach (var e in db.GetTimeEntriesForDate(date))
            {
                var dur = CalcHours(e.Startzeit, e.Endzeit);
                Entries.Add(new EntryItemVM
                {
                    Id = e.Id,
                    Projektname = e.Projektname,
                    Startzeit = e.Startzeit,
                    Endzeit = e.Endzeit,
                    Beschreibung = e.Beschreibung,
                    Dauer = Math.Round(dur, 2),
                    RoundingMinutes = projectsByName.TryGetValue(e.Projektname ?? string.Empty, out var pr) ? pr.RundungMinuten : 0
                });
            }

            // Durch die Rundung pro Projekt dazugekommene Zeit des Tages (Kennzahl "Gerundet") und je Buchung für die Timeline
            _roundingMode = db.GetRoundingMode();
            var roundable = new List<EntryItemVM>();
            var roundingItems = new List<RoundingItem>();
            foreach (var en in Entries)
            {
                if (TryParseTime(en.Startzeit, out var s) && TryParseTime(en.Endzeit, out var end) && end > s)
                {
                    roundable.Add(en);
                    projectsByName.TryGetValue(en.Projektname ?? string.Empty, out var project);
                    roundingItems.Add(new RoundingItem(en.Projektname, project?.Kostentraeger, project?.IstExtern ?? false, date,
                        (int)s.TotalMinutes, (int)Math.Round((end - s).TotalMinutes), en.RoundingMinutes));
                }
            }
            var added = RoundingOptions.AddedMinutesPerBooking(roundingItems, _roundingMode);
            for (int i = 0; i < roundable.Count; i++) roundable[i].RoundingAddedMinutes = added[i];
            int roundingExtra = added.Sum();
            HasRoundingExtra = ShowRounding && roundingExtra > 0;
            RoundingExtraText = HasRoundingExtra ? "+" + FormatSpan(TimeSpan.FromMinutes(roundingExtra)) : null;

            // --- Pausen, Arbeitszeit und Überschneidungen berechnen ---
            // Verglichen wird mit dem spätesten Ende aller bisherigen Buchungen, nicht nur der direkt
            // vorherigen: die kann schon vor einer länger laufenden, parallelen Buchung enden. So zählt
            // als Pause nur, wo gar nichts gebucht ist - genau wie im Git-Graph. Die Arbeitszeit ist die
            // Summe aller Buchungen, parallel gebuchte Zeit zählt also voll.
            var intervals = new List<(TimeSpan Start, TimeSpan End)>();
            foreach (var e in Entries)
            {
                if (TryParseTime(e.Startzeit, out var s) && TryParseTime(e.Endzeit, out var en) && en > s)
                    intervals.Add((s, en));
            }
            intervals.Sort((a, b) => a.Start.CompareTo(b.Start));

            var totalBreak = TimeSpan.Zero;
            int overlaps = 0;
            TimeSpan? coveredUntil = null;
            foreach (var iv in intervals)
            {
                if (coveredUntil.HasValue)
                {
                    if (iv.Start > coveredUntil.Value)
                        totalBreak += iv.Start - coveredUntil.Value;
                    else if (iv.Start < coveredUntil.Value)
                        overlaps++; // beginnt, während noch eine frühere Buchung läuft
                }

                if (!coveredUntil.HasValue || iv.End > coveredUntil.Value)
                    coveredUntil = iv.End;
            }
            TotalBreakHours = Math.Round(totalBreak.TotalHours, 2);
            OverlapCount = overlaps;
            HasOverlaps = overlaps > 0;

            UpdateWorkDay(intervals.Count > 0 ? intervals[0].Start : (TimeSpan?)null, coveredUntil, totalBreak);
            _sapDay = intervals.Count > 0 ? ComputeSapDay(db, date) : null;
            BuildGraph();

            // Defaults im Add-Panel
            if (string.IsNullOrEmpty(NewProjektname) && ProjectNames.Count > 0)
                NewProjektname = ProjectNames[0];

            // --- Sidebar-Aggregate (pro ausgewähltem Tag) ---
            // Mapping Projekt -> Kostenträger
            var projektToKtr = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in db.GetProjects())
                projektToKtr[p.Projektname] = p.Kostentraeger;

            // Summen je Projekt
            SumByProject.Clear();
            foreach (var it in Entries
                .GroupBy(e => e.Projektname)
                .Select(g => new SummaryItem
                {
                    Name = g.Key,
                    Hours = Math.Round(g.Sum(x => x.Dauer), 2),
                    Count = g.Count()
                })
                .OrderByDescending(x => x.Hours))
            {
                SumByProject.Add(it);
            }

            // Summen je Kostenträger
            SumByKTR.Clear();
            foreach (var it in Entries
                .GroupBy(e => projektToKtr.TryGetValue(e.Projektname, out var ktr) ? ktr : "—")
                .Select(g => new SummaryItem
                {
                    Name = g.Key,
                    Hours = Math.Round(g.Sum(x => x.Dauer), 2),
                    Count = g.Count()
                })
                .OrderByDescending(x => x.Hours))
            {
                SumByKTR.Add(it);
            }

            // --- HEUTE-KPIs (unabhängig von SelectedDate) ---

            var todayEntries = db.GetTimeEntriesForDate(date).ToList();
            TodayEntryCount = todayEntries.Count;
            TodayTotalHours = Math.Round(
                todayEntries.Sum(te => CalcHours(te.Startzeit, te.Endzeit)), 2);
        }

        // --- Add ---
        private bool CanAdd()
        {
            return !string.IsNullOrWhiteSpace(NewProjektname)
                   && IsHHmm(NewStart)
                   && IsHHmm(NewEnd)
                   && IsStartBeforeEnd(NewStart, NewEnd);
        }

        private void AddEntry()
        {
            var selectedDate = DateTime.TryParseExact(SelectedDate, "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)
                ? dt
                : DateTime.Today;

            if (!ConfirmIfOverlapping(NewStart, NewEnd, -1))
                return;

            try
            {
                MainViewModel.DbInstance.AddTimeEntry(selectedDate, NewStart, NewEnd, NewProjektname, NewBeschreibung);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Buchung konnte nicht hinzugefügt werden", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            ResetNewForm();
            Refresh();
        }

        private void ResetNewForm()
        {
            NewBeschreibung = string.Empty;
            try
            {
                var end = TimeSpan.ParseExact(NewEnd ?? "10:00", @"hh\:mm", CultureInfo.InvariantCulture);
                var nextStart = end;
                var nextEnd = end + TimeSpan.FromMinutes(30);

                NewStart = nextStart.ToString(@"hh\:mm");
                NewEnd = nextEnd.ToString(@"hh\:mm");
            }
            catch
            {
                NewStart = "09:00";
                NewEnd = "10:00";
            }
        }

        // --- Edit ---
        /// <summary>Öffnet das Bearbeiten-Overlay für eine Buchung.</summary>
        private void BeginEdit(EntryItemVM vm)
        {
            if (vm == null) return;
            EditingEntryId = vm.Id;
            OverlayService.Instance.Show(new EntryEditOverlayViewModel(
                vm.Id,
                vm.Projektname,
                vm.Startzeit,
                vm.Endzeit,
                vm.Beschreibung,
                ProjectNames,
                SaveEdit,
                DeleteEntry));
        }

        /// <summary>Speichert die Änderungen aus dem Overlay. Liefert false, wenn das Overlay offen bleiben soll.</summary>
        private bool SaveEdit(EntryEditOverlayViewModel vm)
        {
            var selectedDate = DateTime.TryParseExact(SelectedDate, "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)
                ? dt
                : DateTime.Today;

            if (!ConfirmIfOverlapping(vm.Start, vm.End, vm.Id))
                return false;

            try
            {
                MainViewModel.DbInstance.UpdateTimeEntry(vm.Id, selectedDate, vm.Start, vm.End, vm.Projektname, vm.Beschreibung);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Buchung konnte nicht gespeichert werden", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            Refresh();
            return true;
        }

        // --- Delete ---
        private readonly IConfirmService _confirm = new MessageBoxConfirmService();

        /// <summary>Verschiebt die Buchung aus dem Bearbeiten-Overlay in den Papierkorb. Liefert false, wenn das Overlay offen bleiben soll.</summary>
        private bool DeleteEntry(EntryEditOverlayViewModel vm)
        {
            if (!_confirm.Confirm(ConfirmTexts.MoveEntryText(vm.Start, vm.End, vm.Projektname), ConfirmTexts.MoveEntryTitle))
                return false;

            MainViewModel.DbInstance.MoveTimeEntryToTrash(vm.Id);
            Refresh();
            return true;
        }

        // --- Helpers ---
        internal static bool IsHHmm(string s)
        {
            return TimeSpan.TryParseExact(
                s,
                new[] { @"hh\:mm", @"h\:mm" },
                CultureInfo.InvariantCulture,
                out _);
        }

        internal static bool IsStartBeforeEnd(string startHHmm, string endHHmm)
        {
            var formats = new[] { @"hh\:mm", @"h\:mm" };
            return TimeSpan.TryParseExact(startHHmm, formats, CultureInfo.InvariantCulture, out var start)
                   && TimeSpan.TryParseExact(endHHmm, formats, CultureInfo.InvariantCulture, out var end)
                   && start < end;
        }

        private static double CalcHours(string startHHmm, string endHHmm)
        {
            var formats = new[] { @"h\:mm", @"hh\:mm", "Hmm", "HHmm" };

            var start = TimeSpan.ParseExact(startHHmm, formats, CultureInfo.InvariantCulture);
            var end = TimeSpan.ParseExact(endHHmm, formats, CultureInfo.InvariantCulture);

            return (end - start).TotalHours;
        }

        /// <summary>
        /// Prüft, ob der angegebene Zeitraum sich mit bestehenden Buchungen des Tages überschneidet.
        /// Bei Überschneidung wird eine Rückfrage angezeigt. Gibt true zurück, wenn fortgefahren werden soll.
        /// </summary>
        /// <param name="excludeId">Id der Buchung, die ignoriert werden soll (beim Bearbeiten), sonst -1.</param>
        private bool ConfirmIfOverlapping(string startHHmm, string endHHmm, int excludeId)
        {
            if (!TryParseTime(startHHmm, out var start) || !TryParseTime(endHHmm, out var end))
                return true; // Formatfehler werden separat abgefangen

            var conflicts = new List<string>();
            foreach (var e in Entries)
            {
                if (e.Id == excludeId)
                    continue;

                if (!TryParseTime(e.Startzeit, out var eStart) || !TryParseTime(e.Endzeit, out var eEnd))
                    continue;

                // Überschneidung, wenn sich die Intervalle berühren/überlappen.
                if (start < eEnd && eStart < end)
                    conflicts.Add($"• {e.Projektname}  ({e.Startzeit}–{e.Endzeit})");
            }

            if (conflicts.Count == 0)
                return true;

            var result = MessageBox.Show(
                "Diese Buchung überschneidet sich mit:\n\n"
                + string.Join("\n", conflicts)
                + "\n\nTrotzdem speichern?",
                "Zeitüberschneidung",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            return result == MessageBoxResult.Yes;
        }

        private static bool TryParseTime(string hhmm, out TimeSpan value)
        {
            var formats = new[] { @"h\:mm", @"hh\:mm", "Hmm", "HHmm" };
            return TimeSpan.TryParseExact(hhmm, formats, CultureInfo.InvariantCulture, out value);
        }

        /// <summary>
        /// Setzt Beginn und Ende des Arbeitstages wie gebucht sowie die real gearbeitete Zeit
        /// (Beginn bis Ende abzüglich der gemachten Pausen).
        /// </summary>
        /// <param name="bookedEnd">Spätestes gebuchtes Ende.</param>
        /// <param name="takenBreak">Summe der Lücken, in denen nichts gebucht ist.</param>
        private void UpdateWorkDay(TimeSpan? start, TimeSpan? bookedEnd, TimeSpan takenBreak)
        {
            HasWorkDay = start.HasValue && bookedEnd.HasValue;
            if (!HasWorkDay)
            {
                WorkDayStart = WorkDayEnd = WorkDayReal = null;
                return;
            }

            WorkDayStart = FormatClock(start.Value);
            WorkDayEnd = FormatClock(bookedEnd.Value);
            var real = bookedEnd.Value - start.Value - takenBreak;
            WorkDayReal = FormatSpan(real > TimeSpan.Zero ? real : TimeSpan.Zero);
        }

        private static string FormatSpan(TimeSpan span) =>
            span.TotalHours >= 1 ? $"{(int)span.TotalHours}h {span.Minutes:00}m" : $"{(int)span.TotalMinutes}m";

        // ── Git-Graph geometry construction ──
        //
        // The layout is row-based like a git log graph: every booking gets its own row, and its
        // start node and label sit side by side at exactly that row's height. Rows follow each
        // other in time order, spaced by a compressed (square-root) function of the elapsed
        // minutes: long bookings and pauses still read as longer, but no longer push the rest of
        // the day off-screen, and every row is guaranteed enough room for its label, so a label
        // never has to be shifted away from the node it belongs to.
        //
        // The trunk (lane 0) runs from the first clock-in to the last clock-out. A booking that
        // overlaps an already running one moves to a side lane (a parallel "branch"): it forks
        // off the trunk into its own column and merges back when it ends. Stretches where nothing
        // is booked at all are drawn as a dashed trunk segment ("Pause"); stretches where only a
        // branch is running as a thin neutral connector, so the thread stays visually continuous
        // without being mislabelled as a break.
        private const double GraphRowHeight = 24;
        private const double GraphLabelHeight = GraphRowHeight - 2;
        private const double GraphNodeGap = 20;
        private const double GraphPixelsPerSqrtMinute = 8;
        private const double GraphLaneSpacing = 22;
        private const double GraphTrunkX = 12;
        private const double GraphNodeDiameter = 12;
        private const double GraphCapDiameter = 14;
        private const double GraphNodeHitSize = 18;
        private const double GraphCapGap = 22;
        private const double GraphCurveReach = 24;
        private const double GraphLabelGap = 8;
        private const double GraphPauseLabelMinMinutes = 2;

        // Graph colours follow the current theme (the graph is rebuilt when it changes).
        private static IReadOnlyList<Color> _graphPaletteSource;
        private static SolidColorBrush[] _graphBrushes;

        private static SolidColorBrush[] GraphBrushes
        {
            get
            {
                var palette = ThemeManager.DataPalette;
                if (!ReferenceEquals(palette, _graphPaletteSource))
                {
                    _graphBrushes = palette.Select(CreateFrozenBrush).ToArray();
                    _graphPaletteSource = palette;
                }
                return _graphBrushes;
            }
        }

        private static Brush GraphBreakBrush => ThemeManager.GetBrush("Theme.TextSubtle");
        private static Brush GraphEndpointBrush => ThemeManager.GetBrush("Theme.Text");
        private static Brush GraphSapBrush => ThemeManager.GetBrush("Theme.Data5");

        // Same colour as the card behind the graph: the ring it draws around each node cuts a
        // small gap into the line, which makes nodes on a busy line easier to tell apart.
        private static Brush GraphBackgroundBrush => ThemeManager.GetBrush("Theme.Card");
        private static readonly DoubleCollection GraphBreakDashes = CreateFrozenDashes(3, 3);

        private static SolidColorBrush CreateFrozenBrush(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        private static DoubleCollection CreateFrozenDashes(params double[] values)
        {
            var d = new DoubleCollection(values);
            d.Freeze();
            return d;
        }

        private static string N(double v) => v.ToString("F1", CultureInfo.InvariantCulture);

        private static string LineData(double x1, double y1, double x2, double y2) =>
            $"M{N(x1)},{N(y1)} L{N(x2)},{N(y2)}";

        /// <summary>One path for a branch: curve off the trunk, straight down its lane, curve back in.</summary>
        private static string BranchData(double laneX, double forkY, double y1, double y2, double mergeY)
        {
            double forkMid = (forkY + y1) / 2, mergeMid = (y2 + mergeY) / 2;
            return $"M{N(GraphTrunkX)},{N(forkY)} C{N(GraphTrunkX)},{N(forkMid)} {N(laneX)},{N(forkMid)} {N(laneX)},{N(y1)}"
                 + $" L{N(laneX)},{N(y2)} C{N(laneX)},{N(mergeMid)} {N(GraphTrunkX)},{N(mergeMid)} {N(GraphTrunkX)},{N(mergeY)}";
        }

        private static string FormatClock(TimeSpan t) => t.ToString(@"hh\:mm", CultureInfo.InvariantCulture);

        private static string FormatTimeRange(TimeSpan from, TimeSpan to) => FormatClock(from) + "–" + FormatClock(to);

        private static string FormatGraphDuration(TimeSpan span)
        {
            if (span.TotalHours >= 1)
                return $"{(int)span.TotalHours}h {span.Minutes:00}m";
            return $"{Math.Max(1, (int)span.TotalMinutes)}m";
        }

        /// <summary>Deterministic across runs (unlike string.GetHashCode), so colours stay stable.</summary>
        private static int StableHash(string s)
        {
            unchecked
            {
                int h = 17;
                foreach (char c in s ?? string.Empty)
                    h = h * 31 + c;
                return h & 0x7FFFFFFF;
            }
        }

        private static GraphNode CreateEntryNode(double x, double y, Brush fill, string toolTip, EntryItemVM entry) =>
            new GraphNode
            {
                Left = x - GraphNodeHitSize / 2,
                Top = y - GraphNodeHitSize / 2,
                HitSize = GraphNodeHitSize,
                Diameter = GraphNodeDiameter,
                Fill = fill,
                Stroke = GraphBackgroundBrush,
                ToolTip = toolTip,
                Entry = entry
            };

        private static GraphNode CreateCapNode(double y, string toolTip) =>
            new GraphNode
            {
                Left = GraphTrunkX - GraphNodeHitSize / 2,
                Top = y - GraphNodeHitSize / 2,
                HitSize = GraphNodeHitSize,
                Diameter = GraphCapDiameter,
                Fill = GraphBackgroundBrush,
                Stroke = GraphEndpointBrush,
                ToolTip = toolTip
            };

        private RoundingMode _roundingMode;

        /// <summary>SAP-Ergebnis des angezeigten Tages (null: keine Buchungen oder Berechnung nicht möglich).</summary>
        private SapDayResult _sapDay;

        /// <summary>
        /// Rechnet die SAP-Verrechnung des Monats wie die SAP-Seite und liefert den Tag. Fehler dürfen die
        /// Stundenbuchung nie zerstören: dann gibt es einfach keine SAP-Zeit am Tagesende.
        /// </summary>
        private static SapDayResult ComputeSapDay(TimeTracker db, DateTime date)
        {
            try
            {
                var month = new DateTime(date.Year, date.Month, 1);
                var last = month.AddMonths(1).AddDays(-1);
                var carriers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in db.GetProjects())
                    carriers[p.Projektname] = p.Kostentraeger;
                var inputs = new List<SapBookingInput>();
                foreach (var e in db.GetTimeEntriesBetween(SapBookingViewModel.CarryStart(month), last))
                {
                    if (!TryParseTime(e.Startzeit, out var s) || !TryParseTime(e.Endzeit, out var en) || en <= s)
                        continue;
                    inputs.Add(new SapBookingInput
                    {
                        Date = e.Datum,
                        StartMin = (int)s.TotalMinutes,
                        EndMin = (int)en.TotalMinutes,
                        Project = e.Projektname,
                        Carrier = carriers.TryGetValue(e.Projektname ?? string.Empty, out var ktr) ? ktr : null,
                        IsExternal = e.IstExtern,
                        RoundingMinutes = e.RundungMinuten
                    });
                }
                var result = SapBookingCalculator.Calculate(inputs, month, db.GetWorkCalendar().IsNonWorkingDay, db.GetMaxWeekHours(),
                    db.GetRoundingMode());
                return result.Days.FirstOrDefault(d => d.Date.Date == date.Date);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string BuildSapExtensionTip(SapDayResult d, TimeSpan ownEnd, TimeSpan sapEnd, string extDuration)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append($"Im SAP länger als gebucht\n{FormatClock(ownEnd)} → {FormatClock(sapEnd)} · +{extDuration}");
            if (d.RoundingExtendedMin > 0.5)
                sb.Append($"\nAufrundung: +{(int)Math.Round(d.RoundingExtendedMin)} min (im SAP zu buchen)");
            if (d.SurplusExtendedMin > 0.5)
                sb.Append($"\nÜberschuss abgebaut: +{(int)Math.Round(d.SurplusExtendedMin)} min (parallele externe Projekte)");
            if (d.AddedBreakMin > 0.5)
                sb.Append($"\nPause ergänzt: +{(int)Math.Round(d.AddedBreakMin)} min");
            if (d.CarriedInMin > 0.5)
            {
                string from = string.Join(", ", d.CarriedInFrom.Select(f => f.ToString("ddd dd.MM.", CultureInfo.CurrentCulture)));
                sb.Append($"\nVon Vortagen übernommen: +{(int)Math.Round(d.CarriedInMin)} min" + (from.Length > 0 ? $" ({from})" : string.Empty));
            }
            if (d.CarriedOutMin > 0.5)
                sb.Append($"\n{(d.IsWeekLimited ? "Wochenstunden erreicht" : "Tagesgrenze 10 h")}: {(int)Math.Round(d.CarriedOutMin)} min auf den nächsten Arbeitstag mit Buchungen übertragen");
            sb.Append("\nGestrichelt: Zeit, die nur im SAP dazukommt; die Buchungen bleiben unverändert.");
            return sb.ToString();
        }

        private void BuildGraph()
        {
            GraphEdges.Clear();
            GraphNodes.Clear();
            GraphLabels.Clear();

            var parsed = new List<(TimeSpan Start, TimeSpan End, EntryItemVM Source)>();
            foreach (var e in Entries)
            {
                if (TryParseTime(e.Startzeit, out var s) && TryParseTime(e.Endzeit, out var en) && en > s)
                    parsed.Add((s, en, e));
            }

            // Id as last tie-breaker: bookings with identical times (parallel Quick Select slots)
            // keep a stable order instead of swapping rows/lanes on every refresh.
            var intervals = parsed.OrderBy(iv => iv.Start).ThenBy(iv => iv.End).ThenBy(iv => iv.Source.Id).ToList();

            HasGraphEntries = intervals.Count > 0;
            if (intervals.Count == 0)
            {
                GraphWidth = 0;
                GraphHeight = 0;
                return;
            }

            // Lane assignment via interval-graph coloring (sweep by start time). A side lane is
            // only handed out while every lower lane - in particular the trunk - is busy, so a
            // branch always has a running trunk booking to fork off from.
            var active = new List<(int Lane, TimeSpan End)>();
            var lanes = new int[intervals.Count];
            int maxLane = 0;
            for (int i = 0; i < intervals.Count; i++)
            {
                var iv = intervals[i];
                active.RemoveAll(a => a.End <= iv.Start);
                int lane = 0;
                while (active.Any(a => a.Lane == lane)) lane++;
                lanes[i] = lane;
                active.Add((lane, iv.End));
                if (lane > maxLane) maxLane = lane;
            }

            // Row layout. Every distinct start/end time gets a row; bookings starting at the same
            // time each get a row of their own below it (they all carry a label), stacked in lane
            // order. End nodes sit on the first row of their time.
            var timePoints = intervals.SelectMany(iv => new[] { iv.Start, iv.End }).Distinct().OrderBy(t => t).ToList();
            var timeY = new Dictionary<TimeSpan, double>();
            var startY = new double[intervals.Count];
            var rowYs = new List<double>();
            var pauses = new HashSet<(TimeSpan From, TimeSpan To)>();

            double capTopY = GraphCapDiameter / 2 + 1;
            double y = capTopY + GraphCapGap;
            for (int ti = 0; ti < timePoints.Count; ti++)
            {
                var t = timePoints[ti];
                if (ti > 0)
                {
                    var prev = timePoints[ti - 1];
                    double minutes = (t - prev).TotalMinutes;
                    double minGap;
                    if (!intervals.Any(iv => iv.Start < t && iv.End > prev))
                    {
                        // Nothing booked: a pause. A labelled pause needs room for its own label
                        // row between the rows above and below it.
                        pauses.Add((prev, t));
                        minGap = minutes >= GraphPauseLabelMinMinutes ? 2 * GraphRowHeight : GraphNodeGap;
                    }
                    else
                    {
                        minGap = intervals.Any(iv => iv.Start == prev) ? GraphRowHeight : GraphNodeGap;
                    }
                    y += Math.Max(minGap, GraphPixelsPerSqrtMinute * Math.Sqrt(minutes));
                }

                timeY[t] = y;
                rowYs.Add(y);
                bool isFirstStart = true;
                for (int i = 0; i < intervals.Count; i++)
                {
                    if (intervals[i].Start != t) continue;
                    if (!isFirstStart)
                    {
                        y += GraphRowHeight;
                        rowYs.Add(y);
                    }
                    startY[i] = y;
                    isFirstStart = false;
                }
            }

            double RowAbove(double yy)
            {
                double found = double.NaN;
                foreach (var ry in rowYs)
                {
                    if (ry >= yy) break;
                    found = ry;
                }
                return found;
            }

            double RowBelow(double yy)
            {
                foreach (var ry in rowYs)
                    if (ry > yy) return ry;
                return double.NaN;
            }

            var projectBrushes = new Dictionary<string, SolidColorBrush>();
            var usedColors = new HashSet<int>();
            SolidColorBrush BrushFor(string project)
            {
                if (projectBrushes.TryGetValue(project, out var b))
                    return b;

                // The colour is derived from the project name so a project keeps the same colour
                // from day to day; only if another project of the same day already took it, the
                // next free one is used, so two projects shown together never share a colour.
                int idx = StableHash(project) % GraphBrushes.Length;
                for (int n = 0; n < GraphBrushes.Length && usedColors.Contains(idx); n++)
                    idx = (idx + 1) % GraphBrushes.Length;
                usedColors.Add(idx);
                b = GraphBrushes[idx];
                projectBrushes[project] = b;
                return b;
            }

            // Drawing order: neutral trunk pieces first, then branches, then trunk bookings on
            // top, so fork/merge curves tuck in underneath the coloured trunk line.
            var trunkEdges = new List<GraphEdge>();
            var branchEdges = new List<GraphEdge>();
            var entryEdges = new List<GraphEdge>();
            var labels = new List<GraphLabel>();

            // Lowest point at which a branch ending at a given time rejoins the trunk.
            var mergeYByEnd = new Dictionary<TimeSpan, double>();

            // Gaps between two rows (keyed by the upper row) that a fork curve or a merge curve
            // runs through. If a branch merges into the same gap another one forks out of, both
            // curves get half of it, so they meet on the trunk instead of crossing each other.
            var forkGaps = new HashSet<double>();
            var mergeGaps = new HashSet<double>();
            for (int i = 0; i < intervals.Count; i++)
            {
                if (lanes[i] == 0) continue;
                forkGaps.Add(RowAbove(startY[i]));
                mergeGaps.Add(timeY[intervals[i].End]);
            }

            // Nodes where a booking on some lane starts; a booking that ends exactly where the
            // next one on the same lane starts shares that node rather than stacking a second,
            // hidden button underneath it.
            var startSpots = new HashSet<(int Lane, double Y)>();
            for (int i = 0; i < intervals.Count; i++)
                startSpots.Add((lanes[i], startY[i]));

            double lowestY = timeY[timePoints[timePoints.Count - 1]];
            for (int i = 0; i < intervals.Count; i++)
            {
                var iv = intervals[i];
                int lane = lanes[i];
                double x = GraphTrunkX + lane * GraphLaneSpacing;
                double y1 = startY[i], y2 = timeY[iv.End];
                var brush = BrushFor(iv.Source.Projektname);

                if (lane == 0)
                {
                    entryEdges.Add(new GraphEdge { Geometry = LineData(x, y1, x, y2), Stroke = brush, StrokeThickness = 3 });
                }
                else
                {
                    // Fork off the trunk no further up than the row above and merge back no
                    // further down than the row below, so a curve never sweeps past other rows.
                    double above = RowAbove(y1), below = RowBelow(y2);
                    double forkReach = double.IsNaN(above)
                        ? GraphCurveReach
                        : Math.Min(GraphCurveReach, (y1 - above) / (mergeGaps.Contains(above) ? 2 : 1));
                    double mergeReach = double.IsNaN(below)
                        ? GraphCurveReach
                        : Math.Min(GraphCurveReach, (below - y2) / (forkGaps.Contains(y2) ? 2 : 1));
                    double forkY = y1 - forkReach, mergeY = y2 + mergeReach;
                    branchEdges.Add(new GraphEdge { Geometry = BranchData(x, forkY, y1, y2, mergeY), Stroke = brush, StrokeThickness = 3 });
                    lowestY = Math.Max(lowestY, mergeY);
                    mergeYByEnd[iv.End] = mergeYByEnd.TryGetValue(iv.End, out var m) ? Math.Max(m, mergeY) : mergeY;
                }

                string range = FormatTimeRange(iv.Start, iv.End);
                string duration = FormatGraphDuration(iv.End - iv.Start);
                bool hasDescription = !string.IsNullOrWhiteSpace(iv.Source.Beschreibung);

                // Nur Texte: Rundung wird nur angezeigt, wenn der Schalter an ist und tatsächlich aufgerundet wird.
                int lengthMin = (int)Math.Round((iv.End - iv.Start).TotalMinutes);
                int addedMin = ShowRounding ? iv.Source.RoundingAddedMinutes : 0;
                string durationText = duration;
                string roundingLine = string.Empty;
                if (addedMin > 0)
                {
                    string roundedText = FormatGraphDuration(TimeSpan.FromMinutes(lengthMin + addedMin));
                    durationText = $"{duration} → {roundedText} (+{FormatGraphDuration(TimeSpan.FromMinutes(addedMin))} gerundet)";
                    roundingLine = _roundingMode == RoundingMode.DailyTotal
                        ? $"\nGerundet: {roundedText} (auf die Tagessumme aufgerundet)"
                        : $"\nGerundet: {roundedText} (Rundung {iv.Source.RoundingMinutes} min)";
                }

                string tooltip = $"{iv.Source.Projektname}\n{range} · {duration}"
                                 + roundingLine
                                 + (hasDescription ? "\n" + iv.Source.Beschreibung : string.Empty)
                                 + "\nKlicken zum Bearbeiten";

                GraphNodes.Add(CreateEntryNode(x, y1, brush, tooltip, iv.Source));
                if (!startSpots.Contains((lane, y2)))
                    GraphNodes.Add(CreateEntryNode(x, y2, brush, tooltip, iv.Source));

                labels.Add(new GraphLabel
                {
                    Top = y1 - GraphLabelHeight / 2,
                    Height = GraphLabelHeight,
                    TimeText = range,
                    Title = iv.Source.Projektname,
                    Detail = hasDescription ? $"{durationText} · {iv.Source.Beschreibung}" : durationText,
                    Brush = brush,
                    ToolTip = tooltip,
                    Entry = iv.Source
                });
            }

            // Trunk stretches without a trunk booking: dashed where nothing is booked at all (a
            // real pause), thin and solid where only a branch is running. Checked per pair of
            // neighbouring time points, so a pause after a branch ends is still recognised as one.
            for (int ti = 1; ti < timePoints.Count; ti++)
            {
                var from = timePoints[ti - 1];
                var to = timePoints[ti];
                bool trunkBusy = false;
                for (int i = 0; i < intervals.Count && !trunkBusy; i++)
                    trunkBusy = lanes[i] == 0 && intervals[i].Start < to && intervals[i].End > from;
                if (trunkBusy)
                    continue;

                bool isPause = pauses.Contains((from, to));
                double y1 = timeY[from], y2 = timeY[to];

                // A pause only starts to look like one once every branch that ended with it has
                // curved back into the trunk; up to that point the trunk stays a plain connector.
                double dashFromY = y1;
                if (isPause && mergeYByEnd.TryGetValue(from, out var mergedY))
                    dashFromY = Math.Min(Math.Max(y1, mergedY), y2);

                if (dashFromY > y1 || !isPause)
                    trunkEdges.Add(new GraphEdge { Geometry = LineData(GraphTrunkX, y1, GraphTrunkX, isPause ? dashFromY : y2), Stroke = GraphBreakBrush, StrokeThickness = 1.5 });
                if (isPause)
                    trunkEdges.Add(new GraphEdge { Geometry = LineData(GraphTrunkX, dashFromY, GraphTrunkX, y2), Stroke = GraphBreakBrush, StrokeThickness = 2, Dashes = GraphBreakDashes });

                if (isPause && (to - from).TotalMinutes >= GraphPauseLabelMinMinutes)
                {
                    string duration = FormatGraphDuration(to - from);
                    labels.Add(new GraphLabel
                    {
                        Top = (y1 + y2) / 2 - GraphLabelHeight / 2,
                        Height = GraphLabelHeight,
                        TimeText = FormatTimeRange(from, to),
                        Title = "Pause",
                        Detail = duration,
                        Brush = GraphBreakBrush,
                        ToolTip = $"Pause\n{FormatTimeRange(from, to)} · {duration}"
                    });
                }
            }

            // Day start/end caps sit just outside the first and last row, so they never cover
            // (and swallow clicks on) a booking's own node.
            var dayStart = timePoints[0];
            var dayEnd = timePoints[timePoints.Count - 1];
            double capBottomY = lowestY + GraphCapGap;
            trunkEdges.Add(new GraphEdge { Geometry = LineData(GraphTrunkX, capTopY, GraphTrunkX, timeY[dayStart]), Stroke = GraphBreakBrush, StrokeThickness = 1.5 });

            // Im SAP verlängertes Tagesende (Aufrundung, abgebauter Überschuss, ergänzte Pause, übernommene Zeit): gestrichelt anfügen.
            // Nur wenn der Tag eigene Buchungen hat und im SAP wirklich später endet als die letzte Buchung.
            double extMin = _sapDay != null && _sapDay.HasOwnBookings ? _sapDay.SapEndMin - dayEnd.TotalMinutes : 0;
            if (extMin > 0.5)
            {
                var sapEnd = TimeSpan.FromMinutes(_sapDay.SapEndMin);
                double extStartY = lowestY;
                double extY = extStartY + Math.Max(2 * GraphRowHeight, GraphPixelsPerSqrtMinute * Math.Sqrt(extMin));
                string extDuration = FormatGraphDuration(TimeSpan.FromMinutes(extMin));
                string extTip = BuildSapExtensionTip(_sapDay, dayEnd, sapEnd, extDuration);

                trunkEdges.Add(new GraphEdge { Geometry = LineData(GraphTrunkX, timeY[dayEnd], GraphTrunkX, extStartY), Stroke = GraphBreakBrush, StrokeThickness = 1.5 });
                trunkEdges.Add(new GraphEdge { Geometry = LineData(GraphTrunkX, extStartY, GraphTrunkX, extY), Stroke = GraphSapBrush, StrokeThickness = 3, Dashes = GraphBreakDashes });
                trunkEdges.Add(new GraphEdge { Geometry = LineData(GraphTrunkX, extY, GraphTrunkX, extY + GraphCapGap), Stroke = GraphBreakBrush, StrokeThickness = 1.5 });
                GraphNodes.Add(new GraphNode
                {
                    Left = GraphTrunkX - GraphNodeHitSize / 2,
                    Top = extY - GraphNodeHitSize / 2,
                    HitSize = GraphNodeHitSize,
                    Diameter = GraphNodeDiameter,
                    Fill = GraphBackgroundBrush,
                    Stroke = GraphSapBrush,
                    ToolTip = extTip
                });
                labels.Add(new GraphLabel
                {
                    Top = (extStartY + extY) / 2 - GraphLabelHeight / 2,
                    Height = GraphLabelHeight,
                    TimeText = FormatTimeRange(dayEnd, sapEnd),
                    Title = "Im SAP",
                    Detail = $"+{extDuration} · Ende {FormatClock(sapEnd)}",
                    Brush = GraphSapBrush,
                    ToolTip = extTip
                });
                capBottomY = extY + GraphCapGap;
                GraphNodes.Add(CreateCapNode(capBottomY, $"Ende im SAP {FormatClock(sapEnd)}"));
            }
            else
            {
                trunkEdges.Add(new GraphEdge { Geometry = LineData(GraphTrunkX, timeY[dayEnd], GraphTrunkX, capBottomY), Stroke = GraphBreakBrush, StrokeThickness = 1.5 });
                GraphNodes.Add(CreateCapNode(capBottomY, $"Ende {FormatClock(dayEnd)}"));
            }
            GraphNodes.Add(CreateCapNode(capTopY, $"Beginn {FormatClock(dayStart)}"));

            foreach (var edge in trunkEdges.Concat(branchEdges).Concat(entryEdges))
                GraphEdges.Add(edge);
            foreach (var label in labels.OrderBy(l => l.Top))
                GraphLabels.Add(label);

            GraphWidth = GraphTrunkX + maxLane * GraphLaneSpacing + GraphNodeHitSize / 2 + GraphLabelGap;
            GraphHeight = capBottomY + GraphNodeHitSize / 2;
            UpdateGraphSelection();
        }

        /// <summary>Hebt Knoten und Label der Buchung hervor, die gerade im Bearbeiten-Overlay offen ist.</summary>
        private void UpdateGraphSelection()
        {
            foreach (var node in GraphNodes)
                node.IsSelected = EditingEntryId.HasValue && node.Entry != null && node.Entry.Id == EditingEntryId.Value;
            foreach (var label in GraphLabels)
                label.IsSelected = EditingEntryId.HasValue && label.Entry != null && label.Entry.Id == EditingEntryId.Value;
        }
    }

    internal sealed class EntryItemVM : BindableBase
    {
        private int _id;
        private string _projektname, _start, _end, _beschreibung;
        private double _dauer;
        private int _roundingMinutes;

        public int Id { get => _id; set => SetProperty(ref _id, value); }
        public string Projektname { get => _projektname; set => SetProperty(ref _projektname, value); }
        public string Startzeit { get => _start; set => SetProperty(ref _start, value); }
        public string Endzeit { get => _end; set => SetProperty(ref _end, value); }
        public string Beschreibung { get => _beschreibung; set => SetProperty(ref _beschreibung, value); }
        public double Dauer { get => _dauer; set => SetProperty(ref _dauer, value); }

        /// <summary>Rundungseinheit des Projekts in Minuten (0 = aus).</summary>
        public int RoundingMinutes { get => _roundingMinutes; set => SetProperty(ref _roundingMinutes, value); }
        /// <summary>Minuten, die die Rundung dieser Buchung zuschlägt (bei der Tagessumme nur die letzte des Kostenträgers).</summary>
        public int RoundingAddedMinutes { get; set; }
    }

    internal sealed class SummaryItem : BindableBase
    {
        private string _name;
        private double _hours;
        private int _count;

        public string Name { get => _name; set => SetProperty(ref _name, value); }
        public double Hours { get => _hours; set => SetProperty(ref _hours, value); }
        public int Count { get => _count; set => SetProperty(ref _count, value); }
    }

    /// <summary>Eine Kante (Trunk-, Branch- oder Pausen-Linie) der Git-Graph-Timeline.</summary>
    internal sealed class GraphEdge
    {
        public string Geometry { get; set; }
        public Brush Stroke { get; set; }
        public double StrokeThickness { get; set; }
        public DoubleCollection Dashes { get; set; }
    }

    /// <summary>Ein Knoten (Buchungsstart/-ende oder Tagesendpunkt) der Git-Graph-Timeline.</summary>
    internal sealed class GraphNode : BindableBase
    {
        private bool _isSelected;

        /// <summary>Linke obere Ecke der (größeren, unsichtbaren) Klickfläche um den Knoten.</summary>
        public double Left { get; set; }
        public double Top { get; set; }
        public double HitSize { get; set; }
        public double Diameter { get; set; }
        public Brush Fill { get; set; }
        public Brush Stroke { get; set; }
        public string ToolTip { get; set; }

        /// <summary>Die zugehörige Buchung; null bei den Beginn-/Ende-Markern (nicht klickbar).</summary>
        public EntryItemVM Entry { get; set; }

        /// <summary>True, solange die zugehörige Buchung im Bearbeiten-Overlay offen ist.</summary>
        public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
    }

    /// <summary>Eine Label-Zeile (Zeitspanne, Projekt, Dauer + Beschreibung bzw. Pausenlänge) neben dem Graph.</summary>
    internal sealed class GraphLabel : BindableBase
    {
        private bool _isSelected;

        public double Top { get; set; }
        public double Height { get; set; }
        public string TimeText { get; set; }
        public string Title { get; set; }
        public string Detail { get; set; }
        public Brush Brush { get; set; }
        public string ToolTip { get; set; }

        /// <summary>Die zugehörige Buchung; null bei Pausen (nicht klickbar).</summary>
        public EntryItemVM Entry { get; set; }

        /// <summary>True, solange die zugehörige Buchung im Bearbeiten-Overlay offen ist.</summary>
        public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
    }
}