using System;
using System.Runtime.InteropServices;

namespace Konsole
{
    /// <summary>Freunde, Clips und Ruhemodus.</summary>
    public partial class MainWindow
    {
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll", EntryPoint = "keybd_event")] static extern void KeyEvent(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll", EntryPoint = "mouse_event")] static extern void MouseEvent(uint flags, int dx, int dy, int data, UIntPtr extra);

        // ---------------------------------------------------------------- Clips

        double lastClip = -10;

        /// <summary>
        /// Clip der letzten Sekunden ueber die Aufnahme, die in Windows eingebaut ist (Xbox Game Bar,
        /// "Letzte 30 Sekunden aufnehmen" = Win+Alt+G). Dafuer muss in Windows unter Spielen → Aufnahmen
        /// "Aufzeichnen, was passiert ist" eingeschaltet sein. Gespeichert wird unter Videos\Aufnahmen.
        /// </summary>
        /// <summary>
        /// Hintergrundaufnahme von Windows ("Aufzeichnen, was passiert ist"): dieselben Schalter wie in den
        /// Windows-Einstellungen unter Spielen › Aufnahmen, nur fuer diesen Benutzer.
        /// </summary>
        static bool BackgroundCapture
        {
            get
            {
                try
                {
                    using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\GameDVR");
                    return k?.GetValue("HistoricalCaptureEnabled") is int h && h == 1 && (k.GetValue("AppCaptureEnabled") is not int a || a == 1);
                }
                catch { return false; }
            }
            set
            {
                try
                {
                    using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\GameDVR"))
                    {
                        k.SetValue("HistoricalCaptureEnabled", value ? 1 : 0, Microsoft.Win32.RegistryValueKind.DWord);
                        if (value) k.SetValue("AppCaptureEnabled", 1, Microsoft.Win32.RegistryValueKind.DWord);
                    }
                    if (value) using (var g = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"System\GameConfigStore")) g.SetValue("GameDVR_Enabled", 1, Microsoft.Win32.RegistryValueKind.DWord);
                    Log.Write("Hintergrundaufnahme " + (value ? "an" : "aus"));
                }
                catch (Exception e) { Log.Write("Hintergrundaufnahme: " + e.Message); }
            }
        }

        void TakeClip()
        {
            double now = clock.Elapsed.TotalSeconds;
            if (now - lastClip < 3) return;
            lastClip = now;
            if (!BackgroundCapture)
            {
                audio.Play("edge");
                Notify("Für Clips zuerst die Hintergrundaufnahme einschalten: Einstellungen › System › Hintergrundaufnahme.", true);
                return;
            }
            const byte Win = 0x5B, Alt = 0x12, G = 0x47; const uint Up = 2;
            KeyEvent(Win, 0, 0, UIntPtr.Zero); KeyEvent(Alt, 0, 0, UIntPtr.Zero); KeyEvent(G, 0, 0, UIntPtr.Zero);
            KeyEvent(G, 0, Up, UIntPtr.Zero); KeyEvent(Alt, 0, Up, UIntPtr.Zero); KeyEvent(Win, 0, Up, UIntPtr.Zero);
            audio.Play("capture");
            if (S.Vibration) pad.Rumble(now, 0.35, 0.12);
            Notify("Clip der letzten 30 Sekunden wird gespeichert. Du findest ihn in der Medien-Galerie.", IsActive, "toast");
            Log.Write("Clip");
        }

        // ---------------------------------------------------------------- Ruhemodus

        bool resting;

        /// <summary>
        /// Ruhemodus wie bei der Konsole: Bildschirm aus, Ton aus, aber der PC laeuft weiter (Downloads gehen weiter).
        /// Jede Controller-Taste weckt wieder auf.
        /// </summary>
        void EnterRest()
        {
            if (resting) return;
            resting = true;
            if (ccOpen) CloseCc();
            audio.Play("close");
            Log.Write("Ruhemodus");
            Delay(700, () =>
            {
                if (!resting) return;
                audio.SetPaused(true);
                PostMessage((IntPtr)0xFFFF, 0x0112, (IntPtr)0xF170, (IntPtr)2);   // alle Bildschirme aus
            });
        }

        void ExitRest()
        {
            if (!resting) return;
            resting = false;
            // Bildschirm wieder an: eine winzige Mausbewegung weckt ihn zuverlaessig
            MouseEvent(0x0001, 1, 0, 0, UIntPtr.Zero);
            MouseEvent(0x0001, -1, 0, 0, UIntPtr.Zero);
            audio.SetPaused(!IsActive);
            Delay(400, () => audio.Play("login"));
            if (downloads.Count > 0) Delay(1200, () => ShowToast($"{downloads.Count} Downloads laufen"));
        }
    }
}
