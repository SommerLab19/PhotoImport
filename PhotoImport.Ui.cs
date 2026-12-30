// Fotogitter der Vorschau und die Cosmo-Bühne (C# 5, WPF).
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PhotoImport
{
    public static class WindowStyling
    {
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SetCurrentProcessExplicitAppUserModelID(string id);

        // Titelleiste in den Farben des Designs (Hintergrund und Schrift ab Windows 11).
        public static void SetTitleBar(Window window, bool dark, string back, string ink)
        {
            IntPtr handle = new WindowInteropHelper(window).EnsureHandle();
            int mode = dark ? 1 : 0, caption = ColorRef(back), text = ColorRef(ink);
            DwmSetWindowAttribute(handle, 20, ref mode, 4);
            DwmSetWindowAttribute(handle, 35, ref caption, 4);
            DwmSetWindowAttribute(handle, 36, ref text, 4);
        }

        static int ColorRef(string color)
        {
            Color c = (Color)ColorConverter.ConvertFromString(color);
            return c.R | c.G << 8 | c.B << 16;
        }

        public static void SetColor(Window window, string key, string color)
        {
            SolidColorBrush brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            brush.Freeze();
            window.Resources[key] = brush;
        }

        // Fester Name, unter dem Windows die Fenster in der Taskleiste zusammenfasst.
        public static void SetAppId() { SetCurrentProcessExplicitAppUserModelID("PhotoImport"); }
    }

    // Rückfrage in den Farben des Designs und in der Sprache des Programms.
    public static class Question
    {
        // Liefert true für yes. Esc, Alt+F4 und die Eingabetaste bedeuten no.
        public static bool Ask(Window owner, string title, string text, string yes, string no)
        {
            Button yesButton = new Button { Content = yes, Margin = new Thickness(0, 0, 8, 0) }, noButton = new Button { Content = no, IsDefault = true, IsCancel = true };
            AutomationProperties.SetAutomationId(yesButton, "QuestionYes");
            AutomationProperties.SetAutomationId(noButton, "QuestionNo");
            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
            buttons.Children.Add(yesButton);
            buttons.Children.Add(noButton);
            TextBlock body = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
            AutomationProperties.SetAutomationId(body, "QuestionText");
            StackPanel content = new StackPanel();
            content.Children.Add(new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold });
            content.Children.Add(body);
            content.Children.Add(buttons);
            Border card = new Border { Child = content, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(22, 18, 22, 18) };
            card.SetResourceReference(Border.BackgroundProperty, "Card");
            card.SetResourceReference(Border.BorderBrushProperty, "Line");
            Window window = new Window
            {
                Title = title, Content = card, Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner, Width = 460, SizeToContent = SizeToContent.Height,
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
                FontFamily = owner.FontFamily, FontSize = owner.FontSize, UseLayoutRounding = true
            };
            window.Resources.MergedDictionaries.Add(owner.Resources);
            window.SetResourceReference(Control.ForegroundProperty, "Ink");
            TextOptions.SetTextFormattingMode(window, TextFormattingMode.Display);
            yesButton.Click += delegate { window.DialogResult = true; };
            window.Loaded += delegate { noButton.Focus(); };
            UIElement behind = (UIElement)owner.Content;
            behind.Opacity = 0.45;
            try { return window.ShowDialog() == true; }
            finally { behind.Opacity = 1; }
        }
    }

    public static class Pictures
    {
        // Lädt ein Foto in Bildschirmgröße und richtig gedreht. Darf im Hintergrund laufen.
        public static ImageSource Load(string path, int degrees)
        {
            int width;
            using (FileStream file = File.OpenRead(path))
                width = BitmapDecoder.Create(file, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0].PixelWidth;
            BitmapImage image = new BitmapImage();
            using (FileStream file = File.OpenRead(path))
            {
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                if (width > 2600) image.DecodePixelWidth = 2600;
                image.StreamSource = file;
                image.EndInit();
            }
            image.Freeze();
            if (degrees == 0) return image;
            TransformedBitmap turned = new TransformedBitmap(image, new RotateTransform(degrees));
            turned.Freeze();
            return turned;
        }
    }

    // ---------- Fotogitter ----------

    public class Tile : INotifyPropertyChanged
    {
        internal PhotoGrid Owner;
        bool isChecked = true, isDone, requested;
        byte[] data;
        int rotation;

        public int Id { get; set; }
        public DateTime? Date { get; set; }
        public string Badge { get; set; }
        public string Tip { get; set; }
        public string Name { get; set; }
        public bool IsVideo { get; set; }
        public string Time { get { return Date == null ? "" : Date.Value.ToString("HH:mm"); } }
        public event PropertyChangedEventHandler PropertyChanged;

        public bool IsChecked
        {
            get { return isChecked; }
            set { if (value != isChecked) { isChecked = value; Notify("IsChecked"); if (Owner != null) Owner.OnChecked(value ? 1 : -1); } }
        }

        // Schon importiert: wird abgedunkelt und nach dem Import entfernt.
        public bool IsDone { get { return isDone; } internal set { isDone = value; Notify("IsDone"); } }

        // Wird nur für sichtbare Kacheln abgefragt und erst dann dekodiert, das spart viel Speicher.
        public ImageSource Image
        {
            get
            {
                if (data != null) return Decode(data, rotation, 180);
                if (!requested && Owner != null) { requested = true; Owner.Wanted.Push(Id); }
                return null;
            }
        }

        internal void SetImage(byte[] value, int degrees) { data = value; rotation = degrees; Notify("Image"); }

        internal static ImageSource Decode(byte[] data, int degrees, int width)
        {
            try
            {
                BitmapImage image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                if (data.Length > 100000) image.DecodePixelWidth = width;
                image.StreamSource = new MemoryStream(data);
                image.EndInit();
                image.Freeze();
                // Android liefert manche Vorschaubilder schon gedreht: Ein Hochkantbild nicht noch einmal kippen.
                if (degrees == 0 || degrees % 180 != 0 && image.PixelHeight > image.PixelWidth) return image;
                TransformedBitmap turned = new TransformedBitmap(image, new RotateTransform(degrees));
                turned.Freeze();
                return turned;
            }
            catch (Exception) { return null; }      // unbekanntes Format: Platzhalter bleibt
        }

        void Notify(string name) { if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(name)); }
    }

    public class TileRow
    {
        public string Title { get; internal set; }      // nur in der ersten Zeile eines Tages
        public Tile[] Tiles { get; internal set; }
        internal List<Tile> Day;
    }

    // Ordnet Kacheln nach Tagen in Zeilen. Nur sichtbare Zeilen werden gezeichnet.
    public class PhotoGrid
    {
        const double TileWidth = 134;
        readonly ItemsControl view;
        readonly Dictionary<int, Tile> byId = new Dictionary<int, Tile>();
        List<Tile> tiles = new List<Tile>();
        int columns = 1;
        bool bulk;

        public readonly ConcurrentStack<int> Wanted = new ConcurrentStack<int>();
        public int CheckedCount { get; private set; }
        public int Count { get { return tiles.Count; } }
        public Tile Hovered { get; private set; }       // Kachel unter der Maus
        public event EventHandler CheckedChanged;
        public event EventHandler OpenRequested;        // sender ist die Kachel

        public PhotoGrid(ItemsControl itemsControl)
        {
            view = itemsControl;
            view.SizeChanged += delegate { if (Columns() != columns) Layout(); };
            view.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnClick));
            view.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                Tile tile = TileOf(e.OriginalSource);
                if (e.ClickCount != 2 || tile == null) return;
                e.Handled = true;
                tile.IsChecked = !tile.IsChecked;       // der erste Klick hat schon umgeschaltet
                Open(tile);
            };
            view.PreviewMouseMove += delegate(object sender, MouseEventArgs e) { Hovered = TileOf(e.OriginalSource); };
            view.MouseLeave += delegate { Hovered = null; };
            view.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                Tile tile = TileOf(e.OriginalSource);
                if (e.Key != Key.Enter || tile == null) return;
                e.Handled = true;
                Open(tile);
            };
        }

        static Tile TileOf(object source)
        {
            FrameworkElement element = source as FrameworkElement;
            return element == null ? null : element.DataContext as Tile;
        }

        void Open(Tile tile) { if (OpenRequested != null && !tile.IsDone) OpenRequested(tile, EventArgs.Empty); }

        // Nächste oder vorige Kachel, null am Ende.
        public Tile Neighbour(Tile tile, int step)
        {
            int index = tiles.IndexOf(tile) + step;
            return index < 0 || index >= tiles.Count ? null : tiles[index];
        }

        int Columns() { return Math.Max(1, (int)((view.ActualWidth - 24) / TileWidth)); }

        void OnClick(object sender, RoutedEventArgs e)
        {
            Button button = e.OriginalSource as Button;
            if (button != null && button.DataContext is Tile) { Open((Tile)button.DataContext); return; }     // Lupe
            // Klick auf eine Tagesüberschrift wählt den ganzen Tag an oder ab.
            TileRow row = button == null ? null : button.DataContext as TileRow;
            if (row == null) return;
            bool all = row.Day.TrueForAll(delegate(Tile t) { return t.IsChecked; });
            SetChecked(row.Day, !all);
        }

        public void SetTiles(Tile[] items)
        {
            Wanted.Clear();
            Hovered = null;
            byId.Clear();
            tiles = new List<Tile>(items);
            CheckedCount = 0;
            foreach (Tile tile in tiles) { tile.Owner = this; byId[tile.Id] = tile; if (tile.IsChecked) CheckedCount++; }
            Layout();
        }

        public void SetImage(int id, byte[] data, int rotation)
        {
            Tile tile;
            if (byId.TryGetValue(id, out tile)) tile.SetImage(data, rotation);
        }

        // Markiert eine Datei als erledigt und liefert ihr Bild für die Animation.
        public ImageSource MarkDone(int id)
        {
            Tile tile;
            if (!byId.TryGetValue(id, out tile)) return null;
            tile.IsDone = true;
            return tile.Image;
        }

        public void RemoveDone()
        {
            tiles.RemoveAll(delegate(Tile t) { if (!t.IsDone) return false; if (t.IsChecked) CheckedCount--; byId.Remove(t.Id); return true; });
            Layout();
        }

        public void SetAll(bool value) { SetChecked(tiles, value); }

        void SetChecked(List<Tile> items, bool value)
        {
            bulk = true;
            foreach (Tile tile in items) tile.IsChecked = value;
            bulk = false;
            OnChecked(0);
        }

        internal void OnChecked(int change)
        {
            CheckedCount += change;
            if (!bulk && CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
        }

        public int[] CheckedIds()
        {
            List<int> ids = new List<int>();
            foreach (Tile tile in tiles) if (tile.IsChecked && !tile.IsDone) ids.Add(tile.Id);
            return ids.ToArray();
        }

        void Layout()
        {
            columns = Columns();
            List<TileRow> rows = new List<TileRow>();
            for (int i = 0; i < tiles.Count; )
            {
                int end = i;
                DateTime? day = DayOf(tiles[i]);
                while (end < tiles.Count && DayOf(tiles[end]) == day) end++;
                List<Tile> group = tiles.GetRange(i, end - i);
                string title = (day == null ? Texts.T("Ohne Datum", "No date") : Texts.FullDate(day.Value)) + "  ·  " + group.Count;
                for (int k = 0; k < group.Count; k += columns)
                    rows.Add(new TileRow { Title = k == 0 ? title : null, Day = group, Tiles = group.GetRange(k, Math.Min(columns, group.Count - k)).ToArray() });
                i = end;
            }
            view.ItemsSource = rows;
        }

        static DateTime? DayOf(Tile tile) { return tile.Date == null ? (DateTime?)null : tile.Date.Value.Date; }
    }

    // ---------- Cosmo ----------

    // Zeichnet Bewegungen mit der Bildwiederholrate des Monitors. Sie laufen über einfache Federn,
    // dadurch gehen sie weich ineinander über.
    public class CosmoStage : FrameworkElement
    {
        class Sprite { public ImageSource Image; public double Left, Width, Height; }
        class Photo { public ImageSource Picture; public double Start, Spin, Arc; public bool Noticed; }
        class Particle { public double X, Y, Vx, Vy, Gravity, Angle, Spin, Life, Age, Size; public Brush Brush; public string Glyph; }
        class Act
        {
            public string Pose, Motion, Text; public double Seconds;
            public Act(string pose, string motion, double seconds, string text) { Pose = pose; Motion = motion; Seconds = seconds; Text = text; }
        }

        const double Tall = 106;
        // Nur die Meldung zeigen, wenn Cosmo ausgeschaltet oder für ihn kein Platz ist. Dann wird auch nichts bewegt.
        public bool TextOnly
        {
            get { return textOnly; }
            set
            {
                if (value == textOnly) return;
                textOnly = value;
                act = null; photos.Clear(); particles.Clear();
                bubbleText = sceneText;
                Attach();
                InvalidateVisual();
            }
        }
        bool textOnly;
        public bool Calm { get; set; }          // Cosmo steht ruhig, wechselt nur die Pose
        // Die Bilder zeigen Cosmo verschieden groß. Je Pose: Maßstab (aus Gesichts- und Körperhöhe gemessen)
        // und Gesichtsmitte in Pixeln, damit Größe und Standort beim Posenwechsel gleich bleiben.
        static readonly Dictionary<string, double[]> Fit = new Dictionary<string, double[]>
        {
            { "attentive", new[] { 0.362, 73 } }, { "calm", new[] { 0.367, 74 } }, { "celebrate", new[] { 0.435, 82 } }, { "comfort", new[] { 0.367, 75 } },
            { "focus", new[] { 0.376, 83 } }, { "happy", new[] { 0.324, 71 } }, { "learn", new[] { 0.313, 163 } }, { "move", new[] { 0.311, 150 } },
            { "progress", new[] { 0.304, 161 } }, { "ready", new[] { 0.304, 171 } }, { "remind", new[] { 0.402, 92 } }, { "reset", new[] { 0.306, 167 } },
            { "rest", new[] { 0.273, 166 } }, { "self-compassion", new[] { 0.307, 151 } }, { "thoughtful", new[] { 0.362, 75 } }, { "wave", new[] { 0.453, 102 } }
        };
        static readonly Typeface Face = new Typeface("Segoe UI");
        readonly Dictionary<string, Sprite> sprites = new Dictionary<string, Sprite>();
        readonly List<Photo> photos = new List<Photo>();
        readonly List<Particle> particles = new List<Particle>();
        readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        readonly Random random = new Random();
        bool calm { get { return Calm || !SystemParameters.ClientAreaAnimation; } }     // auch laut Windows-Einstellung "Animationseffekte"

        // Vorgabe von außen
        string scenePose = "wave", sceneMotion = "wave", sceneText = "";
        double progress = -1, sceneSince;
        // Eigenleben
        Act act;
        double actUntil, nextAct = 9, nextBlink = 3, blinkUntil, strollTo = double.NaN;
        int clicks, lastMilestone;
        // Bewegung
        double now, x = -70, speed, height, rise, squash, squashSpeed, turn, turnSpeed, props, facing = 1, step;
        string shownPose = "wave", previousPose;
        double poseSince, bubbleSince, bubbleX = double.NaN;
        string bubbleText = "";
        Rect body;
        // Farben
        Brush sky, floorBrush, bubbleBrush, inkBrush, starBrush;
        Pen floorPen, bubblePen;
        bool dark;

        public CosmoStage()
        {
            ClipToBounds = true;
            SetTheme("#EDF2F6", "#D6E2EE", "#B4C5D4", "#FFFFFF", "#344656", false);
            // Nur zeichnen, solange Cosmo zu sehen ist. Das hält die große Ansicht flott.
            IsVisibleChanged += delegate { Attach(); };
        }

        void Attach()
        {
            CompositionTarget.Rendering -= OnFrame;
            if (IsVisible && !textOnly) CompositionTarget.Rendering += OnFrame;
        }

        // Fortschritt 0..1 während des Imports, sonst -1.
        public double Progress
        {
            get { return progress; }
            set { if (progress < 0 && value >= 0) lastMilestone = 0; progress = Math.Min(1, value); }
        }

        static Brush Solid(string color) { Brush brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)); brush.Freeze(); return brush; }

        public void SetTheme(string top, string bottom, string line, string bubble, string ink, bool isDark)
        {
            sky = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(top), (Color)ColorConverter.ConvertFromString(bottom), 90);
            sky.Freeze();
            floorBrush = Solid(line); bubbleBrush = Solid(bubble); inkBrush = Solid(ink); starBrush = Solid(isDark ? "#FFE9A8" : "#FFFFFF");
            floorPen = new Pen(floorBrush, 2); floorPen.Freeze();
            bubblePen = new Pen(floorBrush, 1); bubblePen.Freeze();
            dark = isDark;
            InvalidateVisual();
        }

        // Die Startpose sofort, alle anderen im Hintergrund, damit das Fenster schneller erscheint.
        public void LoadSprites(string folder)
        {
            const string first = "wave";
            sprites[first] = LoadSprite(Path.Combine(folder, "cosmo-" + first + ".png"), first);
            System.Threading.Thread thread = new System.Threading.Thread(delegate()
            {
                foreach (string file in Directory.GetFiles(folder, "cosmo-*.png"))
                {
                    string name = Path.GetFileNameWithoutExtension(file).Substring(6);
                    if (name == first) continue;
                    Sprite sprite = LoadSprite(file, name);
                    Dispatcher.BeginInvoke(new Action(delegate { sprites[name] = sprite; }));
                }
                System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
            });
            thread.SetApartmentState(System.Threading.ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
        }

        static Sprite LoadSprite(string file, string name)
        {
            BitmapImage source = new BitmapImage();
            source.BeginInit();
            source.CacheOption = BitmapCacheOption.OnLoad;
            source.UriSource = new Uri(file);
            source.EndInit();
            int bottom = LastVisibleRow(source);
            double[] fit;
            if (!Fit.TryGetValue(name, out fit)) fit = new[] { Tall / source.PixelHeight, source.PixelWidth / 2.0 };
            double scale = fit[0];
            double width = source.PixelWidth * scale, tall = bottom * scale;
            // Einmal hochwertig verkleinern, danach rechnet nur noch die Grafikkarte.
            DrawingVisual visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            const double detail = 1.6;
            using (DrawingContext context = visual.RenderOpen())
                context.DrawImage(new CroppedBitmap(source, new Int32Rect(0, 0, source.PixelWidth, bottom)), new Rect(0, 0, width * detail, tall * detail));
            RenderTargetBitmap image = new RenderTargetBitmap((int)Math.Ceiling(width * detail), (int)Math.Ceiling(tall * detail), 96, 96, PixelFormats.Pbgra32);
            image.Render(visual);
            image.Freeze();
            return new Sprite { Image = image, Left = -10 - fit[1] * scale, Width = width, Height = tall };
        }

        // Leere Zeilen unten weglassen, damit Cosmo in jeder Pose auf dem Boden steht.
        static int LastVisibleRow(BitmapSource source)
        {
            BitmapSource pixels = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            int stride = pixels.PixelWidth * 4;
            byte[] data = new byte[stride * pixels.PixelHeight];
            pixels.CopyPixels(data, stride, 0);
            for (int i = data.Length - 1; i >= 0; i -= 4) if (data[i] > 60) return i / stride + 1;
            return pixels.PixelHeight;
        }

        // motion: idle und wave lassen Cosmo Eigenleben, sonst tilt, nod, breathe, party.
        public void SetScene(string pose, string motion, string text)
        {
            if (pose != scenePose || motion != sceneMotion)
            {
                sceneSince = now; act = null; strollTo = double.NaN; clicks = 0;
                nextAct = now + 7 + random.NextDouble() * 4;
            }
            scenePose = pose; sceneMotion = motion; sceneText = text ?? "";
            if (textOnly && bubbleText != sceneText) { bubbleText = sceneText; InvalidateVisual(); }
        }

        // Ein Foto fliegt vom Gerät in den Ordner.
        public void Toss(ImageSource picture)
        {
            if (photos.Count < 8 && !calm && !textOnly) photos.Add(new Photo { Picture = picture, Start = now, Spin = random.Next(-30, 31), Arc = 0.75 + random.NextDouble() * 0.35 });
        }

        public void Party()
        {
            if (calm || textOnly) return;
            string[] colors = { "#F6C343", "#6495ED", "#FA8072", "#3CB371", "#DA70D6" };
            for (int i = 0; i < 90; i++)
                particles.Add(new Particle
                {
                    X = random.NextDouble() * ActualWidth, Y = -random.NextDouble() * 160, Vx = random.Next(-30, 31), Vy = random.Next(50, 110), Gravity = 20,
                    Angle = random.Next(360), Spin = random.Next(-260, 261), Life = 5, Size = 7, Brush = Solid(colors[random.Next(colors.Length)])
                });
        }

        void Sparkle(string glyph, int count, string color)
        {
            Brush brush = Solid(color);
            for (int i = 0; i < count; i++)
                particles.Add(new Particle
                {
                    X = x + random.Next(-30, 31), Y = Floor - height - 60 - random.Next(40), Vx = random.Next(-45, 46), Vy = -random.Next(25, 70),
                    Gravity = 45, Life = 1.3 + random.NextDouble() * 0.5, Size = 11 + random.Next(7), Glyph = glyph, Brush = brush
                });
        }

        void Dust()
        {
            for (int i = 0; i < 3; i++)
                particles.Add(new Particle { X = x - facing * 14, Y = Floor - 3, Vx = -facing * random.Next(10, 45), Vy = -random.Next(5, 28), Gravity = 30, Life = 0.5, Size = 3 + random.Next(4), Brush = floorBrush });
        }

        void Jump(double power) { if (height < 1) { rise = power; squashSpeed = 2.2; } }

        void Do(Act next) { act = next; actUntil = now + next.Seconds; }

        double Floor { get { return ActualHeight - 16; } }
        double Home { get { return Math.Min(130, ActualWidth / 4); } }
        bool Relaxed { get { return progress < 0 && (sceneMotion == "idle" || sceneMotion == "wave"); } }

        protected override void OnMouseMove(MouseEventArgs e) { Cursor = body.Contains(e.GetPosition(this)) ? Cursors.Hand : null; }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (!body.Contains(e.GetPosition(this))) return;
            clicks++;
            nextAct = now + 8;
            switch (clicks % 5)
            {
                case 1: Jump(300); Do(new Act("happy", "nod", 1.6, Texts.T("Hihi!", "Hee hee!"))); break;
                case 2: Do(new Act("self-compassion", "breathe", 2.2, Texts.T("Ich mag dich auch!", "I like you too!"))); Sparkle("♥", 6, "#F27C8D"); break;
                case 3: Jump(380); turnSpeed = 720; Do(new Act("celebrate", "nod", 1.6, Texts.T("Salto!", "Somersault!"))); break;
                case 4: Do(new Act("remind", "tilt", 2, Texts.T("Ich arbeite hier, weißt du?", "I'm working here, you know?"))); break;
                default: Jump(260); Sparkle("✦", 8, "#F6C343"); Do(new Act("celebrate", "party", 2, Texts.T("Juhu!", "Yippee!"))); break;
            }
        }

        void PlanLife()
        {
            if (act != null && now > actUntil) { act = null; strollTo = double.NaN; nextAct = now + 6 + random.NextDouble() * 6; }
            if (!Relaxed || act != null || now < nextAct || calm) return;
            // Lange nichts passiert: Cosmo döst, bis wieder etwas geschieht.
            if (now - sceneSince > 90) { Do(new Act("calm", "sleep", 12, "")); return; }
            switch (random.Next(9))
            {
                case 0: Do(new Act("thoughtful", "tilt", 3, null)); break;
                case 1: Do(new Act("learn", "nod", 5, null)); break;
                case 2: Do(new Act("rest", "breathe", 6, null)); break;
                case 3: Jump(260); Do(new Act("happy", "nod", 1.8, null)); break;
                case 4: Do(new Act("reset", "tilt", 2.4, null)); break;
                case 5: Do(new Act("wave", "wave", 2.6, null)); break;
                case 6: Jump(330); turnSpeed = 720; Do(new Act("celebrate", "nod", 1.5, null)); Sparkle("✦", 5, "#F6C343"); break;
                default:
                    Do(new Act("attentive", "breathe", 7, null));
                    strollTo = Home + 60 + random.NextDouble() * Math.Max(60, ActualWidth * 0.45);
                    break;
            }
        }

        void OnFrame(object sender, EventArgs e)
        {
            double time = clock.Elapsed.TotalSeconds, dt = Math.Min(0.05, time - now);
            // Steht Cosmo ruhig, genügen weniger Bilder, im Hintergrund ohne Import noch weniger.
            bool moving = progress >= 0 || Math.Abs(speed) > 5 || height > 0 || photos.Count > 0 || particles.Count > 0
                || sceneMotion == "party" || time - poseSince < 0.4 || time - bubbleSince < 0.4;
            Window window = Window.GetWindow(this);
            bool background = window != null && !window.IsActive && progress < 0;
            if (dt < (background || calm ? 0.03 : moving ? 0.004 : 0.0105) || !IsVisible || ActualWidth < 50) return;
            if (window != null && window.WindowState == WindowState.Minimized) return;
            now = time;
            PlanLife();

            if (calm)
            {
                // Keine Sprünge, Drehungen und fliegenden Teile
                height = rise = squash = squashSpeed = turn = turnSpeed = 0;
                photos.Clear(); particles.Clear();
            }

            // Laufen: sanft beschleunigen und abbremsen
            double target = progress >= 0 ? 130 + progress * (ActualWidth - 270) : double.IsNaN(strollTo) ? Home : strollTo;
            double distance = target - x, limit = Math.Max(150, Math.Abs(distance) * 1.6);
            double wish = Math.Max(-limit, Math.Min(limit, distance * 4));
            speed += (wish - speed) * Math.Min(1, dt * 9);
            x += speed * dt;
            if (calm) { x = target; speed = 0; }
            bool walking = Math.Abs(speed) > 14;
            if (walking)
            {
                facing = Math.Sign(speed);
                double before = step;
                step += dt * (2.2 + Math.Abs(speed) / 90);
                if ((int)before != (int)step && height < 1) Dust();
            }

            // Springen und federn
            if (height > 0 || rise > 0)
            {
                height += rise * dt;
                rise -= 900 * dt;
                if (height <= 0) { height = 0; squashSpeed = -Math.Min(4, Math.Abs(rise) / 80); rise = 0; if (Math.Abs(turn) > 1) { turn = 0; turnSpeed = 0; } Dust(); }
            }
            squashSpeed += (-squash * 260 - squashSpeed * 13) * dt;
            squash += squashSpeed * dt;
            turn += turnSpeed * dt;
            if (Math.Abs(turn) >= 360) { turn = 0; turnSpeed = 0; }
            props += ((progress >= 0 ? 1 : 0) - props) * Math.Min(1, dt * 6);

            // Import: Cosmo hüpft nach vorbeifliegenden Fotos und feiert Zwischenziele
            foreach (Photo photo in photos)
                if (!photo.Noticed && Math.Abs(PhotoPosition(photo).X - x) < 45)
                {
                    photo.Noticed = true;
                    if (!calm && random.Next(3) == 0) Jump(190 + random.Next(90));
                }
            photos.RemoveAll(delegate(Photo p) { return now - p.Start > 1.25; });
            int milestone = progress < 0 ? 0 : (int)(progress * 4);
            if (milestone > lastMilestone && milestone < 4)
            {
                lastMilestone = milestone;
                Jump(280); Sparkle("✦", 9, "#F6C343");
                Do(new Act("happy", "nod", 1.4, null));
            }
            if (act != null && act.Motion == "sleep" && random.NextDouble() < dt * 0.9)
                particles.Add(new Particle { X = x + 26, Y = Floor - 92, Vx = 9, Vy = -17, Life = 2.4, Size = 12 + random.Next(6), Glyph = "z", Brush = inkBrush });

            foreach (Particle p in particles) { p.Age += dt; p.Vy += p.Gravity * dt; p.X += p.Vx * dt; p.Y += p.Vy * dt; p.Angle += p.Spin * dt; }
            particles.RemoveAll(delegate(Particle p) { return p.Age > p.Life || p.Y > ActualHeight + 10; });

            // Pose wählen; beim Laufen wechseln sich Schritt und Stand ab
            string pose = walking ? ((int)step % 2 == 0 ? "move" : "attentive") : act != null ? act.Pose : scenePose;
            if (!walking && pose == "attentive")
            {
                if (now > nextBlink) { blinkUntil = now + 0.13; nextBlink = now + 2 + random.NextDouble() * 3.5; }
                if (now < blinkUntil) pose = "calm";
            }
            if (pose != shownPose)
            {
                bool quick = walking || shownPose == "move" || pose == "calm" && now < blinkUntil || shownPose == "calm" && pose == "attentive";
                previousPose = quick ? null : shownPose;
                shownPose = pose; poseSince = now;
                if (!quick) squashSpeed -= 1.1;
            }
            string text = act != null && act.Text != null ? act.Text : sceneText;
            if (text != bubbleText) { if (bubbleText.Length == 0 || text.Length == 0 || Math.Abs(text.Length - bubbleText.Length) > 6) bubbleSince = now; bubbleText = text; }
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (TextOnly)
            {
                body = Rect.Empty;
                if (w < 50 || bubbleText.Length == 0) return;
                FormattedText line = Text(bubbleText.Replace('\n', ' '), 13, inkBrush);
                line.MaxTextWidth = w;
                line.MaxLineCount = 2;
                line.Trimming = TextTrimming.CharacterEllipsis;
                dc.DrawText(line, new Point(0, Math.Max(0, (h - line.Height) / 2)));
                return;
            }
            if (w < 50 || h < 50) return;
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), 10, 10));
            dc.DrawRectangle(sky, null, new Rect(0, 0, w, h));
            DrawSky(dc, w, h);
            dc.DrawLine(floorPen, new Point(0, Floor + 1), new Point(w, Floor + 1));
            if (props > 0.01) DrawProps(dc, w);
            DrawCosmo(dc);
            foreach (Photo photo in photos) DrawPhoto(dc, photo);
            foreach (Particle p in particles) DrawParticle(dc, p);
            if (bubbleText.Length > 0) DrawBubble(dc, w);
            dc.Pop();
        }

        void DrawSky(DrawingContext dc, double w, double h)
        {
            double time = calm ? 0 : now;
            if (dark)
                for (int i = 0; i < 34; i++)
                {
                    // Feste Sternpositionen, die leicht funkeln
                    double sx = (i * 197.3 + 40) % w, sy = (i * 61.7 + 12) % (h - 45);
                    dc.PushOpacity(0.25 + 0.45 * (0.5 + 0.5 * Math.Sin(time * (0.6 + i % 5 * 0.25) + i)));
                    dc.DrawEllipse(starBrush, null, new Point(sx, sy), i % 6 == 0 ? 1.7 : 1, i % 6 == 0 ? 1.7 : 1);
                    dc.Pop();
                }
            else
                for (int i = 0; i < 4; i++)
                {
                    double cx = (i * 310 + time * (5 + i * 1.5)) % (w + 160) - 80, cy = 22 + i * 37 % 50;
                    dc.PushOpacity(0.55);
                    dc.DrawEllipse(starBrush, null, new Point(cx, cy), 26, 8);
                    dc.DrawEllipse(starBrush, null, new Point(cx - 9, cy - 6), 12, 9);
                    dc.DrawEllipse(starBrush, null, new Point(cx + 9, cy - 4), 10, 7);
                    dc.Pop();
                }
        }

        void DrawCosmo(DrawingContext dc)
        {
            Sprite sprite;
            if (!sprites.TryGetValue(shownPose, out sprite) && !sprites.TryGetValue("wave", out sprite)) return;
            string motion = act != null ? act.Motion : sceneMotion;
            bool walking = Math.Abs(speed) > 14;
            double t = now, angle = 0, stretch = squash * 0.35, lift = height;
            if (calm) { }
            else if (walking) { angle = facing * Math.Min(7, Math.Abs(speed) / 40); lift += Math.Abs(Math.Sin(step * Math.PI)) * 5; }
            else if (motion == "wave") angle = Math.Sin(t * 5.2) * 3;
            else if (motion == "tilt") angle = Math.Sin(t * 1.7) * 3;
            else if (motion == "nod") { stretch += Math.Sin(t * 5) * 0.018; angle = Math.Sin(t * 2.5) * 1.2; }
            else if (motion == "party") { lift += Math.Abs(Math.Sin(t * 5.2)) * 17; angle = Math.Sin(t * 5.2) * 5; }
            else if (motion == "sleep") { stretch += Math.Sin(t * 1.3) * 0.03; angle = 4; }
            else stretch += Math.Sin(t * 2.1) * 0.014;

            double shadow = Math.Max(14, 33 - lift * 0.25);
            dc.PushOpacity(dark ? 0.45 : 0.22);
            dc.DrawEllipse(Brushes.Black, null, new Point(x, Floor + 1), shadow, 4.5);
            dc.Pop();

            dc.PushTransform(new TranslateTransform(x, Floor + 1 - lift));
            dc.PushTransform(new RotateTransform(angle));
            if (turn != 0) dc.PushTransform(new RotateTransform(turn * facing, 0, -Tall / 2));
            // Die Bilder schauen nach links, beim Laufen nach rechts werden sie gespiegelt.
            double flip = walking && facing > 0 ? -1 : 1;
            dc.PushTransform(new ScaleTransform(flip * (1 - stretch * 0.7), 1 + stretch));
            Sprite old;
            double fade = Math.Min(1, (now - poseSince) / 0.14);
            if (fade < 1 && previousPose != null && sprites.TryGetValue(previousPose, out old))
            {
                dc.PushOpacity(1 - fade);
                dc.DrawImage(old.Image, new Rect(old.Left, -old.Height, old.Width, old.Height));
                dc.Pop();
                dc.PushOpacity(Math.Min(1, fade * 1.6));
            }
            else dc.PushOpacity(1);
            dc.DrawImage(sprite.Image, new Rect(sprite.Left, -sprite.Height, sprite.Width, sprite.Height));
            dc.Pop(); dc.Pop();
            if (turn != 0) dc.Pop();
            dc.Pop(); dc.Pop();
            body = new Rect(x - 38, Floor - lift - Tall, 76, Tall);
        }

        void DrawProps(DrawingContext dc, double w)
        {
            // Gerät und Ordner fahren zu Beginn des Imports von unten herein.
            dc.PushTransform(new TranslateTransform(0, (1 - props) * 90));
            double f = Floor, buzz = photos.Count > 0 && !calm ? Math.Sin(now * 38) * 0.6 : 0;
            dc.DrawRoundedRectangle(Solid("#2F3E5C"), null, new Rect(38 + buzz, f - 70, 38, 70), 7, 7);
            dc.DrawRoundedRectangle(Solid("#96C4F0"), null, new Rect(42 + buzz, f - 64, 30, 54), 3, 3);
            dc.DrawRoundedRectangle(Brushes.White, null, new Rect(51 + buzz, f - 6, 12, 2), 1, 1);
            double left = w - 88, gulp = 0;
            foreach (Photo photo in photos) { double age = now - photo.Start; if (age > 1.05) gulp = Math.Sin((age - 1.05) / 0.2 * Math.PI) * 5; }
            dc.DrawRoundedRectangle(Solid("#D9A02E"), null, new Rect(left, f - 52, 27, 16), 4, 4);
            dc.DrawRoundedRectangle(Solid("#D9A02E"), null, new Rect(left, f - 45, 60, 45), 4, 4);
            dc.DrawRoundedRectangle(Solid("#FACC54"), null, new Rect(left - gulp / 2, f - 34 - gulp, 60 + gulp, 34 + gulp), 4, 4);
            dc.Pop();
        }

        Point PhotoPosition(Photo photo)
        {
            double t = Math.Min(1, (now - photo.Start) / 1.15), eased = t * t * (3 - 2 * t);
            return new Point(57 + (ActualWidth - 115) * eased, Floor - 52 - Math.Sin(t * Math.PI) * (ActualHeight - 100) * photo.Arc);
        }

        void DrawPhoto(DrawingContext dc, Photo photo)
        {
            double t = Math.Min(1, (now - photo.Start) / 1.15);
            Point p = PhotoPosition(photo);
            double scale = Math.Min(1, Math.Min(t / 0.12, (1 - t) / 0.12 * 0.8 + 0.2));
            dc.PushTransform(new TranslateTransform(p.X, p.Y));
            dc.PushTransform(new RotateTransform(photo.Spin * (1 - 2 * t)));
            dc.PushTransform(new ScaleTransform(scale, scale));
            dc.DrawRoundedRectangle(Brushes.White, bubblePen, new Rect(-20, -22, 40, 46), 2, 2);
            if (photo.Picture != null)
            {
                ImageBrush brush = new ImageBrush(photo.Picture) { Stretch = Stretch.UniformToFill };
                dc.DrawRectangle(brush, null, new Rect(-17, -19, 34, 33));
            }
            else dc.DrawRectangle(Solid("#96C4F0"), null, new Rect(-17, -19, 34, 33));
            dc.Pop(); dc.Pop(); dc.Pop();
        }

        void DrawParticle(DrawingContext dc, Particle p)
        {
            dc.PushOpacity(Math.Min(1, (p.Life - p.Age) / (p.Life * 0.4)));
            if (p.Glyph != null) dc.DrawText(Text(p.Glyph, p.Size, p.Brush), new Point(p.X, p.Y));
            else if (p.Spin != 0)
            {
                dc.PushTransform(new TranslateTransform(p.X, p.Y));
                dc.PushTransform(new RotateTransform(p.Angle));
                // Konfetti dreht sich auch um die eigene Achse
                double wide = p.Size * Math.Abs(Math.Cos(p.Age * 5 + p.Spin));
                dc.DrawRectangle(p.Brush, null, new Rect(-wide / 2, -2.5, wide + 0.5, 5));
                dc.Pop(); dc.Pop();
            }
            else dc.DrawEllipse(p.Brush, null, new Point(p.X, p.Y), p.Size, p.Size * 0.8);
            dc.Pop();
        }

        static FormattedText Text(string text, double size, Brush brush)
        {
            #pragma warning disable 618
            return new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, size, brush);
            #pragma warning restore 618
        }

        void DrawBubble(DrawingContext dc, double w)
        {
            FormattedText text = Text(bubbleText, 13.5, inkBrush);
            text.MaxTextWidth = 290;
            double width = text.WidthIncludingTrailingWhitespace + 28, tall = text.Height + 18;
            bool right = x + 54 + width < w - 12 - props * 90;
            double goal = right ? 54 : -54 - width;
            // Weich die Seite wechseln
            bubbleX = double.IsNaN(bubbleX) ? goal : bubbleX + (goal - bubbleX) * 0.22;
            double left = x + bubbleX, top = Math.Max(8, Floor - 104);
            double age = Math.Min(1, (now - bubbleSince) / 0.22), pop = calm ? 1 : 1 + Math.Sin(age * Math.PI) * 0.05 - (1 - age) * 0.25;
            double edge = right ? left : left + width, middle = top + Math.Min(26, tall / 2), way = right ? -1 : 1;
            dc.PushOpacity(age);
            dc.PushTransform(new ScaleTransform(pop, pop, edge, middle));
            StreamGeometry tail = new StreamGeometry();
            using (StreamGeometryContext g = tail.Open())
            {
                g.BeginFigure(new Point(edge - way * 2, middle - 7), true, false);
                g.LineTo(new Point(edge + way * 9, middle + 2), true, true);
                g.LineTo(new Point(edge - way * 2, middle + 7), true, true);
            }
            dc.DrawRoundedRectangle(bubbleBrush, bubblePen, new Rect(left, top, width, tall), 11, 11);
            dc.DrawGeometry(bubbleBrush, bubblePen, tail);
            dc.DrawRectangle(bubbleBrush, null, new Rect(right ? edge + 1 : edge - 4, middle - 8, 3, 16));
            dc.DrawText(text, new Point(left + 14, top + 8));
            dc.Pop(); dc.Pop();
        }
    }
}
