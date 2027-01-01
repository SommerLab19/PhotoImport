// Suche und Import ohne GUI (C# 5, ohne Zusatzpakete).
// Vom Handy wird nur gelesen, dort wird nie etwas geändert oder gelöscht.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using Microsoft.Win32;

namespace PhotoImport
{
    // Alle Texte stehen zweisprachig direkt an ihrer Stelle: T("deutsch", "englisch"), in der XAML-Datei "deutsch|englisch".
    public static class Texts
    {
        public static bool English = IsWindowsEnglish;

        // Ohne eigene Wahl gilt die Sprache von Windows: Deutsch, sonst Englisch.
        static bool IsWindowsEnglish { get { return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "de"; } }
        public static void Use(string language) { English = language.Length == 0 ? IsWindowsEnglish : language == "en"; }

        public static string T(string german, string english) { return English ? english : german; }

        // Wählt in der XAML-Datei jeweils eine der beiden Fassungen aus.
        public static string TranslateXaml(string xaml) { return Regex.Replace(xaml, "\"([^\"|]*)\\|([^\"|]*)\"", English ? "\"$2\"" : "\"$1\""); }

        // Datumsangaben auf Englisch in der Schreibweise des Landes, das in Windows eingestellt ist.
        public static CultureInfo Culture
        {
            get
            {
                string name = !English ? "de-DE" : CultureInfo.CurrentCulture.TwoLetterISOLanguageName == "en" ? CultureInfo.CurrentCulture.Name : "en-GB";
                return CultureInfo.GetCultureInfo(name);
            }
        }
        static bool MonthFirst { get { return Culture.Name == "en-US"; } }
        public static string DayAndMonth(DateTime date) { return date.ToString(!English ? "d. MMMM" : MonthFirst ? "MMMM d" : "d MMMM", Culture); }
        public static string LongDate(DateTime date) { return DayAndMonth(date) + (MonthFirst ? ", " : " ") + date.Year; }
        // Auf Englisch mit Monatsnamen, 01/12 liest sich je nach Land anders.
        public static string ShortDate(DateTime date) { return date.ToString(!English ? "dd.MM.yyyy" : MonthFirst ? "MMM d, yyyy" : "d MMM yyyy", Culture); }
        public static string FullDate(DateTime date) { return date.ToString("dddd", Culture) + ", " + LongDate(date); }
    }

    public static class Formats
    {
        static readonly HashSet<string> photos = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".heic", ".heif", ".jpg", ".jpeg", ".png", ".dng", ".gif", ".webp", ".avif", ".tif", ".tiff" };
        static readonly HashSet<string> videos = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".mov", ".mp4", ".m4v", ".3gp" };

        public static bool IsPhoto(string name) { return photos.Contains(Path.GetExtension(name)); }
        public static bool IsVideo(string name) { return videos.Contains(Path.GetExtension(name)); }
    }

    // ---------- Aufnahmedatum aus der Datei lesen ----------

    public static class CaptureDate
    {
        const int HeadSize = 256 * 1024;
        static readonly Encoding latin1 = Encoding.GetEncoding(28591);
        static readonly string[] tiffHeaders = { "II*\0", "MM\0*" };

        // Aufnahmedatum aus den Metadaten, null wenn keins vorhanden ist.
        public static DateTime? Read(string path) { return Read(path, Path.GetFileName(path)); }

        // name: Name auf dem Handy, falls die Datei gerade anders heißt
        public static DateTime? Read(string path, string name)
        {
            try
            {
                if (Formats.IsVideo(path)) return FromVideo(path);
                // Zuerst nur den Dateianfang lesen, dort steht das Datum fast immer.
                DateTime? date = FromPhoto(name, ReadHead(path));
                return date == null && new FileInfo(path).Length > HeadSize ? FromPhoto(name, File.ReadAllBytes(path)) : date;
            }
            catch (Exception) { return null; }
        }

        // Android-Dateien tragen das Datum meist im Namen: IMG_20261205_183010.jpg, 20261205_183010.mp4, IMG-20261205-WA0001.jpg
        public static DateTime? FromName(string name)
        {
            Match match = Regex.Match(name, @"(?<!\d)((?:19|20)\d{6})(?:[_-]?(\d{6}))?(?=\D|\d{3}\D)");
            if (!match.Success) return null;
            string day = match.Groups[1].Value;
            DateTime? date = match.Groups[2].Success ? Parse(day + match.Groups[2].Value, "yyyyMMddHHmmss") : null;
            return date ?? Parse(day + "000000", "yyyyMMddHHmmss");
        }

        internal static DateTime? Parse(string text, string format)
        {
            DateTime date;
            return DateTime.TryParseExact(text, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out date) ? date : (DateTime?)null;
        }

        static byte[] ReadHead(string path)
        {
            using (FileStream file = File.OpenRead(path))
            {
                byte[] bytes = new byte[(int)Math.Min(HeadSize, file.Length)];
                ReadFully(file, bytes);
                return bytes;
            }
        }

        static bool ReadFully(Stream stream, byte[] bytes)
        {
            int done = 0;
            for (int count; done < bytes.Length && (count = stream.Read(bytes, done, bytes.Length - done)) > 0; ) done += count;
            return done == bytes.Length;
        }

        static DateTime? FromPhoto(string name, byte[] bytes)
        {
            if (bytes.Length < 16) return null;
            string text = latin1.GetString(bytes);
            foreach (string header in tiffHeaders)
                if (text.StartsWith(header, StringComparison.Ordinal)) return FromTiff(bytes, 0, name);       // DNG und TIFF

            foreach (string prefix in new[] { "Exif\0\0", "eXIf" })         // JPG und HEIC, PNG
                foreach (string header in tiffHeaders)
                {
                    DateTime? date = FromTiffAt(bytes, text.IndexOf(prefix + header, StringComparison.Ordinal), prefix.Length, name);
                    if (date != null) return date;
                }

            // Manche Android-Handys lassen in HEIC, AVIF und WebP die Kennung "Exif" weg.
            string extension = Path.GetExtension(name).ToLowerInvariant();
            if (extension == ".heic" || extension == ".heif" || extension == ".avif" || extension == ".webp")
                foreach (string header in new[] { "II*\0\u0008\0\0\0", "MM\0*\0\0\0\u0008" })
                {
                    DateTime? date = FromTiffAt(bytes, text.IndexOf(header, StringComparison.Ordinal), 0, name);
                    if (date != null) return date;
                }
            return null;
        }

        static DateTime? FromTiffAt(byte[] bytes, int at, int skip, string name) { return at < 0 ? null : FromTiff(bytes, at + skip, name); }

        // Liest das Aufnahmedatum aus einem EXIF/TIFF-Block, der bei start beginnt.
        static DateTime? FromTiff(byte[] bytes, int start, string name)
        {
            const int exifFolder = 0x8769, taken = 0x9003, digitized = 0x9004, changed = 0x0132;
            bool little = bytes[start] == 'I';
            Dictionary<int, long> main = ReadFolder(bytes, start, Number(bytes, start + 4, 4, little), little);
            long at;
            if (main.TryGetValue(exifFolder, out at))
            {
                Dictionary<int, long> exif = ReadFolder(bytes, start, at, little);
                DateTime? date = exif.TryGetValue(taken, out at) ? TextDate(bytes, start + at) : null;
                DateTime? second = exif.TryGetValue(digitized, out at) ? TextDate(bytes, start + at) : null;
                // Google Fotos schreibt in bearbeitete Kopien die Weltzeit als Aufnahmezeit. Die Ortszeit steht dann nur noch
                // im zweiten Feld. Es gilt nur, wenn der Dateiname es bestätigt.
                if (date != null && second != null && !Close(date, second) && Close(FromName(name), second)) return second;
                if (date != null || second != null) return date ?? second;
            }
            return main.TryGetValue(changed, out at) ? TextDate(bytes, start + at) : null;
        }

        static bool Close(DateTime? a, DateTime? b) { return a != null && b != null && Math.Abs((a.Value - b.Value).TotalSeconds) <= 60; }

        // Verzeichnis eines TIFF-Blocks: Feldnummer und Wert
        static Dictionary<int, long> ReadFolder(byte[] bytes, int start, long offset, bool little)
        {
            Dictionary<int, long> tags = new Dictionary<int, long>();
            long at = start + offset;
            if (offset <= 0 || at + 2 > bytes.Length) return tags;
            long count = Number(bytes, at, 2, little);
            for (long entry = at + 2; count-- > 0 && entry + 12 <= bytes.Length; entry += 12)
                tags[(int)Number(bytes, entry, 2, little)] = Number(bytes, entry + 8, 4, little);
            return tags;
        }

        // Fehlende Bytes am Ende zählen als 0.
        static long Number(byte[] bytes, long at, int size, bool little)
        {
            long value = 0;
            for (int i = 0; i < size; i++)
            {
                long place = at + (little ? size - 1 - i : i);
                value = value << 8 | (place < bytes.Length ? bytes[place] : (byte)0);
            }
            return value;
        }

        static DateTime? TextDate(byte[] bytes, long at)
        {
            return at + 19 > bytes.Length ? null : Parse(latin1.GetString(bytes, (int)at, 19), "yyyy:MM:dd HH:mm:ss");
        }

        // Sucht den moov-Block (MOV/MP4), ohne das ganze Video in den Speicher zu laden.
        static DateTime? FromVideo(string path)
        {
            using (FileStream file = File.OpenRead(path))
            {
                byte[] head = new byte[16];
                while (file.Position + 8 <= file.Length)
                {
                    long start = file.Position;
                    int read = file.Read(head, 0, 16);
                    long size = Number(head, 0, 4, false);
                    if (size == 1 && read == 16) size = Number(head, 8, 8, false);
                    else if (size == 0) size = file.Length - start;
                    if (size < 8 || size > file.Length - start) return null;
                    if (latin1.GetString(head, 4, 4) != "moov") { file.Position = start + size; continue; }

                    if (size > 200L * 1024 * 1024) return null;
                    byte[] moov = new byte[size];
                    file.Position = start;
                    return ReadFully(file, moov) ? FromMoov(moov) : null;
                }
            }
            return null;
        }

        static DateTime? FromMoov(byte[] moov)
        {
            string text = latin1.GetString(moov);
            // Apple speichert die Ortszeit der Aufnahme als Text, z. B. 2026-12-01T14:03:22+0100
            if (text.Contains("com.apple.quicktime.creationdate"))
            {
                Match match = Regex.Match(text, @"(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d)[+-]\d\d:?\d\d", RegexOptions.IgnoreCase);
                if (match.Success) return Parse(match.Groups[1].Value.ToUpperInvariant(), "yyyy-MM-dd'T'HH:mm:ss");
            }
            int at = text.IndexOf("mvhd", StringComparison.Ordinal);
            if (at < 0) return null;
            long seconds = Number(moov, at + 8, moov[at + 4] == 1 ? 8 : 4, false);
            if (seconds <= 0) return null;
            DateTime date = new DateTime(1904, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(seconds).ToLocalTime();
            return date.Year >= 1990 ? date : (DateTime?)null;
        }
    }

    // ---------- Angeschlossene Geräte ----------

    public class PhoneDevice
    {
        public string Name, Path;
        public bool? IsApple;       // null beim Testordner

        // Alle per USB angeschlossenen Handys und Kameras, Apple-Geräte zuerst.
        public static List<PhoneDevice> All()
        {
            List<PhoneDevice> devices = new List<PhoneDevice>();
            foreach (string path in DeviceList.Portable())
                devices.Add(new PhoneDevice { Name = NameOf(path), Path = path, IsApple = path.IndexOf("vid_05ac", StringComparison.OrdinalIgnoreCase) >= 0 });
            return devices.OrderByDescending(d => d.IsApple).ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        static string NameOf(string path)
        {
            string key = string.Join("\\", path.Substring(4).Split('#').Take(3));
            try
            {
                using (RegistryKey info = Registry.LocalMachine.OpenSubKey("SYSTEM\\CurrentControlSet\\Enum\\" + key))
                    if (info != null)
                    {
                        string name = info.GetValue("FriendlyName") as string, description = info.GetValue("DeviceDesc") as string;
                        if (!string.IsNullOrEmpty(name)) return name;
                        if (!string.IsNullOrEmpty(description)) return description.Substring(description.LastIndexOf(';') + 1);
                    }
            }
            catch (Exception) { }       // Gerät wird gerade abgesteckt
            return Texts.T("Gerät", "Device");
        }

        // Ein gesperrtes iPhone ist zwar angeschlossen, zeigt aber keine Ordner.
        public static bool IsReady(string path)
        {
            try
            {
                using (MediaSource source = MediaSource.Open(path))
                    foreach (string id in source.GetChildren(source.Root))
                        if (!source.GetItem(id).IsFolder || source.GetChildren(id).Length > 0) return true;
            }
            catch (Exception) { }
            return false;
        }
    }

    // ---------- Suche und Import ----------

    public class MediaEntry
    {
        public int Id;
        public MediaSource Source;
        public string SourceId, Name, Key, Kind, Group;      // Kind: Foto, Video, Live-Video (unabhängig von der Sprache)
        public long Size;
        public DateTime? Date, First;                       // spätestes und frühestes Datum der Quelle
        public bool Edited;
        public bool OtherThere;                             // die andere Fassung (Original oder Bearbeitung) liegt schon im Zielordner
    }

    // Was von bearbeiteten Fotos und Videos mitkommt: beide Fassungen, nur die bearbeitete oder nur das Original
    public enum Edits { Both, EditedOnly, OriginalOnly }

    public class Search
    {
        public string SourcePath, TargetFolder;
        public DateTime StartDate;
        public DateTime? EndDate;           // letzter Tag, null = offen
        public bool IncludeVideos = true, IncludeLiveVideos;
        public Edits Edits;
    }

    // Gemeinsamer Zustand zwischen Hintergrund-Thread und Fenster. Die Zähler schreibt nur der Hintergrund-Thread.
    public class ImportState : CopyProgress
    {
        public volatile bool Cancel, Done;
        public volatile bool NothingVisible;        // gar keine Fotos zu sehen, das Gerät ist wohl gesperrt
        public volatile string Status = "", Error;
        public long BytesTotal;
        public int Found, Total, Position, Imported, AlreadyThere, TooOld, TooNew, SkippedFolders, Failed, LiveSkipped, OriginalsSkipped, EditsSkipped, Unreadable;
        public int EditThere, OriginalThere;        // neue Dateien, deren Bearbeitung oder Original schon im Zielordner liegt
        public readonly ConcurrentQueue<int> Handled = new ConcurrentQueue<int>();       // Ids fertiger Dateien
        public readonly ConcurrentQueue<string> Messages = new ConcurrentQueue<string>();
    }

    // Protokoll im Zielordner: Schlüssel, Aufnahmedatum, Zieldatei (leer = war zu alt oder zu neu)
    public class ImportLog
    {
        class Line { public DateTime Date; public string Target; }

        const string FileName = "PhotoImport-Protokoll.txt";
        readonly string path;
        readonly Dictionary<string, Line> lines = new Dictionary<string, Line>(StringComparer.OrdinalIgnoreCase);

        public ImportLog(string folder)
        {
            path = Path.Combine(folder, FileName);
            if (!File.Exists(path)) return;
            foreach (string line in File.ReadAllLines(path))
            {
                string[] parts = line.Split('\t');
                DateTime? date = parts.Length == 3 ? CaptureDate.Parse(parts[1], "s") : null;
                if (date != null) lines[parts[0]] = new Line { Date = date.Value, Target = parts[2] };
            }
        }

        // Liefert false, wenn die Datei noch nicht im Protokoll steht.
        public bool TryFind(MediaEntry entry, out DateTime date, out bool imported)
        {
            Line line;
            // Protokolle der ersten Version kennen das Datum im Schlüssel noch nicht.
            bool found = lines.TryGetValue(entry.Key, out line) || lines.TryGetValue(entry.Name + "|" + entry.Size, out line);
            date = found ? line.Date : DateTime.MinValue;
            imported = found && line.Target.Length > 0;
            return found;
        }

        public void Add(string key, DateTime date, string target)
        {
            File.AppendAllText(path, key + "\t" + date.ToString("s", CultureInfo.InvariantCulture) + "\t" + target + "\r\n");
        }

        // Aufnahmedatum des neuesten Fotos, das schon in diesem Ordner gelandet ist, null wenn es keins gibt.
        public static DateTime? LastImport(string folder)
        {
            DateTime limit = DateTime.Now.AddDays(1);       // falsch gestellte Kamera-Uhren nicht beachten
            return new ImportLog(folder).lines.Values.Where(l => l.Target.Length > 0 && l.Date <= limit).Select(l => (DateTime?)l.Date).Max();
        }
    }

    // Welche Originale und Bearbeitungen liegen schon im Zielordner? Entscheidend sind die Dateien
    // selbst: Das Protokoll kennt auch gelöschte und fehlt bei Fotos, die anders hierher kamen.
    public class TargetVersions
    {
        readonly Dictionary<string, List<DateTime>> files = new Dictionary<string, List<DateTime>>();

        public TargetVersions(string folder)
        {
            try
            {
                DirectoryInfo target = new DirectoryInfo(folder);
                if (!target.Exists) return;
                Add(target);
                // Nur die eigenen Monatsordner. Fremde Unterordner könnten riesig sein.
                foreach (DirectoryInfo month in target.GetDirectories("????-??")) if (Regex.IsMatch(month.Name, @"^\d{4}-\d{2}$")) Add(month);
            }
            catch (IOException) { }                     // nur ein Hinweis, die Suche soll daran nicht scheitern
            catch (UnauthorizedAccessException) { }
        }

        void Add(DirectoryInfo folder)
        {
            foreach (FileInfo file in folder.EnumerateFiles())
            {
                bool video = Formats.IsVideo(file.Name);
                if (!video && !Formats.IsPhoto(file.Name)) continue;
                Match name = Regex.Match(Path.GetFileNameWithoutExtension(file.Name), @"^(?:(\d{4}-\d\d-\d\d_\d\d-\d\d-\d\d)_)?(.*)$", RegexOptions.Singleline);
                // IMG_1234_2: gleicher Name, aber anderes Foto. Android-Namen wie IMG_20261205_183010 bleiben ganz.
                string stem = Regex.Replace(name.Groups[2].Value, @"^(IMG_E?\d{1,6})_\d+$", "$1", RegexOptions.IgnoreCase), original = OriginalOf(stem);
                string key = Key(original ?? stem, original != null, video);
                List<DateTime> dates;
                if (!files.TryGetValue(key, out dates)) files[key] = dates = new List<DateTime>();
                dates.Add(CaptureDate.Parse(name.Groups[1].Value, "yyyy-MM-dd_HH-mm-ss") ?? file.LastWriteTime);
            }
        }

        // Name des Originals, null wenn stem keine Bearbeitung ist. iPhone: IMG_E1234 gehört zu IMG_1234,
        // Google Fotos: IMG_20261205_183010~2 zu IMG_20261205_183010. Ohne Datum im Namen kann ~2 alles Mögliche heißen.
        public static string OriginalOf(string stem)
        {
            Match name = Regex.Match(stem, @"^IMG_E(\d+)$", RegexOptions.IgnoreCase);
            if (name.Success) return "IMG_" + name.Groups[1].Value;
            name = Regex.Match(stem, @"^(.+)~\d+$");
            return name.Success && CaptureDate.FromName(stem) != null ? name.Groups[1].Value : null;
        }

        static string Key(string original, bool edited, bool video) { return original.ToUpperInvariant() + (edited ? "|E" : "|") + (video ? "|V" : "|"); }

        // Die Nummern wiederholen sich nach 9999 Fotos, deshalb muss auch der Tag ungefähr passen.
        public bool HasOther(MediaEntry entry)
        {
            string stem = Path.GetFileNameWithoutExtension(entry.Name);
            List<DateTime> dates;
            return files.TryGetValue(Key(OriginalOf(stem) ?? stem, !entry.Edited, entry.Kind != "Foto"), out dates)
                && dates.Any(d => Near(d, entry.Date) || Near(d, entry.First));
        }

        static bool Near(DateTime a, DateTime? b) { return b != null && Math.Abs((a - b.Value).TotalDays) < 1; }
    }

    public static class Importer
    {
        const long MB = 1024 * 1024;

        static string T(string german, string english) { return Texts.T(german, english); }

        // Listet rekursiv alle Fotos und Videos der Quelle auf.
        public static void ListItems(MediaSource source, string parent, string folderName, DateTime start, DateTime end, ImportState state, List<MediaEntry> result, int depth)
        {
            string[] ids = source.GetChildren(parent);
            string label = folderName.Substring(folderName.LastIndexOf('/') + 1);
            if (source.Incomplete)
                state.Messages.Enqueue(T("ACHTUNG: Der Ordner " + (label.Length > 0 ? label : "des Geräts") + " ließ sich nicht vollständig lesen, es können Fotos fehlen. Bitte Gerät neu anstecken und noch einmal suchen.",
                    "WARNING: The folder " + (label.Length > 0 ? label : "of the device") + " could not be read completely, photos may be missing. Please reconnect the device and search again."));
            // Android zeigt den ganzen Speicher samt App-Daten. Dort nur die Ordner für Fotos und Videos öffnen.
            bool android = false;
            Dictionary<string, SourceItem> known = new Dictionary<string, SourceItem>();
            if (depth <= 1)
                foreach (string id in ids)
                {
                    if (state.Cancel) return;
                    SourceItem item = known[id] = source.GetItem(id);
                    if (item.IsFolder && Same(item.Name, "Android")) android = true;
                }

            int number = 0;
            foreach (string id in ids)
            {
                if (state.Cancel) return;
                number++;
                SourceItem item;
                if (!known.TryGetValue(id, out item)) item = source.GetItem(id);
                // Auf Android sind Zeichen erlaubt, die Windows in Dateinamen ablehnt.
                string name = Regex.Replace(item.Name ?? "", "[\\\\/:*?\"<>|\\x00-\\x1f]", "_");
                if (name.StartsWith(".", StringComparison.Ordinal)) continue;       // versteckt: Papierkorb, Vorschaubilder, halbfertige Aufnahmen

                if (item.IsFolder)
                {
                    if (android && !Same(name, "DCIM") && !Same(name, "Pictures") && !Same(name, "Movies")) continue;
                    if (IsOutside(name, start, end)) state.SkippedFolders++;
                    else ListItems(source, id, folderName + "/" + name, start, end, state, result, depth + 1);
                    continue;
                }
                state.Status = T("Durchsuche ", "Searching ") + label + ": " + number + T(" von ", " of ") + ids.Length;
                // Einzelne iPhone-Dateien haben keinen Namen und lassen sich nicht lesen.
                if (name.Length == 0) { state.Unreadable++; continue; }
                bool isVideo = Formats.IsVideo(name);
                if (!isVideo && !Formats.IsPhoto(name)) continue;

                string stem = Path.GetFileNameWithoutExtension(name);
                // Android meldet nur das Änderungsdatum. Bei später bearbeiteten Fotos steht der Aufnahmetag im Namen.
                DateTime? named = CaptureDate.FromName(name);
                if (item.Date == null) item.Date = item.First = named;
                else if (named < item.First) item.First = named;
                string original = TargetVersions.OriginalOf(stem);
                result.Add(new MediaEntry
                {
                    Id = ++state.Found, Source = source, SourceId = id, Name = name, Size = item.Size, Date = item.Date, First = item.First,
                    Key = name + "|" + item.Size + "|" + (item.Date == null ? "" : item.Date.Value.ToUniversalTime().ToString("s", CultureInfo.InvariantCulture)),
                    Kind = isVideo ? "Video" : "Foto", Edited = original != null,
                    Group = folderName + "/" + (original ?? stem)
                });
            }
        }

        static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        // iPhone-Ordner heißen nach Monat (202612_a). Das iPhone braucht je Datei etwa 50 ms,
        // deshalb Monate außerhalb des Zeitraums gar nicht erst öffnen (ein Tag Reserve).
        static bool IsOutside(string folder, DateTime start, DateTime end)
        {
            Match match = Regex.Match(folder, @"^(\d{4}(0[1-9]|1[0-2]))_[a-z_]$", RegexOptions.IgnoreCase);
            if (!match.Success) return false;
            string month = match.Groups[1].Value;
            return start > DateTime.MinValue.AddDays(1) && string.CompareOrdinal(month, start.AddDays(-1).ToString("yyyyMM", CultureInfo.InvariantCulture)) < 0
                || end < DateTime.MaxValue.AddDays(-2) && string.CompareOrdinal(month, end.AddDays(1).ToString("yyyyMM", CultureInfo.InvariantCulture)) > 0;
        }

        // Erkennt Live-Photo-Videos und wendet die Häkchen für Videos und Bearbeitungen an.
        // all: alles auf dem Gerät. Ein Original außerhalb des Zeitraums zählt mit, seine spätere Bearbeitung soll nicht an seiner Stelle kommen.
        static List<MediaEntry> Select(List<MediaEntry> entries, List<MediaEntry> all, Search search, ImportState state)
        {
            HashSet<string> originals = new HashSet<string>(all.Where(e => !e.Edited).Select(e => e.Group + "|" + e.Kind), StringComparer.OrdinalIgnoreCase);
            ILookup<string, MediaEntry> photos = entries.Where(e => e.Kind == "Foto").ToLookup(e => e.Group, StringComparer.OrdinalIgnoreCase);
            HashSet<string> edited = new HashSet<string>(entries.Where(e => e.Edited).Select(e => e.Group + "|" + e.Kind), StringComparer.OrdinalIgnoreCase);
            List<MediaEntry> result = new List<MediaEntry>();
            foreach (MediaEntry entry in entries)
            {
                bool hasOther = (entry.Edited ? originals : edited).Contains(entry.Group + "|" + entry.Kind);
                if (entry.Kind == "Video")
                {
                    // Live Photo: Foto und Video mit gleicher Nummer, praktisch gleichzeitig aufgenommen.
                    DateTime? date = entry.Date;
                    if (photos[entry.Group].Any(p => p.Date != null && date != null && Math.Abs((p.Date.Value - date.Value).TotalSeconds) <= 10)) entry.Kind = "Live-Video";
                    if (entry.Kind == "Live-Video" && !search.IncludeLiveVideos) { state.LiveSkipped++; continue; }
                    if (entry.Kind == "Video" && !search.IncludeVideos) continue;
                }
                if (search.Edits == Edits.EditedOnly && !entry.Edited && hasOther) { state.OriginalsSkipped++; continue; }
                if (search.Edits == Edits.OriginalOnly && entry.Edited && hasOther) { state.EditsSkipped++; continue; }
                result.Add(entry);
            }
            return result;
        }

        static DateTime DayAfter(DateTime? endDate) { return endDate == null ? DateTime.MaxValue : endDate.Value.Date.AddDays(1); }

        // Sucht alles, was importiert werden soll, und liefert es chronologisch. Ist die Liste nicht leer,
        // bleibt die Verbindung zum Gerät für den Import offen (Source).
        // exact: Dateien vor dem Startdatum sofort aussortieren (für die Vorschau).
        public static List<MediaEntry> Find(Search search, bool exact, ImportState state)
        {
            DateTime start = search.StartDate.Date, after = DayAfter(search.EndDate);
            List<MediaEntry> todo = new List<MediaEntry>();
            state.Status = T("Suche Dateien ...", "Searching files ...");
            MediaSource source;
            try { source = MediaSource.Open(search.SourcePath); }
            catch (Exception) { throw new IOException(T("Das Gerät wurde nicht gefunden. Ist es angeschlossen und entsperrt?", "The device was not found. Is it connected and unlocked?")); }
            try
            {
                ImportLog log = new ImportLog(search.TargetFolder);
                List<MediaEntry> all = new List<MediaEntry>(), recent = new List<MediaEntry>();
                ListItems(source, source.Root, "", start, after, state, all, 0);
                if (state.Cancel) return todo;
                if (all.Count == 0 && state.SkippedFolders == 0)
                {
                    state.NothingVisible = true;
                    throw new IOException(T("Keine Fotos gefunden. Handy entsperren und erneut versuchen. iPhone: \"Vertrauen\" antippen, Android: USB auf \"Dateiübertragung\" stellen.",
                        "No photos found. Unlock the phone and try again. iPhone: tap \"Trust\", Android: set USB to \"File transfer\"."));
                }

                // Ein Tag Reserve wegen Zeitzonen; genau geprüft wird nach dem Kopieren.
                DateTime limit = exact ? start : start.AddDays(-1);
                // Fürs Ende zählt das früheste Datum: Eine spätere Bearbeitung macht ein Foto nicht neuer.
                DateTime upperLimit = exact || after == DateTime.MaxValue ? after : after.AddDays(1);
                HashSet<MediaEntry> there = new HashSet<MediaEntry>();
                foreach (MediaEntry entry in all)
                {
                    DateTime date;
                    bool imported, known = log.TryFind(entry, out date, out imported);
                    if (imported) there.Add(entry);
                    else if (known ? date < start : entry.Date < limit) { state.TooOld++; continue; }
                    else if (known ? date >= after : entry.First >= upperLimit) { state.TooNew++; continue; }
                    recent.Add(entry);
                }
                foreach (MediaEntry entry in Select(recent, all, search, state))
                    if (there.Contains(entry)) state.AlreadyThere++; else todo.Add(entry);
                // Wer beide Fassungen will, braucht den Hinweis nicht.
                if (search.Edits != Edits.Both && todo.Count > 0)
                {
                    TargetVersions versions = new TargetVersions(search.TargetFolder);
                    foreach (MediaEntry entry in todo.Where(versions.HasOther))
                    {
                        entry.OtherThere = true;
                        if (entry.Edited) state.OriginalThere++; else state.EditThere++;
                    }
                }
                return todo = todo.OrderBy(e => e.Date).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            }
            catch { todo.Clear(); throw; }
            finally { if (todo.Count == 0) source.Dispose(); }
        }

        // Kopiert die gefundenen Dateien. start = MinValue: alles übernehmen (Einzelauswahl).
        public static void Import(IList<MediaEntry> entries, string targetFolder, DateTime start, DateTime? endDate, bool monthFolders, ImportState state)
        {
            start = start.Date;
            DateTime after = DayAfter(endDate);
            targetFolder = Directory.CreateDirectory(targetFolder).FullName;
            ImportLog log = new ImportLog(targetFolder);
            state.BytesTotal = entries.Sum(e => e.Size);
            state.Total = entries.Count;

            long? free = null;
            try { free = new DriveInfo(Path.GetPathRoot(targetFolder)).AvailableFreeSpace; } catch (Exception) { }      // Netzwerkordner: unbekannt
            if (state.BytesTotal > free)
            {
                long needed = (state.BytesTotal + MB - 1) / MB;
                throw new IOException(T("Zu wenig Platz im Ziel: Gebraucht werden " + needed + " MB, frei sind " + free / MB + " MB.", "Not enough space in the destination: " + needed + " MB needed, " + free / MB + " MB free."));
            }

            // Zwischenordner im Ziel: gleiches Laufwerk, dadurch ist das Verschieben sofort fertig.
            string staging = Path.Combine(targetFolder, ".photoimport-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            int failuresInRow = 0;
            try
            {
                foreach (MediaEntry entry in entries)
                {
                    if (state.Cancel) break;
                    state.Status = T("Kopiere ", "Copying ") + (state.Position + 1) + T(" von ", " of ") + state.Total + ": " + entry.Name;
                    try
                    {
                        ImportOne(entry, staging, targetFolder, start, after, monthFolders, log, state);
                        failuresInRow = 0;
                    }
                    catch (Exception error)
                    {
                        state.Failed++;
                        state.Messages.Enqueue(T("FEHLER ", "ERROR ") + entry.Name + ": " + error.GetBaseException().Message);
                        if (++failuresInRow >= 3)
                            throw new IOException(T("Drei Fehler hintereinander, Import abgebrochen. Bitte das USB-Kabel kurz abziehen, wieder anstecken und erneut versuchen.",
                                "Three errors in a row, import stopped. Please unplug the USB cable, plug it back in and try again."));
                    }
                    state.Position++;
                }
            }
            finally { try { Directory.Delete(staging, true); } catch (Exception) { } }
        }

        static void ImportOne(MediaEntry entry, string staging, string targetFolder, DateTime start, DateTime after, bool monthFolders, ImportLog log, ImportState state)
        {
            FileInfo file = CopyChecked(entry, staging, state);
            DateTime date = CaptureDate.Read(file.FullName, entry.Name) ?? entry.Date ?? file.LastWriteTime;
            string targetName = "";
            if (date < start) state.TooOld++;
            else if (date >= after) state.TooNew++;
            else
            {
                string folder = monthFolders ? Path.Combine(targetFolder, date.ToString("yyyy-MM", CultureInfo.InvariantCulture)) : targetFolder;
                Directory.CreateDirectory(folder);
                bool exists;
                string target = TargetPath(file, entry.Name, date, folder, out exists);
                if (exists) state.AlreadyThere++;
                else
                {
                    file.IsReadOnly = false;
                    file.LastWriteTime = date;
                    File.Move(file.FullName, target);
                    state.Imported++;
                }
                targetName = target.Substring(targetFolder.Length).TrimStart('\\');
            }
            log.Add(entry.Key, date, targetName);
            state.Handled.Enqueue(entry.Id);
        }

        // Kopiert eine Datei in den Zwischenordner und prüft die Größe.
        static FileInfo CopyChecked(MediaEntry entry, string staging, ImportState state)
        {
            string path = Path.Combine(staging, "datei" + Path.GetExtension(entry.Name));
            long before = state.BytesDone;
            try
            {
                entry.Source.Copy(entry.SourceId, path, state);
                FileInfo file = new FileInfo(path);
                // Ab 4 GB melden manche Android-Handys nur den Höchstwert 4294967295.
                if (file.Length != entry.Size && !(entry.Size == uint.MaxValue && file.Length > entry.Size))
                    throw new IOException(T("Größe passt nicht (erwartet " + entry.Size + ", erhalten " + file.Length + " Bytes).", "Size does not match (expected " + entry.Size + ", received " + file.Length + " bytes)."));
                return file;
            }
            catch
            {
                state.BytesDone = before + entry.Size;      // Fortschritt trotzdem weiterzählen
                throw;
            }
        }

        // 2026-12-01_14-03-22_IMG_1234.HEIC; bei Namensgleichheit _2, _3 ...
        // Liegt genau diese Datei schon dort, ist exists = true.
        static string TargetPath(FileInfo file, string name, DateTime date, string folder, out bool exists)
        {
            string stem = date.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture) + "_" + Path.GetFileNameWithoutExtension(name);
            for (int number = 1; ; number++)
            {
                string path = Path.Combine(folder, stem + (number > 1 ? "_" + number : "") + file.Extension);
                exists = File.Exists(path);
                if (!exists && !Directory.Exists(path) || exists && SameContent(path, file.FullName)) return path;
            }
        }

        static bool SameContent(string first, string second)
        {
            using (FileStream a = File.OpenRead(first))
            using (FileStream b = File.OpenRead(second))
            {
                if (a.Length != b.Length) return false;
                using (System.Security.Cryptography.SHA256 hash = System.Security.Cryptography.SHA256.Create())
                    return hash.ComputeHash(a).SequenceEqual(hash.ComputeHash(b));
            }
        }

        // Suchen und Importieren in einem Schritt. Fehler landen in state.Error.
        public static void Run(Search search, bool monthFolders, ImportState state)
        {
            List<MediaEntry> entries = null;
            try
            {
                entries = Find(search, false, state);
                if (entries.Count > 0 && !state.Cancel) Import(entries, search.TargetFolder, search.StartDate, search.EndDate, monthFolders, state);
            }
            catch (Exception error) { state.Error = error.GetBaseException().Message; }
            finally
            {
                if (entries != null && entries.Count > 0) entries[0].Source.Dispose();
                state.Done = true;
            }
        }
    }

    // ---------- Bilder für die Vorschau ----------

    public class Thumbnail { public int Id, Rotation; public byte[] Data; }

    public static class PreviewFiles
    {
        const long CacheSize = 1024L * 1024 * 1024;

        // Vorschaubild als JPG-Daten, null wenn es keins gibt.
        public static Thumbnail GetThumbnail(MediaEntry entry)
        {
            try
            {
                byte[] data = entry.Source.GetThumbnail(entry.SourceId);
                return data.Length > 0 ? new Thumbnail { Id = entry.Id, Data = data } : null;
            }
            catch (Exception) { return null; }
        }

        // Nötige Drehung des Vorschaubilds. Liest die ganze Datei, deshalb nur für sichtbare Fotos.
        // Die Datei bleibt in folder liegen und steht der großen Ansicht sofort bereit.
        public static int GetRotation(MediaEntry entry, string folder)
        {
            // Videos und die Bearbeitungen des iPhones (IMG_E1234) liegen schon richtig herum.
            if (entry.Kind != "Foto" || entry.Edited && !entry.Name.Contains("~")) return 0;
            try { return LocalFile.GetPhotoRotation(GetFile(entry, folder, new CopyProgress())); }
            catch (Exception) { return 0; }
        }

        // Kopiert eine Datei in den Zwischenspeicher der großen Ansicht und liefert ihren Pfad.
        public static string GetFile(MediaEntry entry, string folder, CopyProgress progress)
        {
            string path = Path.Combine(folder, entry.Id + "-" + entry.Name);
            progress.BytesDone = 0;
            if (File.Exists(path) && new FileInfo(path).Length == entry.Size) return path;
            // Höchstens etwa 1 GB behalten, die ältesten Dateien zuerst löschen
            FileInfo[] cached = Directory.CreateDirectory(folder).GetFiles();
            long sum = cached.Sum(f => f.Length) + entry.Size;
            foreach (FileInfo file in cached.OrderBy(f => f.CreationTime))
            {
                if (sum <= CacheSize) break;
                sum -= file.Length;
                TryDelete(file.FullName);
            }
            try
            {
                entry.Source.Copy(entry.SourceId, path, progress);
                if (new FileInfo(path).Length != entry.Size) throw new IOException(Texts.T("unvollständig gelesen", "read incompletely"));
            }
            catch { TryDelete(path); throw; }
            return path;
        }

        static void TryDelete(string path) { try { File.Delete(path); } catch (Exception) { } }
    }

    // ---------- Sammlung ----------

    public class NewestPhoto
    {
        public string Path;
        public DateTime Date;

        // Neuestes Foto oder Video einer Sammlung, null wenn es keins mit Aufnahmedatum gibt.
        // Gibt es Jahresordner (2026), zählt der neueste davon, in dem etwas liegt. Andere Ordner bleiben dann außen vor.
        public static NewestPhoto Find(string folder)
        {
            DateTime limit = DateTime.Now.AddDays(1);       // falsch gestellte Kamera-Uhren nicht beachten
            DirectoryInfo root = new DirectoryInfo(folder);
            List<DirectoryInfo> places = root.GetDirectories().Where(d => IsVisible(d) && Regex.IsMatch(d.Name, @"^(19|20)\d\d$")).OrderByDescending(d => d.Name, StringComparer.Ordinal).ToList();
            if (places.Count == 0) places.Add(root);
            foreach (DirectoryInfo place in places)
            {
                List<FileInfo> files = new List<FileInfo>();
                Collect(place, files);
                NewestPhoto best = null;
                foreach (FileInfo file in files.OrderByDescending(f => f.LastWriteTime))
                {
                    // Das Dateidatum liegt nie vor der Aufnahme (ein Tag Reserve), ab hier kommt also nichts Neueres mehr.
                    if (best != null && file.LastWriteTime < best.Date.AddDays(-1)) break;
                    DateTime? date = CaptureDate.Read(file.FullName);
                    if (date <= limit && (best == null || date > best.Date)) best = new NewestPhoto { Path = file.FullName, Date = date.Value };
                }
                if (best != null) return best;
            }
            return null;
        }

        static bool IsVisible(FileSystemInfo item) { return (item.Attributes & FileAttributes.Hidden) == 0; }

        // Alle Fotos und Videos samt Unterordnern. Was sich nicht lesen lässt, bleibt außen vor.
        static void Collect(DirectoryInfo folder, List<FileInfo> files)
        {
            try
            {
                foreach (FileSystemInfo item in folder.GetFileSystemInfos())
                {
                    if (!IsVisible(item)) continue;
                    FileInfo file = item as FileInfo;
                    if (file == null) Collect((DirectoryInfo)item, files);
                    else if (Formats.IsPhoto(file.Name) || Formats.IsVideo(file.Name)) files.Add(file);
                }
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
        }
    }

    // ---------- Einstellungen ----------

    public class ImportSettings
    {
        public string TargetFolder = "", ArchiveFolder = "", Theme = "";
        public string Language = "";        // de, en oder leer = wie Windows
        public string Cosmo = "";           // calm, off oder leer = lebhaft
        public string Layout = "";          // plain = sachlich, leer = klassisch
        public DateTime StartDate = DateTime.Today.AddMonths(-1);
        public bool IncludeVideos = true, IncludeLiveVideos, MonthFolders = true, OpenFolder;
        public Edits Edits;

        // So stehen die Einstellungen in der JSON-Datei. Fehlt ein Eintrag, gilt der Standardwert.
        [DataContract(Name = "Settings", Namespace = "")]
        class Saved
        {
            [DataMember] public string TargetFolder = null, ArchiveFolder = null, Theme = null, StartDate = null, Edits = null, Language = null, Cosmo = null, Layout = null;
            [DataMember] public bool? IncludeVideos = null, IncludeLiveVideos = null, MonthFolders = null, OpenFolder = null;
            [DataMember] public bool? OnlyEdited = null;        // bis Version 1.1, seitdem Edits
        }

        // Einstellungen liegen im Benutzerordner. Frühere Versionen hatten sie neben dem Programm: einmal übernehmen.
        public static string GetPath(string appFolder, string dataFolder)
        {
            string path = Path.Combine(dataFolder, "PhotoImport\\settings.json"), old = Path.Combine(appFolder, "settings.json");
            if (!File.Exists(path) && File.Exists(old))
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.Copy(old, path);
                }
                catch (Exception) { }       // dann eben mit Standardwerten
            return path;
        }

        public static ImportSettings Read(string path)
        {
            ImportSettings settings = new ImportSettings();
            try
            {
                Saved saved;
                // ReadAllText entfernt die Kennung am Dateianfang, die der JSON-Leser nicht verträgt.
                using (MemoryStream data = new MemoryStream(Encoding.UTF8.GetBytes(File.ReadAllText(path))))
                    saved = (Saved)new DataContractJsonSerializer(typeof(Saved)).ReadObject(data);
                settings.TargetFolder = saved.TargetFolder ?? "";
                settings.ArchiveFolder = saved.ArchiveFolder ?? "";
                settings.Theme = saved.Theme ?? "";
                settings.IncludeVideos = saved.IncludeVideos ?? settings.IncludeVideos;
                settings.IncludeLiveVideos = saved.IncludeLiveVideos ?? settings.IncludeLiveVideos;
                settings.Language = saved.Language ?? "";
                settings.Cosmo = saved.Cosmo ?? "";
                settings.Layout = saved.Layout ?? "";
                Edits edits;
                settings.Edits = Enum.TryParse(saved.Edits, out edits) ? edits : saved.OnlyEdited == true ? Edits.EditedOnly : Edits.Both;
                settings.MonthFolders = saved.MonthFolders ?? settings.MonthFolders;
                settings.OpenFolder = saved.OpenFolder ?? settings.OpenFolder;
                settings.StartDate = CaptureDate.Parse(saved.StartDate, "yyyy-MM-dd") ?? settings.StartDate;
            }
            catch (Exception) { }       // erster Start oder beschädigte Datei: Standardwerte
            return settings;
        }

        public void Save(string path)
        {
            Saved saved = new Saved
            {
                TargetFolder = TargetFolder, ArchiveFolder = ArchiveFolder, Theme = Theme, StartDate = StartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                IncludeVideos = IncludeVideos, IncludeLiveVideos = IncludeLiveVideos, MonthFolders = MonthFolders, OpenFolder = OpenFolder,
                OnlyEdited = Edits == Edits.EditedOnly, Edits = Edits.ToString(), Language = Language, Cosmo = Cosmo, Layout = Layout
            };
            using (MemoryStream data = new MemoryStream())
            {
                using (XmlDictionaryWriter writer = JsonReaderWriterFactory.CreateJsonWriter(data, new UTF8Encoding(false), false, true))
                    new DataContractJsonSerializer(typeof(Saved)).WriteObject(writer, saved);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, Encoding.UTF8.GetString(data.ToArray()), Encoding.UTF8);
            }
        }
    }
}
