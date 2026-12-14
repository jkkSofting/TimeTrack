using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Zeitmanagement.Helpers;
using Zeitmanagement.Helpers.Plugins;
using Zeitmanagement.MVVM;

namespace Zeitmanagement.ViewModel
{
    internal class StartupModeOption
    {
        public StartupMode Value { get; }
        public string Label { get; }

        public StartupModeOption(StartupMode value, string label)
        {
            Value = value;
            Label = label;
        }

        public override string ToString() => Label;
    }

    internal sealed class RoundingModeOption
    {
        public RoundingModeOption(RoundingMode value, string label)
        {
            Value = value;
            Label = label;
        }

        public RoundingMode Value { get; }
        public string Label { get; }

        public override string ToString() => Label;
    }

    /// <summary>A theme as offered in the settings, with previews of its light and dark variant.</summary>
    internal class ThemeOption
    {
        public ThemeOption(AppTheme theme)
        {
            Theme = theme;
            Name = ThemeManager.DisplayName(theme);
            IsSeasonal = ThemeManager.IsSeasonal(theme);
            Light = new ThemePreview(ThemeManager.LoadPalette(theme, dark: false));
            Dark = new ThemePreview(ThemeManager.LoadPalette(theme, dark: true));
        }

        public AppTheme Theme { get; }
        public string Name { get; }
        public bool IsSeasonal { get; }
        public ThemePreview Light { get; }
        public ThemePreview Dark { get; }
    }

    /// <summary>The few colours of a palette the mini preview on a theme tile needs.</summary>
    internal class ThemePreview
    {
        public ThemePreview(ResourceDictionary palette)
        {
            Background = (Brush)palette["Theme.AppBackground"];
            Sidebar = (Brush)palette["Theme.Sidebar"];
            Card = (Brush)palette["Theme.Card"];
            CardBorder = (Brush)palette["Theme.CardBorder"];
            Accent = (Brush)palette["Theme.Accent"];
            Text = (Brush)palette["Theme.TextSubtle"];
        }

        public Brush Background { get; }
        public Brush Sidebar { get; }
        public Brush Card { get; }
        public Brush CardBorder { get; }
        public Brush Accent { get; }
        public Brush Text { get; }
    }

    /// <summary>Eine Zeile der Urlaubsliste in den Einstellungen.</summary>
    internal sealed class VacationRowViewModel
    {
        public VacationRowViewModel(VacationPeriod period, Action<VacationPeriod> delete)
        {
            Period = period;
            var days = (period.To.Date - period.From.Date).Days + 1;
            Text = period.From.Date == period.To.Date
                ? period.From.ToString("ddd dd.MM.yyyy")
                : period.From.ToString("dd.MM.yyyy") + " – " + period.To.ToString("dd.MM.yyyy") + "  (" + days + " Tage)";
            Note = string.IsNullOrWhiteSpace(period.Note) ? null : "  ·  " + period.Note;
            DeleteCommand = new DelegateCommand(_ => delete(period));
        }

        public VacationPeriod Period { get; }
        public string Text { get; }
        public string Note { get; }
        public DelegateCommand DeleteCommand { get; }
    }

    internal class SettingsViewModel : BaseViewModel
    {
        // ---------- Arbeitskalender: Bundesland und Urlaub (werden sofort gespeichert, ohne "Speichern") ----------

        public IReadOnlyList<FederalState> FederalStateOptions => GermanHolidays.States;

        private string _selectedFederalState = string.Empty;

        /// <summary>Kürzel des Bundeslands für die gesetzlichen Feiertage; leer = nur bundesweite.</summary>
        public string SelectedFederalState
        {
            get => _selectedFederalState;
            set
            {
                var code = GermanHolidays.NormalizeState(value);
                if (!SetProperty(ref _selectedFederalState, code)) return;
                if (!_loadingCalendar) MainViewModel.DbInstance?.SetFederalState(code);
            }
        }

        private bool _loadingCalendar;

        public ObservableCollection<VacationRowViewModel> Vacations { get; } = new ObservableCollection<VacationRowViewModel>();

        private DateTime? _newVacationFrom;
        public DateTime? NewVacationFrom
        {
            get => _newVacationFrom;
            set { if (SetProperty(ref _newVacationFrom, value)) AddVacationCommand?.RaiseCanExecuteChanged(); }
        }

        private DateTime? _newVacationTo;
        public DateTime? NewVacationTo
        {
            get => _newVacationTo;
            set { if (SetProperty(ref _newVacationTo, value)) AddVacationCommand?.RaiseCanExecuteChanged(); }
        }

        private string _newVacationNote;
        public string NewVacationNote { get => _newVacationNote; set => SetProperty(ref _newVacationNote, value); }

        public DelegateCommand AddVacationCommand { get; private set; }

        // Grenzen erst beim Speichern, sonst würde schon beim Tippen eingegriffen.
        private int _maxWeekHours = SapBookingCalculator.DefaultMaxWeekHours;
        /// <summary>Höchste Arbeitszeit pro Woche; die SAP-Verrechnung bucht nicht mehr.</summary>
        public int MaxWeekHours
        {
            get => _maxWeekHours;
            set => SetProperty(ref _maxWeekHours, value);
        }

        private void LoadCalendar()
        {
            var db = MainViewModel.DbInstance;
            if (db == null) return;
            _loadingCalendar = true;
            try { SelectedFederalState = db.GetFederalState(); }
            finally { _loadingCalendar = false; }

            Vacations.Clear();
            foreach (var v in db.GetVacations())
                Vacations.Add(new VacationRowViewModel(v, DeleteVacation));
        }

        private void AddVacation()
        {
            if (!NewVacationFrom.HasValue) return;
            MainViewModel.DbInstance.AddVacation(NewVacationFrom.Value, NewVacationTo ?? NewVacationFrom.Value, NewVacationNote);
            NewVacationFrom = null;
            NewVacationTo = null;
            NewVacationNote = null;
            LoadCalendar();
        }

        private void DeleteVacation(VacationPeriod period)
        {
            MainViewModel.DbInstance.DeleteVacation(period.Id);
            LoadCalendar();
        }

        public IReadOnlyList<RoundingModeOption> RoundingModeOptions { get; } = new List<RoundingModeOption>
        {
            new RoundingModeOption(RoundingMode.DailyTotal, "die Tagessumme je Kostenträger (Standard)"),
            new RoundingModeOption(RoundingMode.PerBooking, "jede einzelne Buchung"),
        };

        private RoundingMode _selectedRoundingMode;
        /// <summary>Worauf die Rundung der Projekte angewendet wird.</summary>
        public RoundingMode SelectedRoundingMode
        {
            get => _selectedRoundingMode;
            set => SetProperty(ref _selectedRoundingMode, value);
        }

        public IReadOnlyList<ThemeOption> ThemeOptions { get; } =
            ThemeManager.AllThemes.Select(theme => new ThemeOption(theme)).ToList();

        /// <summary>The chosen colour scheme. Takes effect (and is stored) right away, without "Speichern".</summary>
        public ThemeOption SelectedTheme
        {
            get => ThemeOptions.FirstOrDefault(option => option.Theme == ThemeManager.Selected);
            set
            {
                if (value == null || value.Theme == ThemeManager.Selected)
                    return;

                Properties.Settings.Default.Theme = value.Theme.ToString();
                Properties.Settings.Default.Save();
            }
        }

        // Hell / Dunkel / Wie Windows as three radio buttons; takes effect (and is stored) right away.
        public bool IsModeSystem
        {
            get => ThemeManager.SelectedMode == ThemeMode.System;
            set { if (value) SetThemeMode(ThemeMode.System); }
        }

        public bool IsModeLight
        {
            get => ThemeManager.SelectedMode == ThemeMode.Light;
            set { if (value) SetThemeMode(ThemeMode.Light); }
        }

        public bool IsModeDark
        {
            get => ThemeManager.SelectedMode == ThemeMode.Dark;
            set { if (value) SetThemeMode(ThemeMode.Dark); }
        }

        private static void SetThemeMode(ThemeMode mode)
        {
            if (mode == ThemeManager.SelectedMode)
                return;

            Properties.Settings.Default.ThemeMode = mode.ToString();
            Properties.Settings.Default.Save();
        }

        /// <summary>Holiday themes switch on by themselves around the holidays. Takes effect right away.</summary>
        public bool SeasonalThemesEnabled
        {
            get => Properties.Settings.Default.SeasonalThemesEnabled;
            set
            {
                if (value == Properties.Settings.Default.SeasonalThemesEnabled)
                    return;

                Properties.Settings.Default.SeasonalThemesEnabled = value;
                Properties.Settings.Default.Save();
            }
        }

        public string SeasonalThemesHint { get; } =
            $"Halloween, Weihnachten und Ostern erscheinen automatisch {ThemeManager.SeasonDaysBefore} Tage vor bis {ThemeManager.SeasonDaysAfter} Tage nach dem Fest; GTA VI und Star Wars sind jederzeit auswählbar; GTA VI erscheint automatisch nur vom 19.11. bis 30.11.{ThemeManager.GtaViYear}, Star Wars nur am 4. Mai.";

        /// <summary>Which theme and variant is shown right now, and why if it isn't simply the chosen one.</summary>
        public string ThemeStatusText
        {
            get
            {
                var variant = ThemeManager.IsDark ? "dunkel" : "hell";
                if (ThemeManager.SelectedMode == ThemeMode.System)
                    variant += " wie in Windows";

                var text = $"Gerade aktiv: {ThemeManager.DisplayName(ThemeManager.Effective)}, {variant}";
                var season = ThemeManager.ActiveSeason;
                if (season != null && season != ThemeManager.Selected)
                {
                    var range = ThemeManager.SeasonRange(season.Value, DateTime.Today.Year);
                    text += range.From == range.To ? $" – automatisch am {range.To:dd.MM.}" : $" – automatisch bis {range.To:dd.MM.}";
                }

                return text;
            }
        }

        public int PenguinCaughtCount => Properties.Settings.Default.PenguinCaughtCount;
        public int FishCaughtCount => Properties.Settings.Default.FishCaughtCount;

        private bool _autostartEnabled;
        public bool AutostartEnabled
        {
            get => _autostartEnabled;
            set => SetProperty(ref _autostartEnabled, value);
        }

        private StartupMode _selectedStartupMode;
        public StartupMode SelectedStartupMode
        {
            get => _selectedStartupMode;
            set => SetProperty(ref _selectedStartupMode, value);
        }

        private bool _floatingWindowAlwaysOnTop;
        public bool FloatingWindowAlwaysOnTop
        {
            get => _floatingWindowAlwaysOnTop;
            set => SetProperty(ref _floatingWindowAlwaysOnTop, value);
        }

        private bool _autoStopOnLockEnabled;
        public bool AutoStopOnLockEnabled
        {
            get => _autoStopOnLockEnabled;
            set => SetProperty(ref _autoStopOnLockEnabled, value);
        }

        private int _autoStopOnLockMinutes;
        public int AutoStopOnLockMinutes
        {
            get => _autoStopOnLockMinutes;
            set => SetProperty(ref _autoStopOnLockMinutes, Math.Max(1, value));
        }

        private bool _reminderNudgeEnabled;
        public bool ReminderNudgeEnabled
        {
            get => _reminderNudgeEnabled;
            set => SetProperty(ref _reminderNudgeEnabled, value);
        }

        private int _reminderNudgeIntervalMinutes;
        public int ReminderNudgeIntervalMinutes
        {
            get => _reminderNudgeIntervalMinutes;
            set => SetProperty(ref _reminderNudgeIntervalMinutes, Math.Max(1, value));
        }

        private bool _autoUpdateCheckEnabled;
        public bool AutoUpdateCheckEnabled
        {
            get => _autoUpdateCheckEnabled;
            set => SetProperty(ref _autoUpdateCheckEnabled, value);
        }

        private bool _penguinEnabled;
        public bool PenguinEnabled
        {
            get => _penguinEnabled;
            set => SetProperty(ref _penguinEnabled, value);
        }

        // Untergrenze erst beim Speichern, sonst würde schon die erste getippte Ziffer hochgesetzt.
        private int _penguinMinDelayMinutes;
        public int PenguinMinDelayMinutes
        {
            get => _penguinMinDelayMinutes;
            set => SetProperty(ref _penguinMinDelayMinutes, value);
        }

        private int _penguinMaxDelayMinutes;
        public int PenguinMaxDelayMinutes
        {
            get => _penguinMaxDelayMinutes;
            set => SetProperty(ref _penguinMaxDelayMinutes, value);
        }

        public string CurrentVersionText { get; } =
            Assembly.GetExecutingAssembly().GetName().Version.ToString();

        private string _updateStatusText = "Noch nicht geprüft.";
        public string UpdateStatusText
        {
            get => _updateStatusText;
            set => SetProperty(ref _updateStatusText, value);
        }

        private bool _isUpdateAvailable;
        public bool IsUpdateAvailable
        {
            get => _isUpdateAvailable;
            set => SetProperty(ref _isUpdateAvailable, value);
        }

        private bool _isCheckingForUpdate;
        public bool IsCheckingForUpdate
        {
            get => _isCheckingForUpdate;
            set => SetProperty(ref _isCheckingForUpdate, value);
        }

        public IReadOnlyList<StartupModeOption> StartupModeOptions { get; } = new List<StartupModeOption>
        {
            new StartupModeOption(StartupMode.Normal, "Normal starten"),
            new StartupModeOption(StartupMode.NormalWithFloating, "Normal starten, mit Schnellwechsel-Fenster"),
            new StartupModeOption(StartupMode.Minimized, "Minimiert starten"),
            new StartupModeOption(StartupMode.MinimizedWithFloating, "Minimiert starten, mit Schnellwechsel-Fenster"),
        };

        public ObservableCollection<BackupHelper.BackupFile> AvailableBackups { get; } = new ObservableCollection<BackupHelper.BackupFile>();

        public DelegateCommand SaveCommand { get; }
        public DelegateCommand CancelCommand { get; }
        public DelegateCommand CreateBackupCommand { get; }
        public DelegateCommand RestoreBackupCommand { get; }
        public DelegateCommand BrowseBackupCommand { get; }
        public DelegateCommand CheckForUpdateCommand { get; }
        public DelegateCommand InstallUpdateCommand { get; }
        public DelegateCommand ResetCatchStatsCommand { get; }
        public DelegateCommand CallPenguinCommand { get; }

        /// <summary>Der Abschnitt „Plugins“. Schalter und Einstellungsbereiche der Plugins speichern sofort.</summary>
        public PluginSettingsViewModel Plugins { get; }

        public SettingsViewModel(PluginManager plugins = null)
        {
            Plugins = new PluginSettingsViewModel(plugins);
            SaveCommand = new DelegateCommand(_ => Save());
            AddVacationCommand = new DelegateCommand(_ => AddVacation(), _ => NewVacationFrom.HasValue);
            CancelCommand = new DelegateCommand(_ => Refresh());
            CreateBackupCommand = new DelegateCommand(_ => CreateBackup());
            RestoreBackupCommand = new DelegateCommand(param => RestoreAndRestart((param as BackupHelper.BackupFile)?.FullPath));
            BrowseBackupCommand = new DelegateCommand(_ => BrowseBackup());
            CheckForUpdateCommand = new DelegateCommand(async _ => await CheckForUpdate());
            InstallUpdateCommand = new DelegateCommand(async _ => await InstallUpdate());
            ResetCatchStatsCommand = new DelegateCommand(_ => ResetCatchStats(),
                _ => PenguinCaughtCount > 0 || FishCaughtCount > 0);
            CallPenguinCommand = new DelegateCommand(_ => PenguinEasterEgg.Current?.CallForPractice());

            UpdateService.UpdateAvailable += _ => ShowUpdate(UpdateService.LatestUpdate);
            ThemeManager.ThemeChanged += (s, e) => RaisePropertyChanged(nameof(ThemeStatusText));
            Properties.Settings.Default.PropertyChanged += OnSettingsChanged;

            Refresh();
        }

        public override void Refresh()
        {
            AutostartEnabled = AutostartHelper.IsEnabled();
            FloatingWindowAlwaysOnTop = Properties.Settings.Default.FloatingWindowAlwaysOnTop;
            SelectedStartupMode = ParseStartupMode(Properties.Settings.Default.StartupMode);
            AutoStopOnLockEnabled = Properties.Settings.Default.AutoStopOnLockEnabled;
            AutoStopOnLockMinutes = Properties.Settings.Default.AutoStopOnLockMinutes;
            ReminderNudgeEnabled = Properties.Settings.Default.ReminderNudgeEnabled;
            ReminderNudgeIntervalMinutes = Properties.Settings.Default.ReminderNudgeIntervalMinutes;
            AutoUpdateCheckEnabled = Properties.Settings.Default.AutoUpdateCheckEnabled;
            PenguinEnabled = Properties.Settings.Default.PenguinEnabled;
            PenguinMinDelayMinutes = Properties.Settings.Default.PenguinMinDelayMinutes;
            PenguinMaxDelayMinutes = Properties.Settings.Default.PenguinMaxDelayMinutes;
            ShowUpdate(UpdateService.LatestUpdate);
            LoadCalendar();
            if (MainViewModel.DbInstance != null)
            {
                MaxWeekHours = MainViewModel.DbInstance.GetMaxWeekHours();
                SelectedRoundingMode = MainViewModel.DbInstance.GetRoundingMode();
            }

            AvailableBackups.Clear();
            foreach (var backup in BackupHelper.GetAvailableBackups())
            {
                AvailableBackups.Add(backup);
            }

            // Bei jedem Öffnen der Einstellungen: neu in den Plugin-Ordner gelegte oder ausgetauschte Plugins erkennen.
            Plugins?.Rescan(showResult: false);
        }

        /// <summary>
        /// Keeps values that change outside this page live: the catch counters (the penguin may
        /// show up while the settings are open) and the theme (also switchable in the sidebar).
        /// </summary>
        private void OnSettingsChanged(object sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(Properties.Settings.PenguinCaughtCount):
                    RaisePropertyChanged(nameof(PenguinCaughtCount));
                    ResetCatchStatsCommand.RaiseCanExecuteChanged();
                    break;
                case nameof(Properties.Settings.FishCaughtCount):
                    RaisePropertyChanged(nameof(FishCaughtCount));
                    ResetCatchStatsCommand.RaiseCanExecuteChanged();
                    break;
                case nameof(Properties.Settings.Theme):
                    RaisePropertyChanged(nameof(SelectedTheme));
                    break;
                case nameof(Properties.Settings.ThemeMode):
                    RaisePropertyChanged(nameof(IsModeSystem));
                    RaisePropertyChanged(nameof(IsModeLight));
                    RaisePropertyChanged(nameof(IsModeDark));
                    break;
                case nameof(Properties.Settings.SeasonalThemesEnabled):
                    RaisePropertyChanged(nameof(SeasonalThemesEnabled));
                    break;
            }
        }

        private void ResetCatchStats()
        {
            var result = MessageBox.Show(
                "Möchtest du die Fangstatistik wirklich zurücksetzen? Gefangene Pinguine und Fische werden wieder auf 0 gesetzt.",
                "Fangstatistik zurücksetzen",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question,
                MessageBoxResult.No);

            if (result != MessageBoxResult.Yes)
                return;

            Properties.Settings.Default.PenguinCaughtCount = 0;
            Properties.Settings.Default.FishCaughtCount = 0;
            Properties.Settings.Default.Save();
        }

        private void ShowUpdate(UpdateChecker.UpdateInfo update)
        {
            IsUpdateAvailable = update != null;
            UpdateStatusText = update != null
                ? $"Version {update.VersionText} ist verfügbar."
                : "Sie verwenden die aktuelle Version.";
        }

        private async Task CheckForUpdate()
        {
            IsCheckingForUpdate = true;
            UpdateStatusText = "Suche nach Updates...";

            var update = await UpdateService.CheckNowAsync();
            ShowUpdate(update);

            IsCheckingForUpdate = false;
        }

        private async Task InstallUpdate()
        {
            var update = UpdateService.LatestUpdate;
            if (update == null)
                return;

            var result = MessageBox.Show(
                $"TimeTrack {update.VersionText} wird heruntergeladen und im Hintergrund installiert. Die Anwendung wird dazu kurz beendet und danach automatisch neu gestartet. Windows fragt dabei einmal nach der Administratorfreigabe (UAC).\n\nFortfahren?",
                "Update installieren",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (result != MessageBoxResult.Yes)
                return;

            try
            {
                UpdateStatusText = "Update wird heruntergeladen...";
                IsCheckingForUpdate = true;

                await UpdateService.DownloadAndInstallAsync(update);
            }
            catch (Exception ex)
            {
                IsCheckingForUpdate = false;
                UpdateStatusText = "Update fehlgeschlagen.";

                MessageBox.Show(
                    $"Update konnte nicht installiert werden:\n{ex.Message}",
                    "Fehler",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        private void CreateBackup()
        {
            try
            {
                MainViewModel.DbInstance.Checkpoint();
                var path = BackupHelper.CreateBackup();
                Refresh();

                MessageBox.Show(
                    $"Sicherung wurde erstellt:\n{path}",
                    "Sicherung erstellt",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"Sicherung konnte nicht erstellt werden:\n{ex.Message}",
                    "Fehler",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        private void BrowseBackup()
        {
            var dialog = new OpenFileDialog
            {
                Filter = "TimeTrack-Sicherung (*.timetrack-backup)|*.timetrack-backup",
                InitialDirectory = System.IO.Directory.Exists(BackupHelper.BackupFolderPath)
                    ? BackupHelper.BackupFolderPath
                    : null
            };

            if (dialog.ShowDialog() == true)
            {
                RestoreAndRestart(dialog.FileName);
            }
        }

        private void RestoreAndRestart(string backupFilePath)
        {
            if (string.IsNullOrWhiteSpace(backupFilePath))
                return;

            var result = MessageBox.Show(
                "Die aktuelle Datenbank wird durch die ausgewählte Sicherung ersetzt.\nDie Anwendung wird danach neu gestartet.\n\nFortfahren?",
                "Sicherung wiederherstellen",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (result != MessageBoxResult.Yes)
                return;

            try
            {
                MainViewModel.DbInstance.Dispose();
                BackupHelper.RestoreBackup(backupFilePath);

                SingleInstanceGuard.RestartCurrentProcess();
                Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"Sicherung konnte nicht wiederhergestellt werden:\n{ex.Message}",
                    "Fehler",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        private static StartupMode ParseStartupMode(string value)
        {
            return Enum.TryParse(value, out StartupMode mode) ? mode : StartupMode.Normal;
        }

        private void Save()
        {
            Properties.Settings.Default.StartupMode = SelectedStartupMode.ToString();
            Properties.Settings.Default.FloatingWindowAlwaysOnTop = FloatingWindowAlwaysOnTop;
            Properties.Settings.Default.AutoStopOnLockEnabled = AutoStopOnLockEnabled;
            Properties.Settings.Default.AutoStopOnLockMinutes = AutoStopOnLockMinutes;
            Properties.Settings.Default.ReminderNudgeEnabled = ReminderNudgeEnabled;
            Properties.Settings.Default.ReminderNudgeIntervalMinutes = ReminderNudgeIntervalMinutes;
            Properties.Settings.Default.AutoUpdateCheckEnabled = AutoUpdateCheckEnabled;
            Properties.Settings.Default.PenguinEnabled = PenguinEnabled;
            // Mindestens 10 Minuten, und "bis" darf nicht kleiner als "von" sein - dann gilt einfach eine feste Pause.
            if (PenguinMinDelayMinutes < PenguinEasterEgg.MinDelayLimitMinutes)
                PenguinMinDelayMinutes = PenguinEasterEgg.MinDelayLimitMinutes;
            if (PenguinMaxDelayMinutes < PenguinMinDelayMinutes)
                PenguinMaxDelayMinutes = PenguinMinDelayMinutes;
            Properties.Settings.Default.PenguinMinDelayMinutes = PenguinMinDelayMinutes;
            Properties.Settings.Default.PenguinMaxDelayMinutes = PenguinMaxDelayMinutes;
            Properties.Settings.Default.Save();

            MaxWeekHours = TimeTracker.ClampWeekHours(MaxWeekHours);
            MainViewModel.DbInstance?.SetMaxWeekHours(MaxWeekHours);
            MainViewModel.DbInstance?.SetRoundingMode(SelectedRoundingMode);

            try
            {
                AutostartHelper.SetEnabled(AutostartEnabled);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"Autostart konnte nicht {(AutostartEnabled ? "aktiviert" : "deaktiviert")} werden:\n{ex.Message}",
                    "Fehler",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }
    }
}
