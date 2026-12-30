// Startprogramm ohne Konsolenfenster. Führt PhotoImport.ps1 im eigenen Prozess aus und
// enthält PhotoImport.Ui.cs und PhotoImport.Native.cs fertig übersetzt (siehe Erstellen.ps1).
using System;
using System.Diagnostics;
using System.IO;
using System.Management.Automation;
using System.Management.Automation.Runspaces;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;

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

    // Argumente wie bei PhotoImport.ps1: -SourceFolder Pfad -SettingsPath Pfad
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
            // Gilt nur für diesen Prozess und auch für die Hintergrund-Threads
            Environment.SetEnvironmentVariable("PSExecutionPolicyPreference", "Bypass");
            using (Runspace runspace = RunspaceFactory.CreateRunspace())
            {
                runspace.ApartmentState = ApartmentState.STA;
                runspace.ThreadOptions = PSThreadOptions.UseCurrentThread;
                runspace.Open();
                Runspace.DefaultRunspace = runspace;
                using (PowerShell shell = PowerShell.Create())
                {
                    shell.Runspace = runspace;
                    shell.AddCommand(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "PhotoImport.ps1"));
                    for (int i = 0; i + 1 < args.Length; i += 2) shell.AddParameter(args[i].TrimStart('-'), args[i + 1]);
                    shell.Invoke();
                }
            }
            return 0;
        }
        catch (Exception error)
        {
            MessageBox.Show(error.Message, "PhotoImport konnte nicht starten", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
        finally { GC.KeepAlive(single); }
    }
}