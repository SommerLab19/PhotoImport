// Programmstart: höchstens ein Fenster, Angaben aus der Befehlszeile.
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using PhotoImport;

static class Program
{
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);

    // Fenster des schon laufenden Programms. Nicht über den Titel suchen, so kann auch ein Explorer-Fenster heißen.
    static IntPtr OtherWindow()
    {
        using (Process self = Process.GetCurrentProcess())
            foreach (Process other in Process.GetProcessesByName(self.ProcessName))
                using (other)
                    if (other.Id != self.Id && other.SessionId == self.SessionId && other.MainWindowHandle != IntPtr.Zero) return other.MainWindowHandle;
        return IntPtr.Zero;
    }

    // Zum Ausprobieren: -SourceFolder Pfad (Ordner statt Gerät) -SettingsPath Pfad (andere Einstellungsdatei)
    [STAThread]
    static int Main(string[] args)
    {
        bool first = true;
        Mutex single = args.Length == 0 ? new Mutex(true, "PhotoImport-Fenster", out first) : null;
        if (!first)
        {
            // Läuft schon: das vorhandene Fenster nach vorn holen
            IntPtr window = IntPtr.Zero;
            for (int i = 0; i < 50 && !first; i++)
            {
                window = OtherWindow();
                if (window != IntPtr.Zero) break;
                // Startet gerade oder wird gerade beendet
                try { first = single.WaitOne(100); } catch (AbandonedMutexException) { first = true; }
            }
            if (!first)
            {
                if (IsIconic(window)) ShowWindow(window, 9);
                SetForegroundWindow(window);
                return 0;
            }
        }
        try
        {
            string sourceFolder = null, settingsPath = null;
            for (int i = 0; i < args.Length; i += 2)
            {
                string name = args[i].ToLowerInvariant(), value = i + 1 < args.Length ? args[i + 1] : null;
                if (name == "-sourcefolder" && value != null) sourceFolder = value;
                else if (name == "-settingspath" && value != null) settingsPath = value;
                else throw new ArgumentException(Texts.T("Unbekannte Angabe: ", "Unknown option: ") + args[i]);
            }
            // Nach einem Sprachwechsel öffnet sich das Fenster neu.
            ImportWindow window = null;
            do window = new ImportWindow(sourceFolder, settingsPath, window); while (window.Run());
            return 0;
        }
        catch (Exception error)
        {
            MessageBox.Show(error.Message, Texts.T("PhotoImport konnte nicht starten", "PhotoImport could not start"), MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
        finally { GC.KeepAlive(single); }
    }
}