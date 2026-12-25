using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;

namespace Konsole
{
    /// <summary>
    /// Gekaufte Steam-Spiele: Steam verraet die eigene Bibliothek nur angemeldet. Dafuer nutzt Monolith die Steam-Anmeldung
    /// aus seinem eingebauten Browser (pro Profil) und fragt dieselbe Liste ab, die auch der Steam-Shop im Browser benutzt.
    /// Die Anmeldung bleibt im Browser des Profils; Monolith speichert sie nicht.
    /// </summary>
    public partial class MainWindow
    {
        HashSet<string> ownedApps;          // null = unbekannt (nicht angemeldet)
        string ownedForProfile;

        async Task<HashSet<string>> LoadOwnedApps()
        {
            var key = currentProfile?.Id ?? "guest";
            if (ownedApps != null && ownedForProfile == key) return ownedApps;
            try
            {
                var env = await WebEnv();
                var ctrl = await env.CreateCoreWebView2ControllerAsync(new WindowInteropHelper(this).Handle);
                ctrl.IsVisible = false;
                var cookies = await ctrl.CoreWebView2.CookieManager.GetCookiesAsync("https://store.steampowered.com");
                ctrl.Close();
                if (!cookies.Any(c => c.Name == "steamLoginSecure")) return null;   // nicht angemeldet
                var req = new HttpRequestMessage(HttpMethod.Get, $"https://store.steampowered.com/dynamicstore/userdata/?t={DateTime.UtcNow.Ticks}");
                req.Headers.Add("Cookie", string.Join("; ", cookies.Select(c => $"{c.Name}={c.Value}")));
                using var res = await StoreHttp.SendAsync(req);
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
                var set = new HashSet<string>();
                if (doc.RootElement.TryGetProperty("rgOwnedApps", out var arr))
                    foreach (var x in arr.EnumerateArray()) set.Add(x.GetInt32().ToString());
                if (set.Count == 0) return null;   // Antwort ohne Spiele = Anmeldung abgelaufen
                ownedApps = set; ownedForProfile = key;
                return set;
            }
            catch (Exception e) { Log.Write("Gekaufte Spiele: " + e.Message); return null; }
        }

        /// <summary>
        /// Eigene Spiele direkt vom Steam-Programm auf diesem PC (laeuft angemeldet im Hintergrund):
        /// Steam legt fuer jedes Spiel der Bibliothek Bilder in appcache\librarycache ab. Ist man zusaetzlich im
        /// Monolith-Browser bei Steam angemeldet, kommt dessen genaue Liste dazu. Keine Anmeldung in Monolith noetig.
        /// </summary>
        static HashSet<string> LocalLibraryIds()
        {
            var set = new HashSet<string>();
            try
            {
                if (Library.SteamRoot == null) return set;
                var dir = Path.Combine(Library.SteamRoot, "appcache", "librarycache");
                if (Directory.Exists(dir))
                    foreach (var d in Directory.EnumerateDirectories(dir))
                    {
                        var n = Path.GetFileName(d);
                        if (n.All(char.IsDigit)) set.Add(n);
                    }
            }
            catch (Exception e) { Log.Write("Steam-Bibliothek: " + e.Message); }
            return set;
        }

        /// <summary>Namen vieler Spiele auf einmal ueber Steams oeffentliche Store-Schnittstelle (ohne Schluessel); nur Spiele.</summary>
        async Task<Dictionary<string, string>> GameNames(IEnumerable<string> ids)
        {
            var lang = L.Code == "en" ? "english" : "german";
            var country = StoreCountry();
            // Abschnitte gleichzeitig abfragen (grosse Bibliotheken laden so deutlich schneller)
            var parts = await Task.WhenAll(ids.Where(i => int.TryParse(i, out _)).Chunk(100).Select(async batch =>
            {
                var part = new List<(string, string)>();
                try
                {
                    var input = JsonSerializer.Serialize(new { ids = batch.Select(i => new { appid = int.Parse(i) }), context = new { language = lang, country_code = country } });
                    var json = await StoreHttp.GetStringAsync("https://api.steampowered.com/IStoreBrowseService/GetItems/v1?input_json=" + Uri.EscapeDataString(input));
                    using var doc = JsonDocument.Parse(json);
                    if (!doc.RootElement.GetProperty("response").TryGetProperty("store_items", out var arr)) return part;
                    foreach (var x in arr.EnumerateArray())
                    {
                        // type 0 = Spiel (keine Programme, DLCs oder Soundtracks)
                        if (!x.TryGetProperty("appid", out var a) || !x.TryGetProperty("name", out var n)) continue;
                        if (x.TryGetProperty("type", out var t) && t.GetInt32() != 0) continue;
                        if (string.IsNullOrWhiteSpace(n.GetString())) continue;   // Eintraege ohne Namen (nicht mehr im Store) weglassen
                        part.Add((a.GetInt32().ToString(), n.GetString()));
                    }
                }
                catch (Exception e) { Log.Write("Spielnamen: " + e.Message); }
                return part;
            }));
            var names = new Dictionary<string, string>();
            foreach (var (id, name) in parts.SelectMany(p => p)) names[id] = name;
            return names;
        }

        /// <summary>Reihe "Im Besitz": alle Spiele der Steam-Bibliothek, installierte markiert.</summary>
        async Task<StoreRow> OwnedRow()
        {
            var row = new StoreRow { Title = "Im Besitz" };
            var ids = LocalLibraryIds();
            var web = await LoadOwnedApps();               // genauer, falls im Browser angemeldet (optional)
            if (web != null) ids.UnionWith(web);
            var installedItems = items.Where(i => i.Source == Source.Steam && i.AppId != null).GroupBy(i => i.AppId).ToDictionary(g => g.Key, g => g.First().Name);
            ids.UnionWith(installedItems.Keys);
            if (ids.Count == 0)
            {
                row.Games.Add(new StoreGame("login", "Bei Steam anmelden", 0, -1, -1, "", null));
                return row;
            }
            var names = await GameNames(ids);
            foreach (var (id, name) in installedItems) names.TryAdd(id, name);   // installierte kennt Monolith sowieso
            ownedApps = new HashSet<string>(names.Keys); ownedForProfile = currentProfile?.Id ?? "guest";   // fuer Kaufen/Installieren auf der Spielseite
            Log.Write($"Im Besitz: {names.Count} Spiele ({ids.Count} Einträge)");
            foreach (var (id, name) in names.OrderBy(g => g.Value, StringComparer.CurrentCultureIgnoreCase))
                row.Games.Add(new StoreGame(id, name, 0, -1, installedItems.ContainsKey(id) ? 1 : -1, "", HeaderUrl(id)));   // Original 1 = installiert
            return row.Games.Count > 0 ? row : null;
        }

        bool IsOwnedRowGame(StoreGame g) => g.Final == -1;   // Kennzeichen fuer Karten aus "Im Besitz"
        static bool IsInstalledOwned(StoreGame g) => g.Final == -1 && g.Original == 1;

        // ---------------------------------------------------------------- Laufwerk waehlen

        /// <summary>Vor dem Installieren: Steam-Laufwerke mit freiem Platz zeigen, dann Steam starten.</summary>
        void ChooseDriveAndInstall(string appId, string name)
        {
            var libs = Library.SteamLibraryFolders().Where(Directory.Exists).ToList();
            if (libs.Count <= 1) { InstallSilently(appId, name, libs.FirstOrDefault()); return; }
            var e = libs.Select(f =>
            {
                long free = 0;
                try { free = new DriveInfo(Path.GetPathRoot(f)).AvailableFreeSpace; } catch { }
                return ($"{f}   ·   {GB(free)} frei", false, (System.Action)(() => InstallSilently(appId, name, f)));   // ohne Steams Fenster
            }).ToList();
            ShowPopup("Wohin installieren?", e, G + 400, 300, 0);
        }
    }
}
