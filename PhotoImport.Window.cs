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
            public string Name, Page, Card, Field, Ink, Muted, Line, Accent, AccentInk, Soft, Warn, SkyTop, SkyBottom;
            public bool Dark;
        }

        static readonly Theme[] themes =
        {
            new Theme { Name = "Hell", Page = "#F4F6F9", Card = "#FFFFFF", Field = "#FFFFFF", Ink = "#1F2A37", Muted = "#64717F", Line = "#D8DEE6", Accent = "#2F6FDB", AccentInk = "#FFFFFF", Soft = "#E4ECF8", Warn = "#C02B2B", SkyTop = "#EAF2FC", SkyBottom = "#D3E3F6" },
            new Theme { Name = "Dunkel", Page = "#15181D", Card = "#1E2228", Field = "#252A32", Ink = "#E8ECF1", Muted = "#98A3B0", Line = "#363D47", Accent = "#5B9BF3", AccentInk = "#0D1726", Soft = "#2B3440", Warn = "#FF7B72", SkyTop = "#1B2230", SkyBottom = "#2A3850", Dark = true },
            new Theme { Name = "Kosmos", Page = "#0F1024", Card = "#191B38", Field = "#21244A", Ink = "#ECECFA", Muted = "#A3A5CC", Line = "#363A6B", Accent = "#F2C14E", AccentInk = "#221A05", Soft = "#2B2F5C", Warn = "#FF8A80", SkyTop = "#12132E", SkyBottom = "#3A2F66", Dark = true },
            new Theme { Name = "Ozean", Page = "#F2F8FA", Card = "#FFFFFF", Field = "#FFFFFF", Ink = "#20333E", Muted = "#5E6F77", Line = "#CFE0E8", Accent = "#286582", AccentInk = "#FFFFFF", Soft = "#E4F1F7", Warn = "#B8322A", SkyTop = "#E4F1F7", SkyBottom = "#BFDCE9" },
            new Theme { Name = "Salbei", Page = "#F5F8F5", Card = "#FFFFFF", Field = "#FFFFFF", Ink = "#2E3933", Muted = "#626C66", Line = "#D4E0D9", Accent = "#4F6E60", AccentInk = "#FFFFFF", Soft = "#E8F0EB", Warn = "#B03A2E", SkyTop = "#E8F0EB", SkyBottom = "#C9DDD2" },
            new Theme { Name = "Sand", Page = "#FAF7F3", Card = "#FFFFFF", Field = "#FFFFFF", Ink = "#3C342F", Muted = "#736860", Line = "#E6DACF", Accent = "#795B47", AccentInk = "#FFFFFF", Soft = "#F3EBE4", Warn = "#B03A2E", SkyTop = "#F7EFE7", SkyBottom = "#E8D5C4" }
        };
        const string WindowsTheme = "Wie Windows";
        const string Title = "PhotoImport by Cosmo";
        const double MB = 1024 * 1024;
        static readonly CultureInfo german = CultureInfo.GetCultureInfo("de-DE"), invariant = CultureInfo.InvariantCulture;

        readonly string sourceFolder, settingsPath;
        readonly ImportSettings settings;

        // Bedienelemente aus der XAML-Datei
        readonly Window window;
        readonly Grid main, options, viewer;
        readonly ComboBox themeBox, deviceBox;
        readonly TextBox targetBox, archiveBox;
        readonly DatePicker dateBox, endBox;
        readonly CheckBox monthBox, videoBox, editedBox, liveBox, openBox, viewCheck;
        readonly Button previewButton, startButton, cancelButton, allButton, noneButton, viewBack, viewNext, viewOpen, viewPlay;
        readonly TextBlock targetHint, emptyHint, statusText, viewTitle, viewHint, viewTime;
        readonly ItemsControl photos;
        readonly ProgressBar progress;
        readonly RichTextBox logBox;
        readonly Border viewHintBox;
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
        bool hasPreview, closing;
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
        public ImportWindow(string sourceFolder, string settingsPath)
        {
            WindowStyling.SetAppId();
            string appFolder = AppDomain.CurrentDomain.BaseDirectory, pictures = Path.Combine(appFolder, "assets\\cosmo");
            if (!Directory.Exists(pictures)) throw new DirectoryNotFoundException("Der Ordner „assets“ fehlt neben PhotoImport.exe. Bitte das ZIP ganz entpacken.");
            this.sourceFolder = sourceFolder;
            this.settingsPath = string.IsNullOrEmpty(settingsPath) ? ImportSettings.GetPath(appFolder, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)) : settingsPath;
            settings = ImportSettings.Read(this.settingsPath);
            session = new PreviewSession(viewFolder);

            using (Stream xaml = typeof(ImportWindow).Assembly.GetManifestResourceStream("PhotoImport.xaml")) window = (Window)XamlReader.Load(xaml);
            main = Find<Grid>("Main"); options = Find<Grid>("Options"); viewer = Find<Grid>("Viewer");
            themeBox = Find<ComboBox>("ThemeBox"); deviceBox = Find<ComboBox>("DeviceBox");
            targetBox = Find<TextBox>("TargetBox"); archiveBox = Find<TextBox>("ArchiveBox");
            dateBox = Find<DatePicker>("DateBox"); endBox = Find<DatePicker>("EndBox");
            monthBox = Find<CheckBox>("MonthBox"); videoBox = Find<CheckBox>("VideoBox"); editedBox = Find<CheckBox>("EditedBox");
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
            Border stageHost = Find<Border>("StageHost");
            stageHost.Child = stage;
            window.SizeChanged += delegate { UseCompactLayout(stageHost, window.ActualHeight < 900); };
            grid = new PhotoGrid(photos);

            dateBox.Language = endBox.Language = XmlLanguage.GetLanguage("de-DE");
            targetBox.Text = settings.TargetFolder;
            archiveBox.Text = settings.ArchiveFolder;
            dateBox.SelectedDate = settings.StartDate;
            monthBox.IsChecked = settings.MonthFolders;
            videoBox.IsChecked = settings.IncludeVideos;
            liveBox.IsChecked = settings.IncludeLiveVideos;
            editedBox.IsChecked = settings.OnlyEdited;
            openBox.IsChecked = settings.OpenFolder;

            themeBox.Items.Add(WindowsTheme);
            foreach (Theme theme in themes) themeBox.Items.Add(theme.Name);
            themeBox.SelectedItem = themes.Any(t => t.Name == settings.Theme) ? settings.Theme : WindowsTheme;
            SetTheme((string)themeBox.SelectedItem);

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

        T Find<T>(string name) { return (T)window.FindName(name); }

        static DispatcherTimer Every(int milliseconds, Action action)
        {
            DispatcherTimer result = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
            result.Tick += delegate { action(); };
            return result;
        }

        public void Run()
        {
            window.ShowDialog();
            try { if (Directory.Exists(viewFolder)) Directory.Delete(viewFolder, true); } catch (Exception) { }
            // Verbindung zum Gerät ordentlich schließen
            if (mode == Mode.Idle) worker.Run(session.Release).Wait(5000);
        }

        // Verbindet Bedienelemente und Aktionen.
        void Connect()
        {
            // Ein unerwarteter Fehler soll das Fenster nicht beenden, sondern im Protokoll stehen.
            window.Dispatcher.UnhandledException += delegate(object sender, DispatcherUnhandledExceptionEventArgs e)
            {
                e.Handled = true;
                string text = e.Exception.GetBaseException().Message;
                if (text != lastFailure) { lastFailure = text; Log("FEHLER: " + text); }
            };
            Find<Button>("RefreshButton").Click += delegate { WhenFree(delegate { UpdateDevices(false); }); };
            previewButton.Click += delegate { WhenFree(StartPreview); };
            startButton.Click += delegate { WhenFree(StartImport); };
            cancelButton.Click += delegate { state.Cancel = true; cancelButton.IsEnabled = false; };
            allButton.Click += delegate { grid.SetAll(true); };
            noneButton.Click += delegate { grid.SetAll(false); };
            grid.CheckedChanged += delegate { UpdateButtons(); };
            grid.OpenRequested += delegate(object sender, EventArgs e) { OpenViewer((Tile)sender); };
            themeBox.SelectionChanged += delegate { SetTheme((string)themeBox.SelectedItem); SaveOptions(); };

            // Diese Angaben ändern das Suchergebnis, eine geladene Vorschau passt dann nicht mehr.
            targetBox.TextChanged += delegate { hintTimer.Stop(); hintTimer.Start(); ResetPreview(); };
            dateBox.SelectedDateChanged += delegate { ResetPreview(); };
            endBox.SelectedDateChanged += delegate { ResetPreview(); };
            foreach (CheckBox box in new[] { videoBox, liveBox, editedBox })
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
                string folder = PickFolder("Zielordner auswählen", targetBox);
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
                try { using (Process.Start(viewPath)) { } } catch (Exception error) { Warn("Die Datei ließ sich nicht öffnen: " + error.Message); }
            };

            window.PreviewKeyDown += OnViewerKey;
            window.Activated += delegate { ClearTaskbarError(); };
            window.StateChanged += delegate { ClearTaskbarError(); };
            window.Closing += OnClosing;
            window.ContentRendered += delegate { UpdateDevices(false); deviceTimer.Start(); };
        }

        // ---------- Anzeige ----------

        // Niedriges Fenster (kleiner Laptop): Cosmo pausiert, seine Meldung steht in der Titelzeile. So bleibt Platz für die Fotos.
        void UseCompactLayout(Border stageHost, bool low)
        {
            if (low == stage.TextOnly) return;
            stage.TextOnly = low;
            Grid.SetRow(stageHost, low ? 0 : 3);
            stageHost.Margin = low ? new Thickness(0, 0, 230, 12) : new Thickness(0);
            Find<TextBlock>("AppTitle").Visibility = low ? Visibility.Hidden : Visibility.Visible;
            main.RowDefinitions[3].Height = new GridLength(low ? 0 : 160);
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
            if (Regex.IsMatch(text, "^(ACHTUNG|FEHLER)", RegexOptions.IgnoreCase)) run.SetResourceReference(TextElement.ForegroundProperty, "Warn");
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
                text = Directory.Exists(path.Substring(0, 3)) ? "Diesen Ordner gibt es noch nicht. Er wird beim Import erstellt." : "Das Laufwerk " + path.Substring(0, 2) + " ist nicht vorhanden.";
            targetHint.Text = text;
            targetHint.Visibility = Shown(text.Length > 0);
        }

        bool Locked { get { return mode == Mode.Scan || mode == Mode.Import; } }

        void UpdateButtons()
        {
            bool ready = !Locked && devices.Count > 0;
            options.IsEnabled = !Locked;
            photos.IsHitTestVisible = !Locked;
            cancelButton.IsEnabled = Locked && !state.Cancel;
            previewButton.IsEnabled = ready;
            allButton.IsEnabled = noneButton.IsEnabled = ready && hasPreview && grid.Count > 0;
            emptyHint.Text = hasPreview ? "Hier ist alles erledigt." : "Hier erscheinen deine Fotos, sobald du die Vorschau lädst.";
            emptyHint.Visibility = Shown(grid.Count == 0);
            startButton.Content = hasPreview ? grid.CheckedCount + " ausgewählte importieren" : "Alles importieren";
            startButton.IsEnabled = ready && (!hasPreview || grid.CheckedCount > 0);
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
            stage.SetScene("attentive", "idle", "Einstellung geändert. Lade die Vorschau einfach neu.");
        }

        void ShowPreview(List<MediaEntry> entries)
        {
            hasPreview = true;
            grid.SetTiles(entries.Select(e => new Tile
            {
                Id = e.Id, Date = e.Date, Name = e.Name, IsVideo = e.Kind != "Foto", Badge = e.Kind != "Foto" ? e.Kind : e.Edited ? "bearbeitet" : "",
                Tip = e.Name + "\n" + e.Kind + (e.Edited ? ", bearbeitet" : "") + ", " + Math.Round(e.Size / MB, 1).ToString(invariant) + " MB"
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
            if (!string.IsNullOrEmpty(sourceFolder) && Directory.Exists(sourceFolder)) devices.Insert(0, new PhoneDevice { Name = "Testordner: " + sourceFolder, Path = sourceFolder });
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
                statusText.Text = "Kein Gerät gefunden.";
                if (auto) stage.SetScene("attentive", "idle", "Gerät abgesteckt, bis bald!\nSobald es wieder da ist, melde ich mich.");
                else stage.SetScene("thoughtful", "tilt", "Ich sehe noch kein Handy. Steck es an und entsperre es.\niPhone: \"Vertrauen\" antippen.\nAndroid: USB auf \"Dateiübertragung\" stellen.");
                return;
            }
            statusText.Text = Selected.Name + " erkannt.";
            bool isNew = auto && added != null;
            if (isNew) stage.SetScene("happy", "nod", "Da ist ja dein Gerät!\nIch schaue kurz nach, ob es entsperrt ist ...");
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
                statusText.Text = "iPhone angesteckt, Windows richtet es gerade ein ...";
                stage.SetScene("happy", "nod", "Oh, ein iPhone! Einen Moment noch,\nWindows macht es gerade startklar.");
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
                statusText.Text = "Bereit.";
                const string question = "\nVorschau ansehen oder gleich alles importieren?";
                if (readyReason == Reason.Locked) stage.SetScene("happy", "nod", "Danke, jetzt sehe ich deine Fotos!" + question);
                else if (readyReason == Reason.New) stage.SetScene("happy", "nod", "Da ist ja dein Gerät!" + question);
                else stage.SetScene("wave", "wave", "Hallo! Ich bin Cosmo." + question);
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
                statusText.Text = "Gerät ist angeschlossen, gibt aber noch keine Fotos frei.";
                stage.SetScene("thoughtful", "tilt", "Da ist ja dein Gerät! Bitte entsperre es und stelle USB auf \"Dateiübertragung\". Das geht in den Benachrichtigungen.");
                return;
            }
            statusText.Text = "Gerät ist angeschlossen, aber noch gesperrt.";
            stage.SetScene("thoughtful", "tilt", "Da ist ja dein Gerät! Bitte entsperre es und tippe auf \"Vertrauen\", falls es fragt.");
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
            viewTitle.Text = tile.Name + "   ·   " + (tile.Date == null ? "ohne Datum" : tile.Date.Value.ToString("dddd, d. MMMM yyyy, HH:mm", german));
            viewCheck.IsChecked = tile.IsChecked;
            viewImage.Source = tile.Image;          // kleines Bild, bis das große da ist
            viewImage.Visibility = Visibility.Visible;
            viewPlayer.Visibility = Shown(tile.IsVideo);
            viewPlayer.IsEnabled = viewOpen.IsEnabled = false;
            viewBack.IsEnabled = grid.Neighbour(tile, -1) != null;
            viewNext.IsEnabled = grid.Neighbour(tile, 1) != null;
            viewTime.Text = "";
            viewSeek.Value = 0;
            ShowViewHint("Wird geladen ...");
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
            viewPlay.Content = play ? "Pause" : "Abspielen";
        }

        // Der Hintergrund-Thread hat eine Datei bereitgestellt.
        void ShowView(ViewResult view)
        {
            if (viewTile == null || view.Id != viewTile.Id) return;
            if (view.Error != null) { ShowViewHint("Das Gerät hat diese Datei nicht herausgegeben: " + view.Error); return; }
            viewPath = view.Path;
            viewOpen.IsEnabled = true;
            if (viewTile.IsVideo)
            {
                viewVideo.LayoutTransform = new RotateTransform(view.Rotation);
                viewVideo.Source = new Uri(view.Path);
                viewVideo.Play();
            }
            else if (view.Picture != null) { viewImage.Source = view.Picture; ShowViewHint(""); }
            else ShowViewHint("Windows kann dieses Format hier nicht anzeigen. \"Mit Windows öffnen\" versucht es mit einem anderen Programm.");
        }

        void UpdateViewer()
        {
            if (viewPath == null)
            {
                ViewProgress loading = state.ViewProgress;
                if (loading.Id == viewTile.Id && loading.Size > 20 * MB)
                    ShowViewHint("Wird geladen ... " + Math.Min(99, 100 * loading.BytesDone / loading.Size) + " %");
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
                ShowViewHint("Windows kann dieses Video hier nicht abspielen. \"Mit Windows öffnen\" versucht es mit einem anderen Programm.");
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
            settings.OnlyEdited = editedBox.IsChecked == true;
            settings.MonthFolders = monthBox.IsChecked == true;
            settings.OpenFolder = openBox.IsChecked == true;
            settings.Theme = (string)themeBox.SelectedItem;
            try { settings.Save(settingsPath); }
            catch (Exception error) { Log("Einstellungen konnten nicht gespeichert werden: " + error.Message); }
        }

        // Prüft die Eingaben, merkt sie sich und liefert die Suchangaben (null bei Fehler).
        Search GetSearch()
        {
            string target = FolderText(targetBox);
            if (target.Length == 0 || !Path.IsPathRooted(target)) { Warn("Bitte einen vollständigen Zielordner angeben, z. B. E:\\Fotos."); return null; }
            if (dateBox.SelectedDate == null) { Warn("Bitte ein gültiges Startdatum angeben."); return null; }
            if (endBox.SelectedDate < dateBox.SelectedDate) { Warn("Das Enddatum liegt vor dem Startdatum."); return null; }
            SaveOptions();
            return new Search
            {
                SourcePath = Selected.Path, TargetFolder = target, StartDate = dateBox.SelectedDate.Value, EndDate = endBox.SelectedDate,
                IncludeVideos = settings.IncludeVideos, IncludeLiveVideos = settings.IncludeLiveVideos, OnlyEdited = settings.OnlyEdited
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
            return "   ·   " + Math.Round(speed / MB) + " MB/s, noch " + (rest < 60 ? "unter 1 Minute" : "etwa " + Math.Ceiling(rest / 60) + " Minuten");
        }

        void UpdateScene()
        {
            if (mode == Mode.Import && state.Total > 0)
            {
                stage.Progress = ImportedShare;
                int rest = state.Total - state.Position;
                stage.SetScene("progress", "nod", rest <= 3 ? "Gleich geschafft!" : state.Position > state.Total / 2.0 ? "Mehr als die Hälfte!\nNoch " + rest + "." : state.Position + " von " + state.Total + " sind drüben.");
                return;
            }
            double seconds = (DateTime.Now - startedAt).TotalSeconds;
            if (seconds > 10 && (int)(seconds / 8) % 2 == 1) stage.SetScene("rest", "breathe", "Beim ersten Mal lässt sich das Handy Zeit.\nIch trinke kurz einen Kakao.");
            else stage.SetScene("focus", "tilt", "Ich schaue mal, was es Neues gibt ...\n" + state.Found + " Dateien gesichtet");
        }

        void LogSkipped(ImportState s)
        {
            if (s.LiveSkipped > 0) Log(s.LiveSkipped + " kurze Videos von Live Photos ausgelassen");
            if (s.OriginalsSkipped > 0) Log(s.OriginalsSkipped + " Originale ausgelassen, weil es eine bearbeitete Fassung gibt");
            if (s.SkippedFolders > 0) Log(s.SkippedFolders + " Monatsordner außerhalb des Zeitraums übersprungen");
            if (s.Unreadable > 0) Log("ACHTUNG: " + s.Unreadable + " Dateien gibt das Gerät per USB nicht heraus, sie fehlen im Import. Was hilft, steht in der README.");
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
                statusText.Text = s.Cancel ? "Wird nach der aktuellen Datei beendet ..." : s.Total > 0 ? s.Status + RestText() : s.Status;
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
                Log("FEHLER: " + s.Error);
                statusText.Text = "Fehler: " + s.Error;
                stage.SetScene("comfort", "breathe", "Ohje, das hat nicht geklappt.\nWas schon kopiert ist, bleibt erhalten.");
                // Womöglich inzwischen gesperrt: melden, sobald das Gerät wieder Ordner zeigt.
                if (s.Error.StartsWith("Keine Fotos gefunden", StringComparison.Ordinal))
                {
                    stage.SetScene("thoughtful", "tilt", "Ich sehe keine Fotos. Ist dein Gerät gesperrt?\nEntsperre es, dann melde ich mich.");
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
            if (s.Cancel) { statusText.Text = "Abgebrochen."; stage.SetScene("attentive", "idle", "Alles klar, ich warte."); return; }
            LogSkipped(s);
            statusText.Text = s.Items.Count + " neue Dateien gefunden, " + s.AlreadyThere + " schon importiert";
            Log(statusText.Text);
            if (s.Items.Count == 0) { stage.SetScene("happy", "idle", "Nichts Neues, alles ist schon da!"); return; }
            ShowPreview(s.Items);
            stage.SetScene("ready", "nod", s.Items.Count + " neue Dateien! Klick auf alles, was hierbleiben soll. Ein Doppelklick zeigt es groß.");
            StartPictures();
        }

        void CompleteImport(StepState s)
        {
            LogSkipped(s);
            UpdateTargetHint();
            statusText.Text = (s.Error != null ? "Fehler" : s.Cancel ? "Abgebrochen" : "Fertig") + ": " + s.Imported + " importiert, " + s.AlreadyThere + " schon vorhanden, "
                + s.TooOld + " zu alt, " + (s.TooNew > 0 ? s.TooNew + " zu neu, " : "") + s.Failed + " fehlgeschlagen";
            Log(statusText.Text);
            if (openBox.IsChecked == true && s.Imported > 0 && s.Error == null && !s.Cancel)
                // Mit Schrägstrich am Ende ist eindeutig der Ordner gemeint
                try { using (Process.Start(FolderText(targetBox).TrimEnd('\\') + "\\")) { } } catch (Exception error) { Log("Der Zielordner ließ sich nicht öffnen: " + error.Message); }

            if (s.Error != null) { }        // Cosmo tröstet schon
            else if (s.Cancel) stage.SetScene("attentive", "idle", "Abgebrochen. " + s.Imported + " sind schon drüben,\nden Rest holen wir später.");
            else if (s.Failed > 0) stage.SetScene("comfort", "breathe", s.Imported + " importiert, aber " + s.Failed + " wollten nicht. Details stehen unten.");
            else if (s.Imported > 0) { stage.SetScene("celebrate", "party", "Geschafft! " + s.Imported + " Dateien sind sicher auf dem PC."); stage.Party(); }
            else stage.SetScene("happy", "idle", "Nichts Neues, alles ist schon da!");
            if (!hasPreview) return;
            grid.RemoveDone();
            if (grid.Count > 0 && s.Error == null) StartPictures();
        }

        // ---------- Startdatum vorschlagen ----------

        void UseLastImport()
        {
            string target = FolderText(targetBox);
            DateTime? last = target.Length > 0 && Path.IsPathRooted(target) ? ImportLog.LastImport(target) : null;
            if (last == null) { stage.SetScene("thoughtful", "tilt", "In diesen Ordner habe ich noch nichts importiert.\nBitte wähle ein Startdatum."); return; }
            endBox.SelectedDate = null;
            dateBox.SelectedDate = last.Value.Date;
            stage.SetScene("ready", "nod", "Weiter ab " + last.Value.ToString("d. MMMM", german) + ". Was von dem Tag schon da ist, lasse ich aus.");
        }

        void SelectArchive()
        {
            string folder = PickFolder("Ordner mit deinen vorhandenen Fotos auswählen", archiveBox);
            if (folder != null) { archiveBox.Text = folder; SaveOptions(); }
        }

        void UseNewestPhoto()
        {
            if (FolderText(archiveBox).Length == 0) SelectArchive();
            string archive = FolderText(archiveBox);
            if (archive.Length == 0) return;
            if (!Path.IsPathRooted(archive) || !Directory.Exists(archive)) { Warn("Den Ordner deiner Sammlung gibt es nicht: " + archive); return; }
            NewestPhoto newest;
            Mouse.OverrideCursor = Cursors.Wait;
            try { newest = NewestPhoto.Find(archive); }
            catch (Exception error) { Log("FEHLER beim Lesen der Sammlung: " + error.Message); return; }
            finally { Mouse.OverrideCursor = null; }
            if (newest == null) { stage.SetScene("thoughtful", "tilt", "In deiner Sammlung finde ich kein Foto mit Aufnahmedatum.\nBitte wähle ein Startdatum."); return; }
            endBox.SelectedDate = null;
            dateBox.SelectedDate = newest.Date.Date;
            SaveOptions();
            string root = Path.GetFullPath(archive);
            string name = newest.Path.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? newest.Path.Substring(root.Length).TrimStart('\\') : newest.Path;
            Log("Neuestes Foto der Sammlung: " + name + ", aufgenommen am " + newest.Date.ToString("dd.MM.yyyy HH:mm", german));
            stage.SetScene("ready", "nod", "Dein neuestes Foto ist vom " + newest.Date.ToString("d. MMMM yyyy", german) + ".\nAb diesem Tag suche ich.");
        }

        // ---------- Fenster ----------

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
            statusText.Text = "Wird nach der aktuellen Datei geschlossen ...";
        }
    }
}
