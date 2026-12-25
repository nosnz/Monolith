using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Konsole
{
    /// <summary>Laedt Cover, Titelbilder und Logos: aus dem Steam-Cache, sonst von Steams Bildserver (mit eigenem Cache).</summary>
    public static class Art
    {
        static readonly ConcurrentDictionary<string, Task<ImageSource>> Cache = new();
        static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
        static readonly string CacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppPaths.Product, "cache");

        public static Task<ImageSource> Get(Item it, string kind, int decodeWidth)
        {
            if (it == null) return Task.FromResult<ImageSource>(null);
            if (it.Source == Source.App && (kind != "capsule" || it.ImagePath == null)) return Task.FromResult<ImageSource>(null);
            return Cache.GetOrAdd($"{it.Id}|{kind}|{decodeWidth}", _ => Task.Run(() => Load(it, kind, decodeWidth)));
        }

        /// <summary>Laedt ein Bild ohne es zu behalten (z. B. nur zum Zusammensetzen einer Kachel).</summary>
        public static Task<ImageSource> GetOnce(Item it, string kind, int decodeWidth)
        {
            if (it == null || it.Source == Source.App) return Task.FromResult<ImageSource>(null);
            return Task.Run(() => Load(it, kind, decodeWidth));
        }

        /// <summary>Spiele aus anderen Launchern haben keine Steam-Nummer; viele gibt es aber auch bei Steam.</summary>
        public static bool HasArt(Item it) => it != null && (it.Source != Source.App || it.ImagePath != null);

        // ---------------------------------------------------------------- Bilder fuer Nicht-Steam-Spiele

        static readonly ConcurrentDictionary<string, string> nameToApp = new();
        static bool namesLoaded;
        static string NamesFile => Path.Combine(CacheDir, "names.txt");

        /// <summary>Steam-Nummer eines Spiels aus einem anderen Launcher ueber die Store-Suche (Name -> Nummer, gespeichert).</summary>
        static async Task<string> ResolveAppId(string name)
        {
            lock (nameToApp)
                if (!namesLoaded)
                {
                    namesLoaded = true;
                    try { foreach (var l in File.ReadAllLines(NamesFile)) { var p = l.Split('\t'); if (p.Length == 2) nameToApp[p[0]] = p[1]; } } catch { }
                }
            var key = Clean(name);
            if (nameToApp.TryGetValue(key, out var id)) return id.Length > 0 ? id : null;
            id = "";
            try
            {
                var json = await Http.GetStringAsync($"https://store.steampowered.com/api/storesearch/?term={Uri.EscapeDataString(name)}&l=english&cc=US");
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                foreach (var x in doc.RootElement.GetProperty("items").EnumerateArray())
                {
                    // nur bei (fast) gleichem Namen uebernehmen, sonst lieber ohne Bild als mit falschem
                    if (Clean(x.GetProperty("name").GetString()) == key) { id = x.GetProperty("id").GetInt32().ToString(); break; }
                }
            }
            catch (Exception) { return null; }   // offline: spaeter noch einmal versuchen
            nameToApp[key] = id;
            try { Directory.CreateDirectory(CacheDir); File.AppendAllText(NamesFile, $"{key}\t{id}\n"); } catch { }
            return id.Length > 0 ? id : null;
        }

        static string Clean(string s) => System.Text.RegularExpressions.Regex.Replace((s ?? "").ToLowerInvariant().Replace("™", "").Replace("®", ""), "[^a-z0-9]", "");

        static async Task<ImageSource> Load(Item it, string kind, int decodeWidth)
        {
            try
            {
                string path = null;
                if (it.Source == Source.App) path = it.ImagePath;
                else if (it.Source == Source.Steam)
                {
                    path = Library.FindSteamArt(it.AppId, kind);
                    path ??= await Download(it.AppId, kind);
                }
                else
                {
                    var appId = await ResolveAppId(it.Name);
                    if (appId != null) path = Library.FindSteamArt(appId, kind) ?? await Download(appId, kind);
                    if (path == null && kind == "capsule") path = it.ImagePath;   // z. B. Logo aus dem Xbox-App-Paket
                }
                if (path == null || !File.Exists(path)) return null;
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bi.UriSource = new Uri(path);
                if (decodeWidth > 0) bi.DecodePixelWidth = decodeWidth;
                bi.EndInit();
                bi.Freeze();
                return bi;
            }
            catch (Exception e)
            {
                Log.Write($"Bild {it.Id} {kind}: {e.Message}");
                return null;
            }
        }

        static async Task<string> Download(string appId, string kind)
        {
            Directory.CreateDirectory(CacheDir);
            var name = Library.CdnName(kind);
            var file = Path.Combine(CacheDir, $"{appId}_{name}");
            var miss = file + ".miss";
            if (File.Exists(file)) return file;
            if (File.Exists(miss) && DateTime.UtcNow - File.GetLastWriteTimeUtc(miss) < TimeSpan.FromDays(3)) return null;
            foreach (var url in new[]
            {
                $"https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/{name}",
                $"https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/{appId}/{name}",
            })
            {
                try
                {
                    using var r = await Http.GetAsync(url);
                    if (!r.IsSuccessStatusCode) continue;
                    var bytes = await r.Content.ReadAsByteArrayAsync();
                    if (bytes.Length < 512) continue;
                    await File.WriteAllBytesAsync(file, bytes);
                    return file;
                }
                catch (Exception) { /* offline: einfach ohne Bild */ }
            }
            try { File.WriteAllText(miss, ""); } catch { }
            return null;
        }
    }
}
