using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Konsole
{
    /// <summary>
    /// Steam-Konten, die auf diesem PC gespeichert sind (Steam\config\loginusers.vdf), und Wechsel zwischen ihnen.
    /// Gewechselt wird wie bei Steams eigenem Kontowechsel: gemerktes Anmeldekonto setzen und Steam neu starten.
    /// Monolith liest oder speichert dabei nie Passwoerter.
    /// </summary>
    public static class SteamAccounts
    {
        public sealed record Account(string SteamId64, string AccountId, string AccountName, string PersonaName, bool Remembered)
        {
            public string Label => string.IsNullOrWhiteSpace(PersonaName) ? AccountName : $"{PersonaName} ({AccountName})";
        }

        const ulong SteamIdBase = 76561197960265728UL;

        public static List<Account> List()
        {
            var list = new List<Account>();
            try
            {
                if (Library.SteamRoot == null) return list;
                var file = Path.Combine(Library.SteamRoot, "config", "loginusers.vdf");
                if (!File.Exists(file)) return list;
                if (Vdf.Get(Vdf.Parse(File.ReadAllText(file)), "users") is not Dictionary<string, object> users) return list;
                foreach (var (id64, v) in users)
                {
                    if (v is not Dictionary<string, object> d || !ulong.TryParse(id64, out var n) || n < SteamIdBase) continue;
                    list.Add(new Account(id64, (n - SteamIdBase).ToString(), Vdf.Get(d, "AccountName") as string ?? "",
                        Vdf.Get(d, "PersonaName") as string ?? "", (Vdf.Get(d, "RememberPassword") as string) == "1"));
                }
            }
            catch (Exception e) { Log.Write("Steam-Konten: " + e.Message); }
            return list;
        }

        /// <summary>Konto-ID des gerade in Steam angemeldeten Kontos, sonst null.</summary>
        public static string ActiveAccountId()
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\ActiveProcess");
                return k?.GetValue("ActiveUser") is int id && id != 0 ? id.ToString() : null;
            }
            catch { return null; }
        }

        static string SteamExe => Library.SteamRoot == null ? null : Path.Combine(Library.SteamRoot, "steam.exe");

        static async Task ShutdownSteam()
        {
            if (!Process.GetProcessesByName("steam").Any()) return;
            Process.Start(new ProcessStartInfo(SteamExe, "-shutdown") { UseShellExecute = false, CreateNoWindow = true });
            for (int i = 0; i < 40 && Process.GetProcessesByName("steam").Any(); i++) await Task.Delay(500);
        }

        /// <summary>Steam unsichtbar neu starten (z. B. damit es neue appmanifest-Dateien einliest). false = ging nicht.</summary>
        public static async Task<bool> RestartSilently()
        {
            if (SteamExe == null || !File.Exists(SteamExe)) return false;
            await ShutdownSteam();
            if (Process.GetProcessesByName("steam").Any()) return false;   // laesst sich nicht beenden
            Process.Start(new ProcessStartInfo(SteamExe, "-silent") { UseShellExecute = false });
            return true;
        }

        /// <summary>Steam auf dieses Konto umstellen. Gibt eine Meldung fuer den Benutzer zurueck.</summary>
        public static async Task<string> SwitchTo(Account a)
        {
            if (SteamExe == null || !File.Exists(SteamExe)) return "Steam ist nicht installiert.";
            if (ActiveAccountId() == a.AccountId) return null;   // schon angemeldet
            if (Running.SteamAppId() != null) return "Steam-Konto nicht gewechselt, weil gerade ein Spiel läuft.";
            try
            {
                await ShutdownSteam();
                using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Valve\Steam"))
                {
                    k.SetValue("AutoLoginUser", a.AccountName);
                    k.SetValue("RememberPassword", 1, RegistryValueKind.DWord);
                }
                Process.Start(new ProcessStartInfo(SteamExe, "-silent") { UseShellExecute = false });
                Log.Write($"Steam auf Konto {a.AccountId} umgestellt");
                return a.Remembered ? $"Steam wird mit {a.Label} gestartet" : $"Steam braucht für {a.Label} einmal das Passwort (im Steam-Fenster)";
            }
            catch (Exception e) { Log.Write("Steam-Wechsel: " + e.Message); return "Steam-Konto konnte nicht gewechselt werden."; }
        }

        /// <summary>Steam mit leerem Anmeldefenster starten, um ein weiteres Konto hinzuzufuegen.</summary>
        public static async Task<string> AddAccount()
        {
            if (SteamExe == null || !File.Exists(SteamExe)) return "Steam ist nicht installiert.";
            if (Running.SteamAppId() != null) return "Erst das laufende Spiel beenden.";
            try
            {
                await ShutdownSteam();
                using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Valve\Steam")) k.SetValue("AutoLoginUser", "");
                Process.Start(new ProcessStartInfo(SteamExe) { UseShellExecute = false });
                return "Melde dich im Steam-Fenster mit dem neuen Konto an und kreuze „Angemeldet bleiben“ an.";
            }
            catch (Exception e) { Log.Write("Steam-Konto hinzufügen: " + e.Message); return "Steam konnte nicht gestartet werden."; }
        }
    }
}
