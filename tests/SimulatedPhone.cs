// Simuliertes Handy hinter der WPD-Schnittstelle von Windows. PortableDevice läuft unverändert dagegen.
// Ein lokaler Ordner liefert den Inhalt, seine Unterordner sind die Speicher (Interner Speicher, SD-Karte).
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace PhotoImport
{
    public class SimulatedPhone : IDevice, IDeviceContent, IDeviceProperties, IDeviceResources
    {
        public static string Folder;
        public static string ModeFile;              // optional: Modus von außen steuern
        public static string Mode = "da";           // da, gesperrt (kein Speicher sichtbar), weg (Kabel gezogen)
        public static int UnplugAfter = -1;         // Kabel ziehen, nachdem so viele Bytes gelesen wurden
        public static string BrokenFolder;          // dieser Ordner bricht nach einem Eintrag ab
        public static int Open;                     // offene Verbindungen

        const int Gone = unchecked((int)0x8007048F), NotFound = unchecked((int)0x80070490);
        const string Format = "EF6B490D-5CD8-437A-AFFC-DA8B60EE4A3C";
        static readonly object gate = new object();
        static readonly Dictionary<string, string> paths = new Dictionary<string, string>();
        static readonly Dictionary<string, string> ids = new Dictionary<string, string>();

        public static void Use() { PortableDevice.NewDevice = delegate { return new SimulatedPhone(); }; }

        static string Now()
        {
            try { return ModeFile != null && File.Exists(ModeFile) ? File.ReadAllText(ModeFile).Trim() : Mode; }
            catch (IOException) { return Mode; }
        }

        static string IdOf(string path)
        {
            lock (gate)
            {
                string id;
                if (!ids.TryGetValue(path, out id)) { id = "o" + (ids.Count + 1).ToString("X"); ids[path] = id; paths[id] = path; }
                return id;
            }
        }

        static string PathOf(string id) { lock (gate) { string path; return id == "DEVICE" ? Folder : paths.TryGetValue(id, out path) ? path : null; } }

        int IDevice.Open(string id, IDeviceValues client) { if (Now() == "weg") return Gone; Open++; return 0; }
        void IDevice.SendCommand(uint flags, IDeviceValues parameters, out IDeviceValues results) { throw new NotSupportedException(); }
        void IDevice.Content(out IDeviceContent content) { content = this; }
        void IDevice.Capabilities(out IntPtr capabilities) { throw new NotSupportedException(); }
        void IDevice.Cancel() { }
        void IDevice.Close() { Open--; }

        void IDeviceContent.Properties(out IDeviceProperties properties) { properties = this; }
        void IDeviceContent.Transfer(out IDeviceResources resources) { resources = this; }
        int IDeviceContent.EnumObjects(uint flags, string parent, IDeviceValues filter, out IDeviceObjectIds result)
        {
            result = null;
            if (Now() == "weg") return Gone;
            string path = PathOf(parent);
            List<string> children = new List<string>();
            if (Now() != "gesperrt") foreach (string child in Directory.GetFileSystemEntries(path)) children.Add(IdOf(child));
            result = new List { Ids = children, Broken = BrokenFolder != null && Path.GetFileName(path) == BrokenFolder };
            return 0;
        }

        class List : IDeviceObjectIds
        {
            public List<string> Ids; public bool Broken; int next;
            public int Next(uint count, out IntPtr id, ref uint fetched)
            {
                id = IntPtr.Zero; fetched = 0;
                if (Now() == "weg" || Broken && next == 1) return Gone;
                if (next >= Ids.Count) return 1;
                id = Marshal.StringToCoTaskMemUni(Ids[next++]); fetched = 1;
                return 0;
            }
        }

        void IDeviceProperties.GetSupportedProperties(string id, out IDeviceKeys keys) { throw new NotSupportedException(); }
        void IDeviceProperties.GetPropertyAttributes(string id, ref PropertyKey key, out IDeviceValues values) { throw new NotSupportedException(); }
        int IDeviceProperties.GetValues(string id, IDeviceKeys keys, out IDeviceValues values)
        {
            values = null;
            string path = PathOf(id);
            if (Now() == "weg") return Gone;
            if (path == null) return NotFound;
            values = (IDeviceValues)PortableDevice.Create("0c15d503-d017-47ce-9016-7b3f978721cc");      // echtes Windows-Objekt
            string name = Path.GetFileName(path);
            if (name.StartsWith("ohne-namen")) return 1;        // manche iPhone-Dateien kommen ohne jede Angabe
            bool storage = Path.GetDirectoryName(path) == Folder, folder = Directory.Exists(path);
            Guid type = new Guid(storage ? "99ED0160-17FF-4C44-9D98-1D7A6F941921" : folder ? "27E2E392-A111-48E0-AB0C-E17705A05F85" : "EF2107D5-A52A-4243-A26B-62D4176D7603");
            PropertyKey key = new PropertyKey(Format, 7);
            values.SetGuidValue(ref key, ref type);
            key = new PropertyKey(Format, 4);
            values.SetStringValue(ref key, name);
            if (storage) return 0;
            key = new PropertyKey(Format, 12);
            values.SetStringValue(ref key, name);
            if (folder) return 0;
            FileInfo file = new FileInfo(path);
            PropVariant value = new PropVariant { Type = 21, Number = (ulong)file.Length };
            key = new PropertyKey(Format, 11);
            values.SetValue(ref key, ref value);
            if (name.Contains("ohne-datum")) return 0;
            value = new PropVariant { Type = 7, OleDate = file.LastWriteTime.ToOADate() };              // Android meldet nur das Änderungsdatum
            key = new PropertyKey(Format, 19);
            values.SetValue(ref key, ref value);
            return 0;
        }

        void IDeviceResources.GetSupportedResources(string id, out IDeviceKeys keys) { throw new NotSupportedException(); }
        void IDeviceResources.GetResourceAttributes(string id, ref PropertyKey key, out IDeviceValues values) { throw new NotSupportedException(); }
        int IDeviceResources.GetStream(string id, ref PropertyKey key, uint mode, ref uint bufferSize, out IStream stream)
        {
            stream = null;
            string path = PathOf(id);
            if (Now() == "weg") return Gone;
            bool thumbnail = key.Format == new Guid("C7C407BA-98FA-46B5-9960-23FEC124CFDE");
            if (path == null || mode != 0 || thumbnail && !path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)) return NotFound;
            stream = new Data { File = File.OpenRead(path), Counts = !thumbnail };
            return 0;
        }

        class Data : IStream
        {
            public FileStream File; public bool Counts;
            ~Data() { File.Dispose(); }
            public void Read(byte[] buffer, int count, IntPtr read)
            {
                if (Counts && UnplugAfter >= 0 && (UnplugAfter -= 16384) < 0) Mode = "weg";
                if (Now() == "weg") Marshal.ThrowExceptionForHR(Gone);
                Marshal.WriteInt32(read, File.Read(buffer, 0, Math.Min(count, 16384)));                 // kleine Häppchen wie per USB
            }
            public void Clone(out IStream copy) { throw new NotSupportedException(); }
            public void Commit(int flags) { }
            public void CopyTo(IStream target, long count, IntPtr read, IntPtr written) { throw new NotSupportedException(); }
            public void LockRegion(long offset, long count, int type) { }
            public void Revert() { }
            public void Seek(long move, int origin, IntPtr position) { throw new NotSupportedException(); }
            public void SetSize(long size) { throw new UnauthorizedAccessException(); }
            public void Stat(out System.Runtime.InteropServices.ComTypes.STATSTG stat, int flag) { throw new NotSupportedException(); }
            public void UnlockRegion(long offset, long count, int type) { }
            public void Write(byte[] buffer, int count, IntPtr written) { throw new UnauthorizedAccessException("Es wurde versucht, auf das Handy zu schreiben."); }
        }
    }

    // Quelle mit einer Datei ohne Datum, deren Name in Windows verboten ist. Die Auflistung bricht ab.
    public class BrokenSource : MediaSource
    {
        public override string Root { get { return "DEVICE"; } }
        public override string[] GetChildren(string parent) { Incomplete = true; return new[] { "1" }; }
        public override SourceItem GetItem(string id) { return new SourceItem { Id = id, Name = "a:b?_20261205_183010.jpg", Size = 5 }; }
        public override byte[] GetThumbnail(string id) { return new byte[0]; }
        protected override IStreamReader OpenFile(string id) { return null; }
    }
}