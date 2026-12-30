// Ablauf des Fensters und Farben der Designs. Aufbau und Aussehen stehen in PhotoImport.xaml.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Win32;

namespace PhotoImport
{
    class ImportWindow
    {
        enum Mode { Idle, Release, Scan, Pictures, Import }

        class Theme
        {
            public string Name, English, Page, Card, Field, Ink, Muted, Line, Accent, AccentInk, Soft, Warn, SkyTop, SkyBottom;
            public bool Dark;
        }

        static readonly Theme[] themes =
        {
            new Theme { Name = "Hell", English = "Light", Page = "#F4F6F9", Card = "#FFFFFF", Field = "#FFFFFF", Ink = "#1F2A37", Muted = "#64717F", Line = "#D8DEE6", Accent = "#2F6FDB", AccentInk = "#FFFFFF", Soft = "#E4ECF8", Warn = "#C02B2B", SkyTop = "#EAF2FC", SkyBottom = "#D3E3F6" },
            new Theme { Name = "Dunkel", English = "Dark", Page = "#15181D", Card = "#1E2228", Field = "#252A32", Ink = "#E8ECF1", Muted = "#98A3B0", Line = "#363D47", Accent = "#5B9BF3", AccentInk = "#0D1726", Soft = "#2B3440", Warn = "#FF7B72", SkyTop = "#1B2230", SkyBottom = "#2A3850", Dark = true },
            new Theme { Name = "Kosmos", English = "Cosmos", Page = "#0F1024", Card = "#191B38", Field = "#21244A", Ink = "#ECECFA", Muted = "#A3A5CC", Line = "#363A6B", Accent = "#F2C14E", AccentInk = "#221A05", Soft = "#2B2F5C", Warn = "#FF8A80", SkyTop = "#12132E", SkyBottom = "#3A2F66", Dark = true },
            new Theme { Name = "Ozean", English = "Ocean", Page = "#F2F8FA", Card = "#FFFFFF", Field = "#FFFFFF", Ink = "#20333E", Muted = "#5E6F77", Line = "#CFE0E8", Accent = "#286582", AccentInk = "#FFFFFF", Soft = "#E4F1F7", Warn = "#B8322A", SkyTop = "#E4F1F7", SkyBottom = "#BFDCE9" },
            new Theme { Name = "Salbei", English = "Sage", Page = "#F5F8F5", Card = "#FFFFFF", Field = "#FFFFFF", Ink = "#2E3933", Muted = "#626C66", Line = "#D4E0D9", Accent = "#4F6E60", AccentInk = "#FFFFFF", Soft = "#E8F0EB", Warn = "#B03A2E", SkyTop = "#E8F0EB", SkyBottom = "#C9DDD2" },
            new Theme { Name = "Sand", English = "Sand", Page = "#FAF7F3", Card = "#FFFFFF", Field = "#FFFFFF", Ink = "#3C342F", Muted = "#736860", Line = "#E6DACF", Accent = "#795B47", AccentInk = "#FFFFFF", Soft = "#F3EBE4", Warn = "#B03A2E", SkyTop = "#F7EFE7", SkyBottom = "#E8D5C4" }
        };
        const string WindowsTheme = "Wie Windows";
        const string Title = "PhotoImport by Cosmo";
        const double MB = 1024 * 1024;
        static readonly CultureInfo invariant = CultureInfo.InvariantCulture;
        static readonly string[] languages = { "de", "en" }, cosmoModes = { "", "calm", "off" };        // Reihenfolge wie in den Auswahllisten

        static string T(string german, string english) { return Texts.T(german, english); }

        readonly string sourceFolder, settingsPath;
        readonly ImportSettings settings;

        // Bedienelemente aus der XAML-Datei
        readonly Window window;
        readonly Grid main, options, viewer;
        readonly ComboBox themeBox, cosmoBox, languageBox, deviceBox, editsBox;
        readonly TextBox targetBox, archiveBox;
        readonly DatePicker dateBox, endBox;
        readonly CheckBox monthBox, videoBox, liveBox, openBox, viewCheck;
        readonly Button previewButton, startButton, cancelButton, allButton, noneButton, viewBack, viewNext, viewOpen, viewPlay;
        readonly TextBlock targetHint, emptyHint, statusText, viewTitle, viewHint, viewTime;
        readonly ItemsControl photos;
        readonly ProgressBar progress;
        readonly RichTextBox logBox;
        readonly Border stageHost, viewHintBox;
        readonly Image viewImage;
        readonly MediaElement viewVideo;
        readonly DockPanel viewPlayer;
        readonly Slider viewSeek;
        readonly TaskbarItemInfo taskbar = new TaskbarItemInfo();       // Fortschritt am Symbol in der Taskleiste
        readonly CosmoStage stage = new CosmoStage();
        readonly PhotoGrid grid;

        // Arbeitsschritte
        readonly Worker worker = new Worker("Gerät");
        readonly PreviewSession session;
        readonly DispatcherTimer timer;
        Mode mode = Mode.Idle;
        StepState state;
        Worker.Job job;
        Action next;                    // Aktion, die nach dem laufenden Schritt startet
        bool hasPreview, closing, reopen;
        Rect place;         // vor dem Schließen gemerkt, danach kennt WPF die Größe nicht mehr
        DateTime startedAt;
        DateTime? copyStartedAt;
        string lastFailure = "";

        // Geräte
        readonly DispatcherTimer deviceTimer, readyTimer, hintTimer;
        List<PhoneDevice> devices = new List<PhoneDevice>();
        int previewDevice;
        bool applePlugged;
        // Ein eigener Thread für die Frage, ob das Gerät entsperrt ist: Die Antwort kann dauern.
        class Probe { public Worker.Job Job; public string Path; public DateTime Since; public bool Ready; }
        enum Reason { Start, New, Locked }
        readonly Worker readyWorker = new Worker("Bereitschaft");
        Probe probe;
        Reason readyReason;
        DateTime readyNext;

        // Große Ansicht
        readonly string viewFolder = Path.Combine(Path.GetTempPath(), "PhotoImport-Ansicht-" + Process.GetCurrentProcess().Id);
        readonly ConcurrentStack<int> viewWanted = new ConcurrentStack<int>(), viewHovered = new ConcurrentStack<int>();
        readonly DispatcherTimer viewTimer;
        Tile hovered;                   // Kachel unter der Maus beim letzten Nachsehen
        Tile prepared;                  // Kachel, die deshalb schon geladen wird
        Tile viewTile;                  // gezeigte Kachel, null = geschlossen
        string viewPath;                // lokale Kopie, sobald geladen
        bool viewPlaying, viewSeeking;
        DateTime? viewFailedAt;

        // sourceFolder: lokalen Ordner statt Gerät als Quelle anbieten (zum Ausprobieren).
        // settingsPath: andere Einstellungsdatei, sonst %APPDATA%\PhotoImport\settings.json.
        // previous: Fenster vor einem Sprachwechsel. Größe, Platz und Enddatum bleiben.
        public ImportWindow(string sourceFolder, string settingsPath, ImportWindow previous)
        {
            WindowStyling.SetAppId();
            string appFolder = AppDomain.CurrentDomain.BaseDirectory, pictures = Path.Combine(appFolder, "assets\\cosmo");
            if (!Directory.Exists(pictures)) throw new DirectoryNotFoundException(T("Der Ordner „assets“ fehlt neben PhotoImport.exe. Bitte das ZIP ganz entpacken.", "The “assets” folder is missing next to PhotoImport.exe. Please extract the whole ZIP file."));
            this.sourceFolder = sourceFolder;
            this.settingsPath = string.IsNullOrEmpty(settingsPath) ? ImportSettings.GetPath(appFolder, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)) : settingsPath;
            settings = ImportSettings.Read(this.settingsPath);
            Texts.Use(settings.Language);
            session = new PreviewSession(viewFolder);

            using (StreamReader xaml = new StreamReader(typeof(ImportWindow).Assembly.GetManifestResourceStream("PhotoImport.xaml")))
                window = (Window)XamlReader.Parse(Texts.TranslateXaml(xaml.ReadToEnd()));
            main = Find<Grid>("Main"); options = Find<Grid>("Options"); viewer = Find<Grid>("Viewer");
            themeBox = Find<ComboBox>("ThemeBox"); cosmoBox = Find<ComboBox>("CosmoBox"); languageBox = Find<ComboBox>("LanguageBox");
            deviceBox = Find<ComboBox>("DeviceBox"); editsBox = Find<ComboBox>("EditsBox");
            targetBox = Find<TextBox>("TargetBox"); archiveBox = Find<TextBox>("ArchiveBox");
            dateBox = Find<DatePicker>("DateBox"); endBox = Find<DatePicker>("EndBox");
            monthBox = Find<CheckBox>("MonthBox"); videoBox = Find<CheckBox>("VideoBox");
            liveBox = Find<CheckBox>("LiveBox"); openBox = Find<CheckBox>("OpenBox"); viewCheck = Find<CheckBox>("ViewCheck");
            previewButton = Find<Button>("PreviewButton"); startButton = Find<Button>("StartButton"); cancelButton = Find<Button>("CancelButton");
            allButton = Find<Button>("AllButton"); noneButton = Find<Button>("NoneButton");
            viewBack = Find<Button>("ViewBack"); viewNext = Find<Button>("ViewNext"); viewOpen = Find<Button>("ViewOpen"); viewPlay = Find<Button>("ViewPlay");
            targetHint = Find<TextBlock>("TargetHint"); emptyHint = Find<TextBlock>("EmptyHint"); statusText = Find<TextBlock>("StatusText");
            viewTitle = Find<TextBlock>("ViewTitle"); viewHint = Find<TextBlock>("ViewHint"); viewTime = Find<TextBlock>("ViewTime");
            photos = Find<ItemsControl>("Photos"); progress = Find<ProgressBar>("Progress"); logBox = Find<RichTextBox>("LogBox");
            viewHintBox = Find<Border>("ViewHintBox"); viewImage = Find<Image>("ViewImage"); viewVideo = Find<MediaElement>("ViewVideo");
            viewPlayer = Find<DockPanel>("ViewPlayer"); viewSeek = Find<Slider>("ViewSeek");

            // Über Windows laden, der Icon-Leser von WPF kommt mit dieser Datei nicht zurecht.
            using (System.Drawing.Icon icon = new System.Drawing.Icon(Path.Combine(pictures, "cosmo.ico"), 48, 48))
                window.Icon = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            window.Height = Math.Min(1000, SystemParameters.WorkArea.Height - 16);
            window.TaskbarItemInfo = taskbar;
            stage.LoadSprites(pictures);
            stageHost = Find<Border>("StageHost");
            stageHost.Child = stage;
            window.SizeChanged += delegate { ArrangeStage(); };
            grid = new PhotoGrid(photos);

            dateBox.Language = endBox.Language = XmlLanguage.GetLanguage(Texts.Culture.Name);
            targetBox.Text = settings.TargetFolder;
            archiveBox.Text = settings.ArchiveFolder;
            dateBox.SelectedDate = settings.StartDate;
            monthBox.IsChecked = settings.MonthFolders;
            videoBox.IsChecked = settings.IncludeVideos;
            liveBox.IsChecked = settings.IncludeLiveVideos;
            openBox.IsChecked = settings.OpenFolder;
            // Reihenfolge wie in Edits
            Fill(editsBox, (int)settings.Edits, T("Original und neue Fassung", "Original and edited version"), T("Nur die neue Fassung", "Edited version only"), T("Nur das Original", "Original only"));
            Fill(languageBox, Texts.English ? 1 : 0, "Deutsch", "English");
            Fill(cosmoBox, Math.Max(0, Array.IndexOf(cosmoModes, settings.Cosmo)), T("Cosmo lebhaft", "Cosmo lively"), T("Cosmo ruhig", "Cosmo calm"), T("Cosmo aus", "Cosmo off"));
            Fill(themeBox, Array.FindIndex(themes, t => t.Name == settings.Theme) + 1, new[] { T(WindowsTheme, "Like Windows") }.Concat(themes.Select(t => T(t.Name, t.English))).ToArray());
            SetTheme(ThemeName);
            if (previous != null)
            {
                Rect old = previous.place;
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Left = old.Left; window.Top = old.Top; window.Width = old.Width; window.Height = old.Height;
                window.WindowState = previous.window.WindowState;
                endBox.SelectedDate = previous.endBox.SelectedDate;
            }

            timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(100) };
            timer.Tick += delegate { OnTick(); };
            // Erst nachsehen, wenn das Tippen kurz pausiert
            hintTimer = Every(300, delegate { hintTimer.Stop(); UpdateTargetHint(); });
            // Die Geräteliste kostet nur wenige Millisekunden, deshalb ständig nachsehen.
            deviceTimer = Every(300, LookForDevices);
            readyTimer = Every(200, CheckReady);
            viewTimer = Every(150, UpdateViewer);
            UpdateTargetHint();
            RemoveOldViewFolders();
            Connect();
        }

        TControl Find<TControl>(string name) { return (TControl)window.FindName(name); }

        static void Fill(ComboBox box, int selected, params string[] items)
        {
            foreach (string item in items) box.Items.Add(item);
            box.SelectedIndex = selected;
        }

        // Name für die Einstellungen, unabhängig von der Sprache
        string ThemeName { get { return themeBox.SelectedIndex <= 0 ? WindowsTheme : themes[themeBox.SelectedIndex - 1].Name; } }

        static DispatcherTimer Every(int milliseconds, Action action)
        {
            DispatcherTimer result = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
            result.Tick += delegate { action(); };
            return result;
        }

        // Liefert true, wenn sich das Fenster in der anderen Sprache neu öffnen soll.
        public bool Run()
        {
            window.ShowDialog();
            foreach (DispatcherTimer each in new[] { timer, hintTimer, deviceTimer, readyTimer, viewTimer }) each.Stop();
            window.Dispatcher.UnhandledException -= OnFailure;
            try { if (Directory.Exists(viewFolder)) Directory.Delete(viewFolder, true); } catch (Exception) { }
            // Verbindung zum Gerät ordentlich schließen
            if (mode == Mode.Idle) worker.Run(session.Release).Wait(5000);
            worker.Stop();
            readyWorker.Stop();
            return reopen;
        }

        // Ein unerwarteter Fehler soll das Fenster nicht beenden, sondern im Protokoll stehen.
        void OnFailure(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            e.Handled = true;
            string text = e.Exception.GetBaseException().Message;
            if (text != lastFailure) { lastFailure = text; Log(T("FEHLER: ", "ERROR: ") + text); }
        }

        // Verbindet Bedienelemente und Aktionen.
        void Connect()
        {
            window.Dispatcher.UnhandledException += OnFailure;
            Find<Button>("RefreshButton").Click += delegate { WhenFree(delegate { UpdateDevices(false); }); };
            previewButton.Click += delegate { WhenFree(StartPreview); };
            startButton.Click += delegate { WhenFree(StartImport); };
            cancelButton.Click += delegate { state.Cancel = true; cancelButton.IsEnabled = false; };
            allButton.Click += delegate { grid.SetAll(true); };
            noneButton.Click += delegate { grid.SetAll(false); };
            grid.CheckedChanged += delegate { UpdateButtons(); };
            grid.OpenRequested += delegate(object sender, EventArgs e) { OpenViewer((Tile)sender); };
            themeBox.SelectionChanged += delegate { SetTheme(ThemeName); SaveOptions(); };
            cosmoBox.SelectionChanged += delegate { ArrangeStage(); SaveOptions(); };
            // Erst wenn die Auswahlliste zugeklappt ist
            languageBox.SelectionChanged += delegate { window.Dispatcher.BeginInvoke(new Action(ChangeLanguage)); };

            // Diese Angaben ändern das Suchergebnis, eine geladene Vorschau passt dann nicht mehr.
            targetBox.TextChanged += delegate { hintTimer.Stop(); hintTimer.Start(); ResetPreview(); };
            dateBox.SelectedDateChanged += delegate { ResetPreview(); UpdateButtons(); };
            endBox.SelectedDateChanged += delegate { ResetPreview(); UpdateButtons(); };
            editsBox.SelectionChanged += delegate { ResetPreview(); };
            foreach (CheckBox box in new[] { videoBox, liveBox })
            {
                box.Checked += delegate { ResetPreview(); };
                box.Unchecked += delegate { ResetPreview(); };
            }
            deviceBox.DropDownOpened += delegate { previewDevice = deviceBox.SelectedIndex; };
            deviceBox.DropDownClosed += delegate
            {
                if (previewDevice != deviceBox.SelectedIndex) ResetPreview();
                if (!hasPreview && devices.Count > 0) StartReadyCheck(readyReason);
            };
            Find<Button>("SinceButton").Click += delegate { UseLastImport(); };
            Find<Button>("NewestButton").Click += delegate { UseNewestPhoto(); };
            Find<Button>("ArchiveButton").Click += delegate { SelectArchive(); };
            Find<Button>("BrowseButton").Click += delegate
            {
                string folder = PickFolder(T("Zielordner auswählen", "Choose the destination folder"), targetBox);
                if (folder != null) targetBox.Text = folder;
            };

            viewVideo.MediaFailed += delegate { viewFailedAt = DateTime.Now; };
            viewVideo.MediaOpened += delegate { OnVideoOpened(); };
            viewVideo.MediaEnded += delegate { SetPlaying(false); viewVideo.Position = TimeSpan.Zero; };
            viewSeek.ValueChanged += delegate { if (!viewSeeking) viewVideo.Position = TimeSpan.FromSeconds(viewSeek.Value); };
            viewPlay.Click += delegate { SetPlaying(!viewPlaying); };
            Find<Button>("ViewClose").Click += delegate { CloseViewer(); };
            viewBack.Click += delegate { MoveViewer(-1); };
            viewNext.Click += delegate { MoveViewer(1); };
            viewCheck.Click += delegate { viewTile.IsChecked = viewCheck.IsChecked == true; };
            viewOpen.Click += delegate
            {
                SetPlaying(false);
                try { using (Process.Start(viewPath)) { } } catch (Exception error) { Warn(T("Die Datei ließ sich nicht öffnen: ", "The file could not be opened: ") + error.Message); }
            };

            window.PreviewKeyDown += OnViewerKey;
            window.Activated += delegate { ClearTaskbarError(); };
            window.StateChanged += delegate { ClearTaskbarError(); };
            window.Closing += OnClosing;
            window.ContentRendered += delegate { UpdateDevices(false); deviceTimer.Start(); };
        }

        // ---------- Anzeige ----------

        // Niedriges Fenster (kleiner Laptop): Cosmo pausiert, seine Meldung steht in der Titelzeile. So bleibt Platz für die Fotos.
        // Ist Cosmo ausgeschaltet, steht sie bei genug Höhe in einer eigenen schmalen Zeile.
        void ArrangeStage()
        {
            bool low = window.ActualHeight < 900, off = cosmoModes[cosmoBox.SelectedIndex] == "off";
            stage.TextOnly = low || off;
            stage.Calm = cosmoModes[cosmoBox.SelectedIndex] == "calm";
            Grid.SetRow(stageHost, low ? 0 : 3);
            stageHost.Margin = low ? new Thickness(0, 0, 460, 12) : new Thickness(0);
            Find<TextBlock>("AppTitle").Visibility = low ? Visibility.Hidden : Visibility.Visible;
            main.RowDefinitions[3].Height = new GridLength(low ? 0 : off ? 38 : 160);
            main.RowDefinitions[6].Height = new GridLength(low ? 50 : 86);
        }

        void SetTheme(string name)
        {
            if (name == WindowsTheme)
            {
                object light = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", null);
                name = light is int && (int)light == 0 ? "Dunkel" : "Hell";
            }
            Theme theme = themes.First(t => t.Name == name);
            WindowStyling.SetColor(window, "Page", theme.Page);
            WindowStyling.SetColor(window, "Card", theme.Card);
            WindowStyling.SetColor(window, "Field", theme.Field);
            WindowStyling.SetColor(window, "Ink", theme.Ink);
            WindowStyling.SetColor(window, "Muted", theme.Muted);
            WindowStyling.SetColor(window, "Line", theme.Line);
            WindowStyling.SetColor(window, "Accent", theme.Accent);
            WindowStyling.SetColor(window, "AccentInk", theme.AccentInk);
            WindowStyling.SetColor(window, "Soft", theme.Soft);
            WindowStyling.SetColor(window, "Warn", theme.Warn);
            stage.SetTheme(theme.SkyTop, theme.SkyBottom, theme.Line, theme.Card, theme.Ink, theme.Dark);
            WindowStyling.SetTitleBar(window, theme.Dark, theme.Page, theme.Ink);
        }

        void Log(string text)
        {
            Run run = new Run(DateTime.Now.ToString("HH:mm:ss", invariant) + "  " + text);
            // Warnungen und Fehler erscheinen rot
            if (Regex.IsMatch(text, "^(ACHTUNG|FEHLER|WARNING|ERROR)", RegexOptions.IgnoreCase)) run.SetResourceReference(TextElement.ForegroundProperty, "Warn");
            logBox.Document.Blocks.Add(new Paragraph(run) { Margin = new Thickness(0, 1, 0, 1) });
            logBox.ScrollToEnd();
        }

        void Warn(string text) { MessageBox.Show(window, text, Title, MessageBoxButton.OK, MessageBoxImage.Warning); }

        static Visibility Shown(bool visible) { return visible ? Visibility.Visible : Visibility.Collapsed; }

        static string FolderText(TextBox box)
        {
            // "Als Pfad kopieren" im Explorer liefert Anführungszeichen mit. Unerlaubte Zeichen: wie leer behandeln.
            string text = box.Text.Trim().Trim('"').Trim();
            return text.IndexOfAny(Path.GetInvalidPathChars()) >= 0 ? "" : text;
        }

        string PickFolder(string title, TextBox box) { return FolderPicker.Show(new WindowInteropHelper(window).Handle, title, FolderText(box)); }

        void UpdateTargetHint()
        {
            // Netzwerkordner bleiben außen vor, die Nachfrage könnte das Fenster lange aufhalten.
            string path = FolderText(targetBox), text = "";
            if (Regex.IsMatch(path, @"^[A-Za-z]:\\.") && !Directory.Exists(path) && !File.Exists(path))
                text = Directory.Exists(path.Substring(0, 3)) ? T("Diesen Ordner gibt es noch nicht. Er wird beim Import erstellt.", "This folder does not exist yet. It will be created during the import.")
                    : T("Das Laufwerk " + path.Substring(0, 2) + " ist nicht vorhanden.", "Drive " + path.Substring(0, 2) + " is not available.");
            targetHint.Text = text;
            targetHint.Visibility = Shown(text.Length > 0);
        }

        bool Locked { get { return mode == Mode.Scan || mode == Mode.Import; } }

        void UpdateButtons()
        {
            bool ready = !Locked && devices.Count > 0;
            options.IsEnabled = languageBox.IsEnabled = !Locked;
            photos.IsHitTestVisible = !Locked;
            cancelButton.IsEnabled = Locked && !state.Cancel;
            previewButton.IsEnabled = ready;
            allButton.IsEnabled = noneButton.IsEnabled = ready && hasPreview && grid.Count > 0;
            emptyHint.Text = hasPreview ? T("Hier ist alles erledigt.", "All done here.") : T("Hier erscheinen deine Fotos, sobald du die Vorschau lädst.", "Your photos appear here once you load the preview.");
            emptyHint.Visibility = Shown(grid.Count == 0);
            startButton.Content = hasPreview ? T(grid.CheckedCount + " ausgewählte importieren", "Import " + grid.CheckedCount + " selected") : ImportAllText();
            startButton.ToolTip = hasPreview ? null : T("Kopiert alles aus dem gewählten Zeitraum, was noch nicht importiert ist", "Copies everything from the chosen period that has not been imported yet");
            startButton.IsEnabled = ready && (!hasPreview || grid.CheckedCount > 0);
        }

        // Der Zeitraum steht auf dem Knopf, damit klar ist, dass „Alles“ nicht das ganze Handy meint.
        string ImportAllText()
        {
            if (dateBox.SelectedDate == null) return T("Alles importieren", "Import everything");
            string start = Texts.ShortDate(dateBox.SelectedDate.Value);
            if (endBox.SelectedDate == null) return T("Alles ab " + start + " importieren", "Import everything since " + start);
            string end = Texts.ShortDate(endBox.SelectedDate.Value);
            return T("Alles vom " + start + " bis " + end + " importieren", "Import everything from " + start + " to " + end);
        }

        void ClearPreview()
        {
            CloseViewer();
            hasPreview = false;
            grid.SetTiles(new Tile[0]);
            if (mode == Mode.Pictures) state.Cancel = true;
            UpdateButtons();
        }

        void ResetPreview()
        {
            if (!hasPreview) return;
            ClearPreview();
            stage.SetScene("attentive", "idle", T("Einstellung geändert. Lade die Vorschau einfach neu.", "Setting changed. Just load the preview again."));
        }

        static string KindName(MediaEntry entry) { return entry.Kind == "Foto" ? T("Foto", "Photo") : entry.Kind == "Live-Video" ? T("Live-Video", "Live video") : "Video"; }

        void ShowPreview(List<MediaEntry> entries)
        {
            hasPreview = true;
            grid.SetTiles(entries.Select(e => new Tile
            {
                Id = e.Id, Date = e.Date, Name = e.Name, IsVideo = e.Kind != "Foto", Badge = e.Kind != "Foto" ? KindName(e) : e.Edited ? T("bearbeitet", "edited") : "",
                Tip = e.Name + "\n" + KindName(e) + (e.Edited ? T(", bearbeitet", ", edited") : "") + ", " + Math.Round(e.Size / MB, 1).ToString(invariant) + " MB"
            }).ToArray());
        }

        // ---------- Geräte ----------

        PhoneDevice Selected { get { return deviceBox.SelectedIndex >= 0 && deviceBox.SelectedIndex < devices.Count ? devices[deviceBox.SelectedIndex] : null; } }

        // auto: regelmäßiges Nachsehen. Nur handeln, wenn sich die Liste wirklich geändert hat.
        void UpdateDevices(bool auto)
        {
            List<string> before = devices.ConvertAll(d => d.Path);
            string selected = Selected == null ? null : Selected.Path;
            devices = PhoneDevice.All();
            if (!string.IsNullOrEmpty(sourceFolder) && Directory.Exists(sourceFolder)) devices.Insert(0, new PhoneDevice { Name = T("Testordner: ", "Test folder: ") + sourceFolder, Path = sourceFolder });
            List<string> paths = devices.ConvertAll(d => d.Path);
            if (auto && paths.SequenceEqual(before)) return;

            string added = paths.FirstOrDefault(p => !before.Contains(p));
            bool stillThere = selected != null && paths.Contains(selected), keepPreview = auto && hasPreview && stillThere;
            string choice = auto && added != null && !keepPreview ? added : stillThere ? selected : paths.FirstOrDefault();
            deviceBox.Items.Clear();
            foreach (PhoneDevice device in devices) deviceBox.Items.Add(device.Name);
            deviceBox.SelectedIndex = paths.IndexOf(choice);
            if (keepPreview) { UpdateButtons(); return; }

            ClearPreview();
            // Nach dem Abstecken die alte Verbindung schließen, sonst kann das neue Anstecken länger dauern.
            if (auto && selected != null && !stillThere) WhenFree(delegate { StartStep(Mode.Release, delegate { session.Release(); }); });
            if (devices.Count == 0)
            {
                statusText.Text = T("Kein Gerät gefunden.", "No device found.");
                if (auto) stage.SetScene("attentive", "idle", T("Gerät abgesteckt, bis bald!\nSobald es wieder da ist, melde ich mich.", "Device unplugged, see you soon!\nI'll let you know when it's back."));
                else stage.SetScene("thoughtful", "tilt", T("Ich sehe noch kein Handy. Steck es an und entsperre es.\niPhone: \"Vertrauen\" antippen.\nAndroid: USB auf \"Dateiübertragung\" stellen.",
                    "I can't see a phone yet. Plug it in and unlock it.\niPhone: tap \"Trust\".\nAndroid: set USB to \"File transfer\"."));
                return;
            }
            statusText.Text = Selected.Name + T(" erkannt.", " detected.");
            bool isNew = auto && added != null;
            if (isNew) stage.SetScene("happy", "nod", T("Da ist ja dein Gerät!\nIch schaue kurz nach, ob es entsperrt ist ...", "There's your device!\nLet me check whether it's unlocked ..."));
            StartReadyCheck(isNew ? Reason.New : Reason.Start);
        }

        void LookForDevices()
        {
            if (Locked) return;         // danach weiter
            UpdateDevices(true);
            // Am USB-Anschluss ist das iPhone oft schon zu sehen, bevor Windows es fertig eingerichtet hat.
            bool plugged = devices.Count == 0 && DeviceList.ApplePlugged();
            if (plugged && !applePlugged)
            {
                statusText.Text = T("iPhone angesteckt, Windows richtet es gerade ein ...", "iPhone plugged in, Windows is setting it up ...");
                stage.SetScene("happy", "nod", T("Oh, ein iPhone! Einen Moment noch,\nWindows macht es gerade startklar.", "Oh, an iPhone! One moment,\nWindows is getting it ready."));
            }
            applePlugged = plugged;
        }

        // Windows meldet das Entsperren nicht. Deshalb jede Sekunde im Hintergrund nachsehen, bis das Gerät Ordner zeigt.
        void StartReadyCheck(Reason reason)
        {
            readyReason = reason;
            readyNext = DateTime.Now;
            readyTimer.Start();
        }

        void CheckReady()
        {
            string path = Selected == null ? null : Selected.Path;
            if (probe != null)
            {
                Probe current = probe;
                bool relevant = mode == Mode.Idle && current.Path == path;
                if (!current.Job.Done)
                {
                    // Ein gesperrtes iPhone lässt sich mit der Antwort oft Zeit.
                    if (relevant && (DateTime.Now - current.Since).TotalSeconds > 1.5) ShowLocked();
                    return;
                }
                probe = null;
                readyNext = DateTime.Now.AddSeconds(1);
                if (!relevant) return;
                if (!current.Ready) { ShowLocked(); return; }
                readyTimer.Stop();
                statusText.Text = T("Bereit.", "Ready.");
                string question = T("\nVorschau ansehen oder gleich alles ab deinem Startdatum importieren?", "\nLook at the preview or import everything since your start date?");
                if (readyReason == Reason.Locked) stage.SetScene("happy", "nod", T("Danke, jetzt sehe ich deine Fotos!", "Thanks, now I can see your photos!") + question);
                else if (readyReason == Reason.New) stage.SetScene("happy", "nod", T("Da ist ja dein Gerät!", "There's your device!") + question);
                else stage.SetScene("wave", "wave", T("Hallo! Ich bin Cosmo.", "Hi! I'm Cosmo.") + question);
                return;
            }
            if (path == null || hasPreview) { readyTimer.Stop(); return; }
            if (mode != Mode.Idle || DateTime.Now < readyNext) return;
            Probe started = new Probe { Path = path, Since = DateTime.Now };
            started.Job = readyWorker.Run(delegate { started.Ready = PhoneDevice.IsReady(path); });
            probe = started;
        }

        void ShowLocked()
        {
            if (readyReason == Reason.Locked) return;
            readyReason = Reason.Locked;
            if (Selected.IsApple == false)
            {
                statusText.Text = T("Gerät ist angeschlossen, gibt aber noch keine Fotos frei.", "The device is connected but does not share any photos yet.");
                stage.SetScene("thoughtful", "tilt", T("Da ist ja dein Gerät! Bitte entsperre es und stelle USB auf \"Dateiübertragung\". Das geht in den Benachrichtigungen.",
                    "There's your device! Please unlock it and set USB to \"File transfer\". You can do that in the notifications."));
                return;
            }
            statusText.Text = T("Gerät ist angeschlossen, aber noch gesperrt.", "The device is connected but still locked.");
            stage.SetScene("thoughtful", "tilt", T("Da ist ja dein Gerät! Bitte entsperre es und tippe auf \"Vertrauen\", falls es fragt.", "There's your device! Please unlock it and tap \"Trust\" if it asks."));
        }

        // ---------- Große Ansicht ----------

        // Reste, falls das Programm einmal hart beendet wurde
        static void RemoveOldViewFolders()
        {
            try
            {
                foreach (DirectoryInfo folder in new DirectoryInfo(Path.GetTempPath()).GetDirectories("PhotoImport-Ansicht-*"))
                    if (folder.LastWriteTime < DateTime.Now.AddDays(-1)) folder.Delete(true);
            }
            catch (Exception) { }
        }

        void ShowViewHint(string text)
        {
            viewHint.Text = text;
            viewHintBox.Visibility = Shown(text.Length > 0);
        }

        void StopVideo()
        {
            viewVideo.Stop();
            viewVideo.Close();
            viewVideo.Source = null;
            viewPlaying = false;
            viewFailedAt = null;
        }

        void OpenViewer(Tile tile)
        {
            if (mode != Mode.Pictures) return;
            StopVideo();
            viewTile = tile;
            viewPath = null;
            viewTitle.Text = tile.Name + "   ·   " + (tile.Date == null ? T("ohne Datum", "no date") : Texts.FullDate(tile.Date.Value) + ", " + tile.Date.Value.ToString("HH:mm", invariant));
            viewCheck.IsChecked = tile.IsChecked;
            viewImage.Source = tile.Image;          // kleines Bild, bis das große da ist
            viewImage.Visibility = Visibility.Visible;
            viewPlayer.Visibility = Shown(tile.IsVideo);
            viewPlayer.IsEnabled = viewOpen.IsEnabled = false;
            viewBack.IsEnabled = grid.Neighbour(tile, -1) != null;
            viewNext.IsEnabled = grid.Neighbour(tile, 1) != null;
            viewTime.Text = "";
            viewSeek.Value = 0;
            ShowViewHint(T("Wird geladen ...", "Loading ..."));
            viewer.Visibility = Visibility.Visible;
            main.IsEnabled = false;
            stage.Visibility = Visibility.Hidden;       // Cosmo pausiert
            viewer.Focus();
            viewWanted.Push(tile.Id);
            timer.Interval = TimeSpan.FromMilliseconds(25);
            viewTimer.Start();
        }

        void CloseViewer()
        {
            if (viewTile == null) return;
            viewTimer.Stop();
            StopVideo();
            viewWanted.Clear();
            timer.Interval = TimeSpan.FromMilliseconds(100);
            viewTile = null;
            viewImage.Source = null;
            viewer.Visibility = Visibility.Collapsed;
            main.IsEnabled = true;
            stage.Visibility = Visibility.Visible;
        }

        void MoveViewer(int step)
        {
            Tile tile = grid.Neighbour(viewTile, step);
            if (tile != null) OpenViewer(tile);
        }

        void SetPlaying(bool play)
        {
            if (!viewPlayer.IsEnabled) return;
            if (play) viewVideo.Play(); else viewVideo.Pause();
            viewPlaying = play;
            viewPlay.Content = play ? "Pause" : T("Abspielen", "Play");
        }

        // Der Hintergrund-Thread hat eine Datei bereitgestellt.
        void ShowView(ViewResult view)
        {
            if (viewTile == null || view.Id != viewTile.Id) return;
            if (view.Error != null) { ShowViewHint(T("Das Gerät hat diese Datei nicht herausgegeben: ", "The device did not hand over this file: ") + view.Error); return; }
            viewPath = view.Path;
            viewOpen.IsEnabled = true;
            if (viewTile.IsVideo)
            {
                viewVideo.LayoutTransform = new RotateTransform(view.Rotation);
                viewVideo.Source = new Uri(view.Path);
                viewVideo.Play();
            }
            else if (view.Picture != null) { viewImage.Source = view.Picture; ShowViewHint(""); }
            else ShowViewHint(T("Windows kann dieses Format hier nicht anzeigen. \"Mit Windows öffnen\" versucht es mit einem anderen Programm.", "Windows cannot show this format here. \"Open with Windows\" tries another program."));
        }

        void UpdateViewer()
        {
            if (viewPath == null)
            {
                ViewProgress loading = state.ViewProgress;
                if (loading.Id == viewTile.Id && loading.Size > 20 * MB)
                    ShowViewHint(T("Wird geladen ... ", "Loading ... ") + Math.Min(99, 100 * loading.BytesDone / loading.Size) + " %");
            }
            else if (viewPlayer.IsEnabled)
            {
                viewSeeking = true;
                viewSeek.Value = viewVideo.Position.TotalSeconds;
                viewSeeking = false;
                viewTime.Text = string.Format(invariant, "{0:m\\:ss} / {1:m\\:ss}", viewVideo.Position, TimeSpan.FromSeconds(viewSeek.Maximum));
            }
            // Manche iPhone-Videos melden einen Fehler und spielen trotzdem. Deshalb kurz abwarten.
            else if (viewFailedAt != null && (DateTime.Now - viewFailedAt.Value).TotalSeconds > 2)
            {
                viewFailedAt = null;
                ShowViewHint(T("Windows kann dieses Video hier nicht abspielen. \"Mit Windows öffnen\" versucht es mit einem anderen Programm.", "Windows cannot play this video here. \"Open with Windows\" tries another program."));
            }
        }

        void OnVideoOpened()
        {
            viewFailedAt = null;
            viewSeek.Maximum = viewVideo.NaturalDuration.HasTimeSpan ? viewVideo.NaturalDuration.TimeSpan.TotalSeconds : 0;
            viewImage.Visibility = Visibility.Collapsed;
            ShowViewHint("");
            viewPlayer.IsEnabled = true;
            SetPlaying(true);
        }

        void OnViewerKey(object sender, KeyEventArgs e)
        {
            if (viewTile == null) return;
            e.Handled = true;
            switch (e.Key)
            {
                case Key.Escape: CloseViewer(); break;
                case Key.Left: MoveViewer(-1); break;
                case Key.Right: MoveViewer(1); break;
                case Key.Space:
                    if (viewTile.IsVideo) SetPlaying(!viewPlaying);
                    else viewCheck.IsChecked = viewTile.IsChecked = !viewTile.IsChecked;
                    break;
                default: e.Handled = false; break;
            }
        }

        // ---------- Arbeitsschritte im Hintergrund ----------

        void StartStep(Mode newMode, Action<StepState> action)
        {
            mode = newMode;
            startedAt = DateTime.Now;
            copyStartedAt = null;
            StepState current = state = new StepState { Wanted = grid.Wanted, ViewWanted = viewWanted, ViewHovered = viewHovered };
            job = worker.Run(delegate { action(current); });
            progress.Value = 0;
            progress.IsIndeterminate = Locked;
            if (Locked) taskbar.ProgressState = TaskbarItemProgressState.Indeterminate;
            UpdateButtons();
            timer.Start();
        }

        void WhenFree(Action action)
        {
            // Laufende Vorschaubilder zuerst beenden
            if (mode == Mode.Idle) action(); else { state.Cancel = true; next = action; }
        }

        void SaveOptions()
        {
            // Ohne das Enddatum: Vergessen würde es beim nächsten Mal neue Fotos verschweigen.
            settings.TargetFolder = FolderText(targetBox);
            settings.ArchiveFolder = FolderText(archiveBox);
            settings.StartDate = dateBox.SelectedDate ?? settings.StartDate;
            settings.IncludeVideos = videoBox.IsChecked == true;
            settings.IncludeLiveVideos = liveBox.IsChecked == true;
            settings.Edits = (Edits)editsBox.SelectedIndex;
            settings.Cosmo = cosmoModes[cosmoBox.SelectedIndex];
            settings.MonthFolders = monthBox.IsChecked == true;
            settings.OpenFolder = openBox.IsChecked == true;
            settings.Theme = ThemeName;
            try { settings.Save(settingsPath); }
            catch (Exception error) { Log(T("Einstellungen konnten nicht gespeichert werden: ", "The settings could not be saved: ") + error.Message); }
        }

        // Prüft die Eingaben, merkt sie sich und liefert die Suchangaben (null bei Fehler).
        Search GetSearch()
        {
            string target = FolderText(targetBox);
            if (target.Length == 0 || !Path.IsPathRooted(target)) { Warn(T("Bitte einen vollständigen Zielordner angeben, z. B. E:\\Fotos.", "Please enter a complete destination folder, e.g. E:\\Photos.")); return null; }
            if (dateBox.SelectedDate == null) { Warn(T("Bitte ein gültiges Startdatum angeben.", "Please enter a valid start date.")); return null; }
            if (endBox.SelectedDate < dateBox.SelectedDate) { Warn(T("Das Enddatum liegt vor dem Startdatum.", "The end date is before the start date.")); return null; }
            SaveOptions();
            return new Search
            {
                SourcePath = Selected.Path, TargetFolder = target, StartDate = dateBox.SelectedDate.Value, EndDate = endBox.SelectedDate,
                IncludeVideos = settings.IncludeVideos, IncludeLiveVideos = settings.IncludeLiveVideos, Edits = settings.Edits
            };
        }

        void StartPreview()
        {
            Search search = GetSearch();
            if (search == null) return;
            ClearPreview();
            try { if (Directory.Exists(viewFolder)) Directory.Delete(viewFolder, true); } catch (Exception) { }
            StartStep(Mode.Scan, delegate(StepState s) { session.Scan(search, s); });
        }

        void StartImport()
        {
            Search search = GetSearch();
            if (search == null) return;
            bool months = settings.MonthFolders;
            if (!hasPreview) { StartStep(Mode.Import, delegate(StepState s) { session.ImportAll(search, months, s); }); return; }
            int[] ids = grid.CheckedIds();
            if (ids.Length > 0) StartStep(Mode.Import, delegate(StepState s) { session.ImportSelected(ids, search.TargetFolder, months, s); });
        }

        void StartPictures() { StartStep(Mode.Pictures, session.LoadPictures); }

        double ImportedShare { get { return state.BytesTotal > 0 ? (double)state.BytesDone / state.BytesTotal : (double)state.Position / state.Total; } }

        // Tempo und Restzeit, sobald genug kopiert wurde
        string RestText()
        {
            if (copyStartedAt == null) { copyStartedAt = DateTime.Now; return ""; }
            double seconds = (DateTime.Now - copyStartedAt.Value).TotalSeconds;
            if (seconds < 2 || state.BytesDone < MB) return "";
            double speed = state.BytesDone / seconds, rest = Math.Max(0, (state.BytesTotal - state.BytesDone) / speed);
            return "   ·   " + Math.Round(speed / MB) + " MB/s, " + (rest < 60 ? T("noch unter 1 Minute", "less than 1 minute left") : T("noch etwa " + Math.Ceiling(rest / 60) + " Minuten", "about " + Math.Ceiling(rest / 60) + " minutes left"));
        }

        void UpdateScene()
        {
            if (mode == Mode.Import && state.Total > 0)
            {
                stage.Progress = ImportedShare;
                int rest = state.Total - state.Position;
                stage.SetScene("progress", "nod", rest <= 3 ? T("Gleich geschafft!", "Almost there!")
                    : state.Position > state.Total / 2.0 ? T("Mehr als die Hälfte!\nNoch " + rest + ".", "More than half!\n" + rest + " to go.")
                    : T(state.Position + " von " + state.Total + " sind drüben.", state.Position + " of " + state.Total + " are across."));
                return;
            }
            double seconds = (DateTime.Now - startedAt).TotalSeconds;
            if (seconds > 10 && (int)(seconds / 8) % 2 == 1) stage.SetScene("rest", "breathe", T("Beim ersten Mal lässt sich das Handy Zeit.\nIch trinke kurz einen Kakao.", "The phone takes its time on the first run.\nI'll have a quick cocoa."));
            else stage.SetScene("focus", "tilt", T("Ich schaue mal, was es Neues gibt ...\n" + state.Found + " Dateien gesichtet", "Let me see what's new ...\n" + state.Found + " files spotted"));
        }

        void LogSkipped(ImportState s)
        {
            if (s.LiveSkipped > 0) Log(s.LiveSkipped + T(" kurze Videos von Live Photos ausgelassen", " short videos of Live Photos left out"));
            if (s.OriginalsSkipped > 0) Log(s.OriginalsSkipped + T(" Originale ausgelassen, weil es eine bearbeitete Fassung gibt", " originals left out because there is an edited version"));
            if (s.EditsSkipped > 0) Log(s.EditsSkipped + T(" bearbeitete Fassungen ausgelassen, weil es das Original gibt", " edited versions left out because the original exists"));
            if (s.SkippedFolders > 0) Log(s.SkippedFolders + T(" Monatsordner außerhalb des Zeitraums übersprungen", " monthly folders outside the period skipped"));
            if (s.Unreadable > 0)
                Log(T("ACHTUNG: " + s.Unreadable + " Dateien gibt das Gerät per USB nicht heraus, sie fehlen im Import. Was hilft, steht in der README.",
                    "WARNING: The device does not hand over " + s.Unreadable + " files via USB, they are missing from the import. See README.en.md for what helps."));
        }

        void OnTick()
        {
            StepState s = state;
            bool done = job.Done;       // zuerst lesen, damit keine letzte Meldung verloren geht
            string message;
            while (s.Messages.TryDequeue(out message)) Log(message);
            Thumbnail picture;
            for (int i = 0; i < 40 && s.Thumbnails.TryDequeue(out picture); i++) grid.SetImage(picture.Id, picture.Data, picture.Rotation);
            int id;
            while (s.Handled.TryDequeue(out id)) stage.Toss(grid.MarkDone(id));
            ViewResult view;
            while (s.Viewed.TryDequeue(out view)) ShowView(view);
            // Ruht die Maus auf einem Foto, schon laden: Der Doppelklick zeigt es dann sofort scharf.
            if (mode == Mode.Pictures && viewTile == null)
            {
                Tile tile = grid.Hovered;
                if (tile != null && tile == hovered && !tile.IsVideo && tile != prepared) { prepared = tile; viewHovered.Clear(); viewHovered.Push(tile.Id); }
                hovered = tile;
            }
            if (Locked)
            {
                statusText.Text = s.Cancel ? T("Wird nach der aktuellen Datei beendet ...", "Stopping after the current file ...") : s.Total > 0 ? s.Status + RestText() : s.Status;
                if (s.Total > 0)
                {
                    progress.IsIndeterminate = false;
                    progress.Value = 100 * ImportedShare;
                    taskbar.ProgressValue = progress.Value / 100;
                    taskbar.ProgressState = TaskbarItemProgressState.Normal;
                }
                UpdateScene();
            }
            if (done) CompleteStep();
        }

        void CompleteStep()
        {
            StepState s = state;
            Mode finished = mode;
            if (job.Error != null && s.Error == null) s.Error = job.Error.GetBaseException().Message;
            mode = Mode.Idle;
            timer.Stop();
            progress.IsIndeterminate = false;
            if (finished == Mode.Scan || finished == Mode.Import)
            {
                progress.Value = 0;
                stage.Progress = -1;
                // Ging etwas schief, bleibt das Symbol rot, bis das Fenster wieder vorn ist.
                bool unseen = !window.IsActive || window.WindowState == WindowState.Minimized;
                if ((s.Error != null || s.Failed > 0) && unseen) { taskbar.ProgressValue = 1; taskbar.ProgressState = TaskbarItemProgressState.Error; }
                else taskbar.ProgressState = TaskbarItemProgressState.None;
            }

            if (closing) { window.Close(); return; }
            if (s.Error != null)
            {
                Log(T("FEHLER: ", "ERROR: ") + s.Error);
                statusText.Text = T("Fehler: ", "Error: ") + s.Error;
                stage.SetScene("comfort", "breathe", T("Ohje, das hat nicht geklappt.\nWas schon kopiert ist, bleibt erhalten.", "Oh dear, that didn't work.\nWhatever is already copied stays safe."));
                // Womöglich inzwischen gesperrt: melden, sobald das Gerät wieder Ordner zeigt.
                if (s.NothingVisible)
                {
                    stage.SetScene("thoughtful", "tilt", T("Ich sehe keine Fotos. Ist dein Gerät gesperrt?\nEntsperre es, dann melde ich mich.", "I can't see any photos. Is your device locked?\nUnlock it and I'll let you know."));
                    StartReadyCheck(Reason.Locked);
                }
            }
            if (finished == Mode.Scan && s.Error == null) CompleteScan(s);
            else if (finished == Mode.Import) CompleteImport(s);
            UpdateButtons();
            if (next != null) { Action action = next; next = null; WhenFree(action); }
        }

        void CompleteScan(StepState s)
        {
            if (s.Cancel) { statusText.Text = T("Abgebrochen.", "Cancelled."); stage.SetScene("attentive", "idle", T("Alles klar, ich warte.", "All right, I'll wait.")); return; }
            LogSkipped(s);
            statusText.Text = s.Items.Count + T(" neue Dateien gefunden, ", " new files found, ") + s.AlreadyThere + T(" schon importiert", " already imported");
            Log(statusText.Text);
            if (s.Items.Count == 0) { stage.SetScene("happy", "idle", T("Nichts Neues, alles ist schon da!", "Nothing new, everything is already here!")); return; }
            ShowPreview(s.Items);
            stage.SetScene("ready", "nod", s.Items.Count + T(" neue Dateien! Klick auf alles, was hierbleiben soll. Ein Doppelklick zeigt es groß.", " new files! Click everything you don't want to copy. Double-click for a large view."));
            StartPictures();
        }

        void CompleteImport(StepState s)
        {
            LogSkipped(s);
            UpdateTargetHint();
            statusText.Text = (s.Error != null ? T("Fehler", "Error") : s.Cancel ? T("Abgebrochen", "Cancelled") : T("Fertig", "Done")) + ": "
                + s.Imported + T(" importiert, ", " imported, ") + s.AlreadyThere + T(" schon vorhanden, ", " already there, ") + s.TooOld + T(" zu alt, ", " too old, ")
                + (s.TooNew > 0 ? s.TooNew + T(" zu neu, ", " too new, ") : "") + s.Failed + T(" fehlgeschlagen", " failed");
            Log(statusText.Text);
            if (openBox.IsChecked == true && s.Imported > 0 && s.Error == null && !s.Cancel)
                // Mit Schrägstrich am Ende ist eindeutig der Ordner gemeint
                try { using (Process.Start(FolderText(targetBox).TrimEnd('\\') + "\\")) { } } catch (Exception error) { Log(T("Der Zielordner ließ sich nicht öffnen: ", "The destination folder could not be opened: ") + error.Message); }

            if (s.Error != null) { }        // Cosmo tröstet schon
            else if (s.Cancel) stage.SetScene("attentive", "idle", T("Abgebrochen. " + s.Imported + " sind schon drüben,\nden Rest holen wir später.", "Cancelled. " + s.Imported + " are already across,\nwe'll get the rest later."));
            else if (s.Failed > 0) stage.SetScene("comfort", "breathe", T(s.Imported + " importiert, aber " + s.Failed + " wollten nicht. Details stehen unten.", s.Imported + " imported, but " + s.Failed + " refused. See the details below."));
            else if (s.Imported > 0) { stage.SetScene("celebrate", "party", T("Geschafft! " + s.Imported + " Dateien sind sicher auf dem PC.", "Done! " + s.Imported + " files are safely on your PC.")); stage.Party(); }
            else stage.SetScene("happy", "idle", T("Nichts Neues, alles ist schon da!", "Nothing new, everything is already here!"));
            if (!hasPreview) return;
            grid.RemoveDone();
            if (grid.Count > 0 && s.Error == null) StartPictures();
        }

        // ---------- Startdatum vorschlagen ----------

        void UseLastImport()
        {
            string target = FolderText(targetBox);
            DateTime? last = target.Length > 0 && Path.IsPathRooted(target) ? ImportLog.LastImport(target) : null;
            if (last == null) { stage.SetScene("thoughtful", "tilt", T("In diesen Ordner habe ich noch nichts importiert.\nBitte wähle ein Startdatum.", "I haven't imported anything into this folder yet.\nPlease pick a start date.")); return; }
            endBox.SelectedDate = null;
            dateBox.SelectedDate = last.Value.Date;
            stage.SetScene("ready", "nod", T("Weiter ab " + Texts.DayAndMonth(last.Value) + ". Was von dem Tag schon da ist, lasse ich aus.", "Continuing from " + Texts.DayAndMonth(last.Value) + ". I'll skip what is already here from that day."));
        }

        void SelectArchive()
        {
            string folder = PickFolder(T("Ordner mit deinen vorhandenen Fotos auswählen", "Choose the folder with your existing photos"), archiveBox);
            if (folder != null) { archiveBox.Text = folder; SaveOptions(); }
        }

        void UseNewestPhoto()
        {
            if (FolderText(archiveBox).Length == 0) SelectArchive();
            string archive = FolderText(archiveBox);
            if (archive.Length == 0) return;
            if (!Path.IsPathRooted(archive) || !Directory.Exists(archive)) { Warn(T("Den Ordner deiner Sammlung gibt es nicht: ", "The folder of your collection does not exist: ") + archive); return; }
            NewestPhoto newest;
            Mouse.OverrideCursor = Cursors.Wait;
            try { newest = NewestPhoto.Find(archive); }
            catch (Exception error) { Log(T("FEHLER beim Lesen der Sammlung: ", "ERROR while reading the collection: ") + error.Message); return; }
            finally { Mouse.OverrideCursor = null; }
            if (newest == null) { stage.SetScene("thoughtful", "tilt", T("In deiner Sammlung finde ich kein Foto mit Aufnahmedatum.\nBitte wähle ein Startdatum.", "I can't find a photo with a capture date in your collection.\nPlease pick a start date.")); return; }
            endBox.SelectedDate = null;
            dateBox.SelectedDate = newest.Date.Date;
            SaveOptions();
            string root = Path.GetFullPath(archive);
            string name = newest.Path.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? newest.Path.Substring(root.Length).TrimStart('\\') : newest.Path;
            Log(T("Neuestes Foto der Sammlung: ", "Newest photo in the collection: ") + name + T(", aufgenommen am ", ", taken on ") + Texts.ShortDate(newest.Date) + newest.Date.ToString(" HH:mm", invariant));
            stage.SetScene("ready", "nod", T("Dein neuestes Foto ist vom " + Texts.LongDate(newest.Date) + ".\nAb diesem Tag suche ich.", "Your newest photo is from " + Texts.LongDate(newest.Date) + ".\nI'll search from that day on."));
        }

        // ---------- Fenster ----------

        void ChangeLanguage()
        {
            string language = languages[languageBox.SelectedIndex];
            if (closing || language == (Texts.English ? "en" : "de")) return;
            settings.Language = language;
            reopen = true;
            place = window.RestoreBounds;
            window.Close();
        }

        void ClearTaskbarError()
        {
            if (taskbar.ProgressState == TaskbarItemProgressState.Error && window.WindowState != WindowState.Minimized) taskbar.ProgressState = TaskbarItemProgressState.None;
        }

        void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            CloseViewer();
            SaveOptions();
            if (mode == Mode.Idle || closing) return;
            // Die angefangene Datei zu Ende lesen, sonst stört das die Verbindung zum iPhone.
            // Danach schließt sich das Fenster von selbst; ein zweiter Klick schließt sofort.
            e.Cancel = true;
            state.Cancel = true;
            closing = true;
            statusText.Text = T("Wird nach der aktuellen Datei geschlossen ...", "Closing after the current file ...");
        }
    }
}
