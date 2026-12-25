using System;
using Microsoft.Win32;

namespace Konsole
{
    /// <summary>Eintrag unter HKCU\...\Run, damit Monolith nach dem Anmelden startet. Nur fuer den eigenen Benutzer.</summary>
    public static class Autostart
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "Monolith";

        public static bool Enabled
        {
            get
            {
                try { using var k = Registry.CurrentUser.OpenSubKey(Key); return k?.GetValue(Name) is string; }
                catch { return false; }
            }
        }

        public static void Set(bool on)
        {
            try
            {
                using var k = Registry.CurrentUser.CreateSubKey(Key);
                if (on) k.SetValue(Name, $"\"{Environment.ProcessPath}\"");
                else k.DeleteValue(Name, false);
            }
            catch (Exception e) { Log.Write("Autostart: " + e.Message); }
        }

    }
}
