using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Konsole
{
    /// <summary>
    /// Erkennt, welches Steam-Spiel gerade laeuft, und holt dessen Fenster nach vorne (wie der Wechsler einer Konsole).
    /// Liest nur den Pfad der Programme (wie der Task-Manager), greift nie in ein Spiel ein.
    /// </summary>
    public static class Running
    {
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        const uint QueryLimited = 0x1000;

        /// <summary>Steam-AppID des laufenden Spiels, sonst null.</summary>
        public static string SteamAppId()
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
                var v = k?.GetValue("RunningAppID");
                int id = v is int i ? i : 0;
                return id > 0 ? id.ToString() : null;
            }
            catch { return null; }
        }

        static string ImagePath(Process p)
        {
            var h = OpenProcess(QueryLimited, false, p.Id);
            if (h == IntPtr.Zero) return null;
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString() : null;
            }
            finally { CloseHandle(h); }
        }

        /// <summary>Hauptfenster-Prozess eines Spiels anhand seines Installationsordners.</summary>
        public static Process FindWindowProcess(Item it)
        {
            if (string.IsNullOrEmpty(it?.InstallDir)) return null;
            var dir = Path.GetFullPath(it.InstallDir).TrimEnd('\\') + "\\";
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.MainWindowHandle == IntPtr.Zero) continue;
                    var path = ImagePath(p);
                    if (path != null && path.StartsWith(dir, StringComparison.OrdinalIgnoreCase)) return p;
                }
                catch { }
            }
            return null;
        }

        public static bool BringToFront(Item it)
        {
            var p = FindWindowProcess(it);
            if (p == null) return false;
            var h = p.MainWindowHandle;
            if (IsIconic(h)) ShowWindow(h, 9);   // wiederherstellen
            return SetForegroundWindow(h);
        }

        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

        /// <summary>
        /// Holt ein eigenes Fenster nach vorne, auch wenn Windows das Hintergrund-Programmen normalerweise verweigert
        /// (kurzer Alt-Tastendruck gibt die Erlaubnis dafuer).
        /// </summary>
        public static void ForceForeground(IntPtr h)
        {
            if (IsIconic(h)) ShowWindow(h, 9);
            keybd_event(0x12, 0, 0, UIntPtr.Zero);         // Alt druecken
            SetForegroundWindow(h);
            keybd_event(0x12, 0, 0x0002, UIntPtr.Zero);    // Alt loslassen
        }

        static readonly System.Collections.Generic.HashSet<string> LauncherProcesses = new(StringComparer.OrdinalIgnoreCase)
        {
            "steam", "steamwebhelper", "steamservice", "EpicGamesLauncher", "EpicWebHelper", "EpicOnlineServicesHost", "EpicOnlineServicesUserHelper",
            "GalaxyClient", "GalaxyClientService", "Battle.net", "EADesktop", "EABackgroundService", "EALocalHostSvc",
            "upc", "UbisoftConnect", "UplayWebCore", "RockstarService", "SocialClubHelper", "Monolith", "WinCon",
        };

        /// <summary>Alle Prozesse aus dem Installationsordner eines Spiels.</summary>
        static System.Collections.Generic.List<Process> GameProcesses(Item it)
        {
            var list = new System.Collections.Generic.List<Process>();
            if (string.IsNullOrEmpty(it?.InstallDir)) return list;
            var dir = Path.GetFullPath(it.InstallDir).TrimEnd('\\') + "\\";
            // Sicherheitsnetz: nie ein ganzes Laufwerk oder einen Sammelordner wie "Program Files" als Spielordner nehmen
            if (dir.Split('\\', StringSplitOptions.RemoveEmptyEntries).Length < 3) return list;
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (LauncherProcesses.Contains(p.ProcessName)) continue;   // Launcher und ihre Helfer nie mitbeenden
                    var path = ImagePath(p);
                    if (path != null && path.StartsWith(dir, StringComparison.OrdinalIgnoreCase)) list.Add(p);
                }
                catch { }
            }
            return list;
        }

        /// <summary>
        /// Spiel beenden: erst hoeflich (wie Alt+F4), und wenn es nach einigen Sekunden noch laeuft, hart.
        /// true, wenn danach nichts mehr aus dem Spielordner laeuft.
        /// </summary>
        public static async System.Threading.Tasks.Task<bool> QuitGame(Item it, int graceMs = 6000)
        {
            foreach (var p in GameProcesses(it)) try { p.CloseMainWindow(); } catch { }
            for (int t = 0; t < graceMs; t += 250)
            {
                await System.Threading.Tasks.Task.Delay(250);
                if (GameProcesses(it).Count == 0) return true;
            }
            foreach (var p in GameProcesses(it))
            {
                try { p.Kill(true); Log.Write($"Spiel hart beendet: {p.ProcessName}"); } catch (Exception e) { Log.Write("Beenden: " + e.Message); }
            }
            for (int t = 0; t < 4000; t += 250)
            {
                await System.Threading.Tasks.Task.Delay(250);
                if (GameProcesses(it).Count == 0) return true;
            }
            return false;
        }

        /// <summary>Bittet das Spiel, sich zu schliessen (wie Alt+F4). Kein hartes Beenden.</summary>
        public static bool CloseGame(Item it)
        {
            var p = FindWindowProcess(it);
            return p != null && p.CloseMainWindow();
        }
    }
}
