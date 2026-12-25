using System;
using System.Collections.Generic;
using System.Linq;

namespace Konsole
{
    /// <summary>Systemeinstellungen in Monolith: Bildschirm (Aufloesung, Bildrate, HDR), WLAN und Bluetooth.</summary>
    public partial class MainWindow
    {
        string wifiName;          // verbundenes WLAN (im Hintergrund gelesen)
        bool wifiChecked, hasWifi;
        int btConnected = -1;

        void AddSystemCategories()
        {
            // ---------------------------------------------------------------- Bildschirm
            // eine Kategorie, damit die Liste links auf den Bildschirm passt
            var disp = Cat("Bildschirm & Netzwerk", U.IcScreen, "Auflösung, Bildrate und HDR, WLAN und Bluetooth-Geräte wie Controller oder Kopfhörer.");
            var net = disp;
            ActionRow(disp, "Auflösung", "Nach einer Änderung fragt Monolith, ob alles passt. Ohne Antwort geht es nach 15 Sekunden zurück.",
                () => { var m = Display.Current(); return m == null ? "–" : $"{m.Width} × {m.Height}"; }, () =>
                {
                    var cur = Display.Current();
                    if (cur == null) return;
                    var modes = Display.Modes();
                    var res = modes.Select(m => (m.Width, m.Height)).Distinct().OrderByDescending(r => r.Width * r.Height).Take(8).ToList();
                    var e = res.Select(r => ($"{r.Width} × {r.Height}", r.Width == cur.Width && r.Height == cur.Height, (System.Action)(() =>
                    {
                        // gleiche Bildrate behalten, wenn moeglich, sonst die hoechste
                        var hz = modes.Where(m => m.Width == r.Width && m.Height == r.Height).Select(m => m.Hz).DefaultIfEmpty(60).ToList();
                        var target = new Display.Mode(r.Width, r.Height, hz.Contains(cur.Hz) ? cur.Hz : hz.Max());
                        ApplyDisplayMode(cur, target);
                    }))).ToList();
                    ShowPopup("Auflösung", e, OptX + OptW - 560, ListY + 80, Math.Max(0, res.FindIndex(r => r.Width == cur.Width && r.Height == cur.Height)));
                });
            ActionRow(disp, "Bildrate", "Wie oft der Bildschirm pro Sekunde neu zeichnet. Mehr Hz wirkt flüssiger.",
                () => { var m = Display.Current(); return m == null ? "–" : $"{m.Hz} Hz"; }, () =>
                {
                    var cur = Display.Current();
                    if (cur == null) return;
                    var hz = Display.Modes().Where(m => m.Width == cur.Width && m.Height == cur.Height).Select(m => m.Hz).Distinct().OrderByDescending(h => h).ToList();
                    var e = hz.Select(h => ($"{h} Hz", h == cur.Hz, (System.Action)(() => ApplyDisplayMode(cur, new Display.Mode(cur.Width, cur.Height, h))))).ToList();
                    ShowPopup("Bildrate", e, OptX + OptW - 560, ListY + 80 + 82, Math.Max(0, hz.IndexOf(cur.Hz)));
                });
            ActionRow(disp, "HDR", "Kräftigere Farben und Helligkeit in Spielen, die HDR können. Nur bei Bildschirmen mit HDR.",
                () => Display.HdrState() switch { true => "An", false => "Aus", null => "Nicht unterstützt" }, () =>
                {
                    var hdr = Display.HdrState();
                    if (hdr == null) { ShowToast("Dieser Bildschirm unterstützt kein HDR."); return; }
                    if (!Display.SetHdr(!hdr.Value)) { ShowToast("HDR konnte nicht umgestellt werden."); return; }
                    Delay(800, UpdateSettingsFocus);
                    Confirm("Bildschirm beibehalten?", "Ist alles gut zu sehen? Ohne Antwort geht es in 15 Sekunden zurück.", "Beibehalten", () => displayKept = true, "Zurücksetzen",
                        () => { displayKept = true; Display.SetHdr(hdr.Value); Delay(800, UpdateSettingsFocus); });
                    StartDisplayRevert(() => Display.SetHdr(hdr.Value));
                });

            // ---------------------------------------------------------------- Netzwerk
            ActionRow(net, "WLAN", "Mit einem WLAN verbinden. Das Passwort geht direkt an Windows, Monolith speichert es nicht.",
                () => !wifiChecked ? "…" : !hasWifi ? "Kein WLAN-Adapter" : wifiName ?? "Nicht verbunden", ShowWifiMenu);
            ActionRow(net, "Bluetooth-Geräte", "Gekoppelte Geräte ansehen, entfernen oder ein neues koppeln (Controller, Kopfhörer, Lautsprecher).",
                () => btConnected < 0 ? "…" : btConnected == 0 ? "Keins verbunden" : $"{btConnected} verbunden", ShowBluetoothMenu);
            RefreshNetworkInfo();
        }

        async void RefreshNetworkInfo()
        {
            hasWifi = await Network.HasWifi();
            wifiName = hasWifi ? await Network.ConnectedWifi() : null;
            wifiChecked = true;
            btConnected = (await Network.Devices(true)).Count(d => d.Connected);
            if (screen == Screen.Settings) UpdateSettingsFocus();
        }

        // ---------------------------------------------------------------- Bildschirm aendern mit Sicherheitsfrage

        bool displayKept;

        void ApplyDisplayMode(Display.Mode old, Display.Mode target)
        {
            if (target == old) return;
            if (!Display.Set(target)) { ShowToast("Dieser Modus wird nicht unterstützt."); return; }
            Delay(800, UpdateSettingsFocus);
            Confirm("Bildschirm beibehalten?", "Ist alles gut zu sehen? Ohne Antwort geht es in 15 Sekunden zurück.", "Beibehalten", () => displayKept = true, "Zurücksetzen",
                () => { displayKept = true; Display.Set(old); Delay(800, UpdateSettingsFocus); });
            StartDisplayRevert(() => Display.Set(old));
        }

        /// <summary>Wie an der Konsole: bleibt der Bildschirm schwarz und niemand bestaetigt, automatisch zurueck.</summary>
        void StartDisplayRevert(System.Action revert)
        {
            displayKept = false;
            Delay(15000, () =>
            {
                if (displayKept) return;
                displayKept = true;
                if (dialogOpen) CloseDialog();
                revert();
                ShowToast("Bildschirm wurde zurückgesetzt.");
                Delay(800, UpdateSettingsFocus);
            });
        }

        // ---------------------------------------------------------------- WLAN

        async void ShowWifiMenu()
        {
            if (!hasWifi) { ShowToast("Dieser PC hat keinen WLAN-Adapter oder Windows erlaubt den Zugriff nicht."); return; }
            ShowToast("Suche WLANs …");
            var list = await Network.ScanWifi();
            if (screen != Screen.Settings) return;
            if (list.Count == 0) { ShowToast("Keine WLANs gefunden. In Windows muss der Standortzugriff für Apps an sein, damit nach WLANs gesucht werden kann."); return; }
            var e = list.Select(w => ($"{w.Ssid}   ·   {Bars(w.Bars)}{(w.Secured ? "   ·   🔒" : "")}", w.Ssid == wifiName, (System.Action)(() => ConnectWifi(w)))).ToList();
            ShowPopup("WLAN", e, OptX + OptW - 560, ListY + 80, 0);
        }

        static string Bars(int n) => new string('▮', Math.Clamp(n, 0, 4)) + new string('▯', 4 - Math.Clamp(n, 0, 4));

        async void ConnectWifi(Network.Wifi w)
        {
            ShowToast($"Verbinde mit {w.Ssid} …");
            // zuerst ohne Passwort: bekannte Netze hat Windows gespeichert
            var msg = await Network.Connect(w, null);
            if (msg == null) { ShowToast($"Verbunden mit {w.Ssid}"); RefreshNetworkInfo(); return; }
            if (!w.Secured) { ShowToast(msg); return; }
            OpenEntry($"WLAN-Passwort für {w.Ssid}", "", true, pw =>
            {
                if (pw.Length == 0) { EntryReject("Bitte gib das Passwort ein."); return false; }
                Delay(100, async () =>
                {
                    ShowToast($"Verbinde mit {w.Ssid} …");
                    var m = await Network.Connect(w, pw);
                    ShowToast(m ?? $"Verbunden mit {w.Ssid}");
                    RefreshNetworkInfo();
                });
                return true;
            });
        }

        // ---------------------------------------------------------------- Bluetooth

        async void ShowBluetoothMenu()
        {
            var paired = await Network.Devices(true);
            if (screen != Screen.Settings) return;
            var e = paired.Take(8).Select(d => ($"{d.Name}{(d.Connected ? "   ·   verbunden" : "")}", d.Connected, (System.Action)(() =>
                Confirm(d.Name, "Dieses Gerät entfernen? Danach muss es neu gekoppelt werden.", "Entfernen", async () =>
                {
                    ShowToast(await Network.Unpair(d) ? $"{d.Name} entfernt" : "Entfernen hat nicht geklappt.");
                    RefreshNetworkInfo();
                })))).ToList();
            e.Add(("Neues Gerät koppeln …", false, PairNewDevice));
            ShowPopup("Bluetooth-Geräte", e, OptX + OptW - 560, ListY + 80 + 82, 0);
        }

        async void PairNewDevice()
        {
            ShowToast("Suche Geräte … Bring dein Gerät jetzt in den Kopplungsmodus.");
            var found = await Network.Devices(false);
            if (found.Count == 0) { await System.Threading.Tasks.Task.Delay(4000); found = await Network.Devices(false); }   // Suche braucht manchmal etwas
            if (screen != Screen.Settings) return;
            if (found.Count == 0) { ShowToast("Kein Gerät gefunden. Ist es im Kopplungsmodus und in der Nähe?"); return; }
            var e = found.Take(9).Select(d => (d.Name, false, (System.Action)(async () =>
            {
                ShowToast($"Kopple {d.Name} …");
                var msg = await Network.Pair(d, pin => Dispatcher.Invoke(() => ShowToast($"Code am Gerät: {pin}")));
                ShowToast(msg ?? $"{d.Name} ist gekoppelt");
                RefreshNetworkInfo();
            }))).ToList();
            ShowPopup("Neues Gerät koppeln", e, OptX + OptW - 560, ListY + 80 + 82, 0);
        }
    }
}
