using System;

namespace Konsole
{
    /// <summary>Hinweise, wenn Controller verbunden oder getrennt werden, mit Spielernummer (wichtig fuer Couch-Koop).</summary>
    public partial class MainWindow
    {
        bool controllerWatchReady;

        void StartControllerWatch()
        {
            pad.SlotChanged += (slot, on) =>
            {
                // beim Start meldet jeder schon verbundene Controller sich einmal: das nicht anzeigen
                if (!controllerWatchReady) return;
                Notify(on ? $"Controller verbunden   ·   Spieler {slot + 1}" : $"Controller getrennt   ·   Spieler {slot + 1}", IsActive, on ? "toast" : "edge");
                if (on && S.Vibration) pad.Tick(clock.Elapsed.TotalSeconds, 0.35, 0.08);   // kurzes "Hallo" am neuen Controller
            };
            Delay(4000, () => controllerWatchReady = true);
        }
    }
}
