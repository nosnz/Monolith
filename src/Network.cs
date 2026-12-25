using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.WiFi;
using Windows.Security.Credentials;

namespace Konsole
{
    /// <summary>
    /// WLAN und Bluetooth ueber die Windows-Geraeteschnittstellen (wie in den Windows-Einstellungen).
    /// Monolith speichert keine WLAN-Passwoerter; die gibt es direkt an Windows weiter, das sie wie immer merkt.
    /// </summary>
    public static class Network
    {
        public sealed record Wifi(string Ssid, int Bars, bool Secured, WiFiAvailableNetwork Raw);

        static WiFiAdapter adapter;

        static async Task<WiFiAdapter> Adapter()
        {
            if (adapter != null) return adapter;
            var access = await WiFiAdapter.RequestAccessAsync();
            if (access != WiFiAccessStatus.Allowed) { Log.Write("WLAN-Zugriff: " + access); return null; }
            var list = await WiFiAdapter.FindAllAdaptersAsync();
            return adapter = list.FirstOrDefault();
        }

        /// <summary>Name des verbundenen WLANs, null wenn keins (oder kein WLAN-Adapter).</summary>
        public static async Task<string> ConnectedWifi()
        {
            try
            {
                var a = await Adapter();
                if (a == null) return null;
                var p = await a.NetworkAdapter.GetConnectedProfileAsync();
                return p?.ProfileName;
            }
            catch (Exception e) { Log.Write("WLAN: " + e.Message); return null; }
        }

        public static async Task<bool> HasWifi() { try { return await Adapter() != null; } catch { return false; } }

        public static async Task<List<Wifi>> ScanWifi()
        {
            var a = await Adapter();
            if (a == null) return new List<Wifi>();
            try { await a.ScanAsync(); } catch (Exception e) { Log.Write("WLAN-Suche: " + e.Message); }
            return a.NetworkReport.AvailableNetworks
                .Where(n => !string.IsNullOrWhiteSpace(n.Ssid))
                .GroupBy(n => n.Ssid).Select(g => g.OrderByDescending(n => n.SignalBars).First())
                .OrderByDescending(n => n.SignalBars)
                .Select(n => new Wifi(n.Ssid, n.SignalBars, n.SecuritySettings.NetworkAuthenticationType != Windows.Networking.Connectivity.NetworkAuthenticationType.Open80211, n))
                .Take(12).ToList();
        }

        /// <summary>Verbinden. password null = gespeichertes Profil bzw. offenes Netz. Liefert eine Meldung, null bei Erfolg.</summary>
        public static async Task<string> Connect(Wifi w, string password)
        {
            try
            {
                var a = await Adapter();
                if (a == null) return "Kein WLAN-Adapter gefunden.";
                var r = password == null
                    ? await a.ConnectAsync(w.Raw, WiFiReconnectionKind.Automatic)
                    : await a.ConnectAsync(w.Raw, WiFiReconnectionKind.Automatic, new PasswordCredential { Password = password });
                return r.ConnectionStatus switch
                {
                    WiFiConnectionStatus.Success => null,
                    WiFiConnectionStatus.InvalidCredential => "Falsches WLAN-Passwort.",
                    WiFiConnectionStatus.Timeout => "Keine Antwort vom WLAN.",
                    _ => "Verbindung nicht möglich.",
                };
            }
            catch (Exception e) { Log.Write("WLAN verbinden: " + e.Message); return "Verbindung nicht möglich."; }
        }

        // ---------------------------------------------------------------- Bluetooth

        public sealed record Bt(string Id, string Name, bool Paired, bool Connected);

        static string Selector(bool paired) =>
            $"({BluetoothDevice.GetDeviceSelectorFromPairingState(paired)}) OR ({BluetoothLEDevice.GetDeviceSelectorFromPairingState(paired)})";

        public static async Task<List<Bt>> Devices(bool paired)
        {
            var list = new List<Bt>();
            try
            {
                var props = new[] { "System.Devices.Aep.IsConnected" };
                var found = await DeviceInformation.FindAllAsync(Selector(paired), props, DeviceInformationKind.AssociationEndpoint);
                foreach (var d in found)
                {
                    if (string.IsNullOrWhiteSpace(d.Name)) continue;
                    bool conn = d.Properties.TryGetValue("System.Devices.Aep.IsConnected", out var c) && c is bool b && b;
                    if (list.Any(x => x.Name == d.Name && x.Connected == conn)) continue;
                    list.Add(new Bt(d.Id, d.Name, d.Pairing.IsPaired, conn));
                }
            }
            catch (Exception e) { Log.Write("Bluetooth: " + e.Message); }
            return list.OrderByDescending(x => x.Connected).ThenBy(x => x.Name).ToList();
        }

        /// <summary>Koppeln. Fragt das Geraet nach einer PIN-Bestaetigung, wird sie angenommen (wie "Verbinden" in Windows).</summary>
        public static async Task<string> Pair(Bt dev, Action<string> showPin)
        {
            try
            {
                var d = await DeviceInformation.CreateFromIdAsync(dev.Id);
                var custom = d.Pairing.Custom;
                custom.PairingRequested += (_, e) =>
                {
                    if (e.PairingKind is DevicePairingKinds.DisplayPin or DevicePairingKinds.ConfirmPinMatch) showPin?.Invoke(e.Pin);
                    e.Accept();
                };
                var r = await custom.PairAsync(DevicePairingKinds.ConfirmOnly | DevicePairingKinds.DisplayPin | DevicePairingKinds.ConfirmPinMatch);
                return r.Status is DevicePairingResultStatus.Paired or DevicePairingResultStatus.AlreadyPaired ? null : "Koppeln hat nicht geklappt. Ist das Gerät im Kopplungsmodus?";
            }
            catch (Exception e) { Log.Write("Bluetooth koppeln: " + e.Message); return "Koppeln hat nicht geklappt."; }
        }

        public static async Task<bool> Unpair(Bt dev)
        {
            try
            {
                var d = await DeviceInformation.CreateFromIdAsync(dev.Id);
                var r = await d.Pairing.UnpairAsync();
                return r.Status == DeviceUnpairingResultStatus.Unpaired;
            }
            catch (Exception e) { Log.Write("Bluetooth entfernen: " + e.Message); return false; }
        }
    }
}
