// Zugriff auf das Gerät und Ordnerdialog (C# 5, ohne Zusatzpakete).
// Das Gerät wird ausschließlich mit Leserechten geöffnet.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace PhotoImport
{
    public class SourceItem
    {
        public string Id, Name;
        public long Size;
        public DateTime? Date;      // spätestes Datum, das die Quelle meldet (Ortszeit)
        public DateTime? First;     // frühestes Datum
        public bool IsFolder;
    }

    // Zählt beim Kopieren mit, das Fenster liest es als Fortschritt.
    public class CopyProgress { public long BytesDone; }

    // Quelle für den Import: ein USB-Gerät oder zum Testen ein lokaler Ordner.
    public abstract class MediaSource : IDisposable
    {
        public static MediaSource Open(string path)
        {
            if (Directory.Exists(path)) return new FolderSource(path);
            return new PortableDevice(path);
        }

        public abstract string Root { get; }
        // Hat die letzte Auflistung (GetChildren) vorzeitig geendet, etwa weil das Kabel gezogen wurde?
        public bool Incomplete { get; protected set; }
        public abstract string[] GetChildren(string parent);
        public abstract SourceItem GetItem(string id);
        public abstract byte[] GetThumbnail(string id);
        protected abstract IStreamReader OpenFile(string id);
        public virtual void Dispose() { }

        protected interface IStreamReader : IDisposable { int Read(byte[] buffer); }

        // WICHTIG: Jede Datei vollständig lesen. Ein abgebrochener Lesevorgang bringt die Antworten
        // des iPhones durcheinander, bis es neu angesteckt wird.

        // Nötige Drehung im Uhrzeigersinn. Vorschaubilder vom iPhone kommen immer ungedreht.
        public int GetRotation(string id)
        {
            byte[] buffer = new byte[262144], start = null;
            using (IStreamReader reader = OpenFile(id))
                for (int count; (count = reader.Read(buffer)) > 0; )
                    if (start == null) { start = new byte[count]; Array.Copy(buffer, start, count); }
            return start == null ? 0 : ImageHeader.GetRotation(start);
        }

        // Kopiert eine Datei. progress zählt mit.
        public void Copy(string id, string path, CopyProgress progress)
        {
            byte[] buffer = new byte[262144];
            using (IStreamReader reader = OpenFile(id))
            using (FileStream target = File.Create(path))
                for (int count; (count = reader.Read(buffer)) > 0; )
                {
                    target.Write(buffer, 0, count);
                    progress.BytesDone += count;
                }
        }
    }

    // Angaben aus einer schon kopierten Datei, für die große Ansicht.
    public static class LocalFile
    {
        public static int GetPhotoRotation(string path)
        {
            byte[] start = new byte[262144];
            using (FileStream file = File.OpenRead(path)) file.Read(start, 0, start.Length);
            return ImageHeader.GetRotation(start);
        }

        // Drehung aus dem moov-Block (tkhd) von MOV und MP4.
        public static int GetVideoRotation(string path)
        {
            using (FileStream file = File.OpenRead(path))
            {
                byte[] head = new byte[16];
                while (file.Read(head, 0, 16) == 16)
                {
                    long start = file.Position - 16, size = (long)Number(head, 0) & 0xFFFFFFFF;
                    if (size == 1) size = (long)Number(head, 8) << 32 | (long)Number(head, 12) & 0xFFFFFFFF;
                    if (size < 8) return 0;
                    if (head[4] != 'm' || head[5] != 'o' || head[6] != 'o' || head[7] != 'v') { file.Position = start + size; continue; }
                    if (size > 200000000) return 0;
                    byte[] moov = new byte[size];
                    file.Position = start;
                    int length = 0;
                    for (int n; length < size && (n = file.Read(moov, length, (int)size - length)) > 0; ) length += n;
                    for (int i = 8; i + 100 < length; i++)
                    {
                        if (moov[i] != 't' || moov[i + 1] != 'k' || moov[i + 2] != 'h' || moov[i + 3] != 'd') continue;
                        int matrix = i + (moov[i + 4] == 1 ? 56 : 44);
                        if (Number(moov, matrix + 36) == 0) continue;       // Tonspur
                        int a = Number(moov, matrix), b = Number(moov, matrix + 4);
                        return b > 0 ? 90 : b < 0 ? 270 : a < 0 ? 180 : 0;
                    }
                    return 0;
                }
                return 0;
            }
        }

        static int Number(byte[] b, int at) { return b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]; }
    }

    static class ImageHeader
    {
        public static int GetRotation(byte[] b)
        {
            for (int i = 0; i + 16 < b.Length; i++)
            {
                // HEIC: Drehung gegen den Uhrzeigersinn in Vierteln
                if (b[i] == 'i' && b[i + 1] == 'r' && b[i + 2] == 'o' && b[i + 3] == 't') return (4 - (b[i + 4] & 3)) % 4 * 90;
                if (b[i] != 'E' || b[i + 1] != 'x' || b[i + 2] != 'i' || b[i + 3] != 'f' || b[i + 4] != 0) continue;
                int tiff = i + 6;
                bool little = b[tiff] == 'I';
                if (b[tiff] != b[tiff + 1] || !little && b[tiff] != 'M') continue;
                int directory = tiff + Read(b, tiff + 4, 4, little);
                if (directory < tiff || directory + 2 > b.Length) return 0;
                int count = Read(b, directory, 2, little);
                for (int entry = directory + 2; count-- > 0 && entry + 12 <= b.Length; entry += 12)
                    if (Read(b, entry, 2, little) == 0x0112)
                        switch (Read(b, entry + 8, 2, little)) { case 3: return 180; case 6: return 90; case 8: return 270; default: return 0; }
                return 0;
            }
            return 0;
        }

        static int Read(byte[] b, int at, int size, bool little)
        {
            int value = 0;
            for (int i = 0; i < size; i++) value = value << 8 | b[at + (little ? size - 1 - i : i)];
            return value;
        }
    }

    class FolderSource : MediaSource
    {
        readonly string root;
        public FolderSource(string path) { root = path; }
        public override string Root { get { return root; } }
        public override string[] GetChildren(string parent) { return Directory.GetFileSystemEntries(parent); }

        public override SourceItem GetItem(string id)
        {
            if (Directory.Exists(id)) return new SourceItem { Id = id, Name = Path.GetFileName(id), IsFolder = true };
            FileInfo file = new FileInfo(id);
            DateTime date = file.CreationTime > file.LastWriteTime ? file.CreationTime : file.LastWriteTime;
            return new SourceItem { Id = id, Name = file.Name, Size = file.Length, Date = date, First = file.CreationTime < file.LastWriteTime ? file.CreationTime : file.LastWriteTime };
        }

        public override byte[] GetThumbnail(string id) { return File.ReadAllBytes(id); }
        protected override IStreamReader OpenFile(string id) { return new Reader { File = File.OpenRead(id) }; }

        class Reader : IStreamReader
        {
            public FileStream File;
            public int Read(byte[] buffer) { return File.Read(buffer, 0, buffer.Length); }
            public void Dispose() { File.Dispose(); }
        }
    }

    // ---------- Windows Portable Devices ----------
    // Die Reihenfolge der Methoden in den Schnittstellen ist durch Windows vorgegeben.

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct PropertyKey
    {
        public Guid Format; public uint Id;
        public PropertyKey(string format, uint id) { Format = new Guid(format); Id = id; }
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    struct PropVariant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public ulong Number;
        [FieldOffset(8)] public double OleDate;
    }

    [ComImport, Guid("6848f6f2-3155-4f86-b6f5-263eeeab3143"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceValues
    {
        void GetCount(ref uint count);
        void GetAt(uint index, ref PropertyKey key, ref PropVariant value);
        void SetValue(ref PropertyKey key, ref PropVariant value);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
        void SetStringValue(ref PropertyKey key, [MarshalAs(UnmanagedType.LPWStr)] string value);
        [PreserveSig] int GetStringValue(ref PropertyKey key, [MarshalAs(UnmanagedType.LPWStr)] out string value);
        void SetUnsignedIntegerValue(ref PropertyKey key, uint value);
        void Slot8(); void Slot9(); void Slot10(); void Slot11(); void Slot12(); void Slot13(); void Slot14();
        void Slot15(); void Slot16(); void Slot17(); void Slot18(); void Slot19(); void Slot20(); void Slot21();
        void Slot22(); void Slot23(); void Slot24(); void SetGuidValue(ref PropertyKey key, ref Guid value);
        [PreserveSig] int GetGuidValue(ref PropertyKey key, out Guid value);
    }

    [ComImport, Guid("dada2357-e0ad-492e-98db-dd61c53ba353"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceKeys { void GetCount(ref uint count); void GetAt(uint index, ref PropertyKey key); void Add(ref PropertyKey key); }

    [ComImport, Guid("625e2df8-6392-4cf0-9ad1-3cfa5f17775c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDevice
    {
        [PreserveSig] int Open([MarshalAs(UnmanagedType.LPWStr)] string id, IDeviceValues client);
        void SendCommand(uint flags, IDeviceValues parameters, out IDeviceValues results);
        void Content(out IDeviceContent content);
        void Capabilities(out IntPtr capabilities);
        void Cancel();
        void Close();
    }

    [ComImport, Guid("6a96ed84-7c73-4480-9938-bf5af477d426"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceContent
    {
        [PreserveSig] int EnumObjects(uint flags, [MarshalAs(UnmanagedType.LPWStr)] string parent, IDeviceValues filter, out IDeviceObjectIds ids);
        void Properties(out IDeviceProperties properties);
        void Transfer(out IDeviceResources resources);
    }

    [ComImport, Guid("10ece955-cf41-4728-bfa0-41eedf1bbf19"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceObjectIds { [PreserveSig] int Next(uint count, out IntPtr id, ref uint fetched); }

    [ComImport, Guid("7f6d695c-03df-4439-a809-59266beee3a6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceProperties
    {
        void GetSupportedProperties([MarshalAs(UnmanagedType.LPWStr)] string id, out IDeviceKeys keys);
        void GetPropertyAttributes([MarshalAs(UnmanagedType.LPWStr)] string id, ref PropertyKey key, out IDeviceValues values);
        [PreserveSig] int GetValues([MarshalAs(UnmanagedType.LPWStr)] string id, IDeviceKeys keys, out IDeviceValues values);
    }

    [ComImport, Guid("fd8878ac-d841-4d17-891c-e6829cdb6934"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDeviceResources
    {
        void GetSupportedResources([MarshalAs(UnmanagedType.LPWStr)] string id, out IDeviceKeys keys);
        void GetResourceAttributes([MarshalAs(UnmanagedType.LPWStr)] string id, ref PropertyKey key, out IDeviceValues values);
        [PreserveSig] int GetStream([MarshalAs(UnmanagedType.LPWStr)] string id, ref PropertyKey key, uint mode, ref uint bufferSize, out IStream stream);
    }

    class PortableDevice : MediaSource
    {
        const string ObjectFormat = "EF6B490D-5CD8-437A-AFFC-DA8B60EE4A3C";
        static readonly Guid FolderType = new Guid("27E2E392-A111-48E0-AB0C-E17705A05F85");
        static readonly Guid StorageType = new Guid("99ED0160-17FF-4C44-9D98-1D7A6F941921");
        static PropertyKey objectName = new PropertyKey(ObjectFormat, 4), contentType = new PropertyKey(ObjectFormat, 7),
            size = new PropertyKey(ObjectFormat, 11), fileName = new PropertyKey(ObjectFormat, 12),
            created = new PropertyKey(ObjectFormat, 18), modified = new PropertyKey(ObjectFormat, 19);

        readonly IDevice device;
        readonly IDeviceContent content;
        readonly IDeviceProperties properties;
        readonly IDeviceResources resources;
        readonly IDeviceKeys wanted;

        // Die Tests setzen hier ein simuliertes Handy ein (tests/SimulatedPhone.cs).
        internal static Func<IDevice> NewDevice = delegate { return (IDevice)Create("f7c0039a-4762-488a-b4b3-760ef9a1ba9b"); };

        static void Release(object com) { if (Marshal.IsComObject(com)) Marshal.FinalReleaseComObject(com); }

        internal static object Create(string classId) { return Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid(classId))); }

        public PortableDevice(string id)
        {
            IDeviceValues client = (IDeviceValues)Create("0c15d503-d017-47ce-9016-7b3f978721cc");
            PropertyKey access = new PropertyKey("204D9F0C-2292-4080-9F42-40664E70F859", 9);
            client.SetUnsignedIntegerValue(ref access, 0x80000000);     // GENERIC_READ
            device = NewDevice();
            Marshal.ThrowExceptionForHR(device.Open(id, client));
            device.Content(out content);
            content.Properties(out properties);
            content.Transfer(out resources);
            wanted = (IDeviceKeys)Create("de2d022d-2480-43be-97f0-d1fa2cf98f4f");
            wanted.Add(ref objectName); wanted.Add(ref contentType); wanted.Add(ref size);
            wanted.Add(ref fileName); wanted.Add(ref created); wanted.Add(ref modified);
        }

        public override string Root { get { return "DEVICE"; } }

        public override string[] GetChildren(string parent)
        {
            List<string> result = new List<string>();
            IDeviceObjectIds ids;
            Incomplete = content.EnumObjects(0, parent, null, out ids) < 0;
            if (Incomplete || ids == null) return new string[0];
            while (true)
            {
                IntPtr text;
                uint fetched = 0;
                int code = ids.Next(1, out text, ref fetched);
                Incomplete = code < 0;
                if (code != 0 || fetched == 0) break;
                result.Add(Marshal.PtrToStringUni(text));
                Marshal.FreeCoTaskMem(text);
            }
            Release(ids);
            return result.ToArray();
        }

        // Name ist null, wenn das Gerät keine Angaben zur Datei liefert.
        public override SourceItem GetItem(string id)
        {
            SourceItem item = new SourceItem { Id = id };
            IDeviceValues values;
            if (properties.GetValues(id, wanted, out values) < 0 || values == null) return item;
            Guid type;
            item.IsFolder = values.GetGuidValue(ref contentType, out type) == 0 && (type == FolderType || type == StorageType);
            string name;
            if (values.GetStringValue(ref fileName, out name) == 0 && !string.IsNullOrEmpty(name)) item.Name = name;
            else if (item.IsFolder && values.GetStringValue(ref objectName, out name) == 0) item.Name = name;
            PropVariant value;
            if (values.GetValue(ref size, out value) == 0 && value.Type == 21) item.Size = (long)value.Number;
            foreach (PropertyKey key in new[] { created, modified })
            {
                PropertyKey copy = key;
                if (values.GetValue(ref copy, out value) != 0 || value.Type != 7 || value.OleDate < 32874) continue;   // vor 1990
                DateTime date = DateTime.SpecifyKind(DateTime.FromOADate(value.OleDate), DateTimeKind.Local);
                if (item.Date == null || date > item.Date) item.Date = date;
                if (item.First == null || date < item.First) item.First = date;
            }
            Release(values);
            return item;
        }

        public override byte[] GetThumbnail(string id)
        {
            byte[] buffer = new byte[65536];
            MemoryStream data = new MemoryStream();
            using (IStreamReader reader = Open(id, new PropertyKey("C7C407BA-98FA-46B5-9960-23FEC124CFDE", 0)))
                while (true)
                {
                    int count = reader.Read(buffer);
                    if (count <= 0) break;
                    data.Write(buffer, 0, count);
                }
            byte[] result = data.ToArray();
            return result.Length > 2 && result[0] == 0xFF && result[1] == 0xD8 ? result : new byte[0];     // nur echte JPGs
        }

        protected override IStreamReader OpenFile(string id) { return Open(id, new PropertyKey("E81E79BE-34F0-41BF-B53F-F1A06AE87842", 0)); }

        IStreamReader Open(string id, PropertyKey resource)
        {
            uint bufferSize = 0;
            IStream stream;
            Marshal.ThrowExceptionForHR(resources.GetStream(id, ref resource, 0, ref bufferSize, out stream));
            return new Reader(stream);
        }

        public override void Dispose()
        {
            try { device.Close(); } catch (COMException) { }
        }

        class Reader : IStreamReader
        {
            readonly IStream stream;
            readonly IntPtr count = Marshal.AllocCoTaskMem(4);
            public Reader(IStream source) { stream = source; }
            public int Read(byte[] buffer)
            {
                stream.Read(buffer, buffer.Length, count);
                return Marshal.ReadInt32(count);
            }
            // Sofort freigeben, sonst meldet das Gerät "beschäftigt".
            public void Dispose() { Marshal.FreeCoTaskMem(count); Release(stream); }
        }
    }

    // Angeschlossene Geräte, direkt von der Geräteverwaltung (unter 1 ms).
    public static class DeviceList
    {
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        static extern int CM_Get_Device_Interface_List_SizeW(out uint length, ref Guid type, string device, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        static extern int CM_Get_Device_Interface_ListW(ref Guid type, string device, char[] buffer, uint length, uint flags);

        // Handys und Kameras, die Windows fertig eingerichtet hat
        public static string[] Portable() { return Find("6ac27878-a6fa-4155-ba85-f98f491d4f33", "usb#"); }

        // Steckt ein Apple-Gerät, das vielleicht noch eingerichtet wird?
        public static bool ApplePlugged() { return Find("a5dcbf10-6530-11d2-901f-00c04fb951ed", "usb#vid_05ac&pid_12").Length > 0; }

        static string[] Find(string id, string start)
        {
            Guid type = new Guid(id);
            uint length;
            if (CM_Get_Device_Interface_List_SizeW(out length, ref type, null, 0) != 0) return new string[0];
            char[] buffer = new char[length];
            if (CM_Get_Device_Interface_ListW(ref type, null, buffer, length, 0) != 0) return new string[0];     // Liste ändert sich gerade
            return Array.FindAll(new string(buffer).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries),
                delegate(string path) { return path.StartsWith(@"\\?\" + start, StringComparison.OrdinalIgnoreCase); });
        }
    }

    // ---------- Ordnerdialog ----------

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IShellItem
    {
        void BindToHandler(IntPtr context, ref Guid handler, ref Guid iid, out IntPtr result);
        void GetParent(out IShellItem parent);
        void GetDisplayName(uint kind, [MarshalAs(UnmanagedType.LPWStr)] out string name);
    }

    // Reihenfolge der Methoden ist durch Windows vorgegeben.
    [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IFileDialog
    {
        [PreserveSig] int Show(IntPtr owner);
        void SetFileTypes(uint count, IntPtr types);
        void SetFileTypeIndex(uint index);
        void GetFileTypeIndex(out uint index);
        void Advise(IntPtr events, out uint cookie);
        void Unadvise(uint cookie);
        void SetOptions(uint options);
        void GetOptions(out uint options);
        void SetDefaultFolder(IShellItem folder);
        void SetFolder(IShellItem folder);
        void GetFolder(out IShellItem folder);
        void GetCurrentSelection(out IShellItem item);
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
        void GetResult(out IShellItem item);
    }

    // Ordnerauswahl in der Explorer-Oberfläche. null bei Abbruch.
    public static class FolderPicker
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItem item);

        public static string Show(IntPtr owner, string title, string startFolder)
        {
            IFileDialog dialog = (IFileDialog)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")));
            try
            {
                const uint pickFolders = 0x20, fileSystemOnly = 0x40, fileSystemPath = 0x80058000;
                uint options;
                dialog.GetOptions(out options);
                dialog.SetOptions(options | pickFolders | fileSystemOnly);
                dialog.SetTitle(title);
                IShellItem item;
                Guid iid = typeof(IShellItem).GUID;
                if (Directory.Exists(startFolder) && SHCreateItemFromParsingName(startFolder, IntPtr.Zero, ref iid, out item) == 0)
                    dialog.SetFolder(item);
                int result = dialog.Show(owner);
                if (result == unchecked((int)0x800704C7)) return null;   // Abbrechen
                Marshal.ThrowExceptionForHR(result);
                dialog.GetResult(out item);
                string path;
                item.GetDisplayName(fileSystemPath, out path);
                return path;
            }
            finally { Marshal.ReleaseComObject(dialog); }
        }
    }
}
