using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Konsole
{
    public enum Source { Steam, Epic, Gog, App, Xbox, EA, Ubisoft, BattleNet }

    public sealed class Item
    {
        public string Id;
        public string Name;
        public Source Source;
        public string AppId;          // Steam
        public long LastPlayed;       // Unix-Sekunden
        public int Playtime;          // Minuten
        public bool Favorite;
        public string LaunchUri;
        public string Exe;
        public string Args = "";
        public string Cwd;
        public string ImagePath;      // eigene Apps
        public long SizeOnDisk;       // Bytes (Steam)
        public string InstallDir;     // Ordner des Spiels
        public string Tint;           // Kachelfarbe fuer Medien-Apps
        public bool Media;            // Eintrag im Medienbereich (Streaming, Galerie)

        public string SourceLabel => Source switch
        {
            Source.Steam => "Steam", Source.Epic => "Epic Games", Source.Gog => "GOG",
            Source.Xbox => "Xbox", Source.EA => "EA app", Source.Ubisoft => "Ubisoft Connect", Source.BattleNet => "Battle.net", _ => "App",
        };
    }

    /// <summary>Einstellungen aus config.json neben der exe.</summary>
    public sealed class Config
    {
        public bool Intro = true;
        public bool Music = true;
        public bool Sounds = true;
        public double Volume = 0.8;
        public bool ScanSteam = true, ScanEpic = true, ScanGog = true, ScanOthers = true;   // Others: Xbox, EA, Ubisoft, Battle.net
        public bool Media = true;
        public List<(string Name, string Path, string Args, string Image)> Apps = new();

        public static string FilePath => Path.Combine(AppContext.BaseDirectory, "config.json");

        const string Default = @"{
  ""intro"": true,
  ""music"": true,
  ""sounds"": true,
  ""volume"": 0.8,
  ""scan"": { ""steam"": true, ""epic"": true, ""gog"": true },
  ""apps"": [
    { ""name"": ""Steam"", ""path"": ""steam://open/games"" },
    { ""name"": ""Datei-Explorer"", ""path"": ""C:\\Windows\\explorer.exe"" },
    { ""name"": ""Windows-Einstellungen"", ""path"": ""ms-settings:"" }
  ]
}
";

        public static Config Load()
        {
            var c = new Config();
            try
            {
                if (!File.Exists(FilePath)) File.WriteAllText(FilePath, Default);
                var root = JsonNode.Parse(File.ReadAllText(FilePath), null,
                    new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                bool B(JsonNode n, bool d) { try { return n?.GetValue<bool>() ?? d; } catch { return d; } }
                c.Intro = B(root?["intro"], true);
                c.Music = B(root?["music"], true);
                c.Sounds = B(root?["sounds"], true);
                try { c.Volume = Math.Clamp(root?["volume"]?.GetValue<double>() ?? 0.8, 0, 1); } catch { }
                var scan = root?["scan"];
                c.ScanSteam = B(scan?["steam"], true); c.ScanEpic = B(scan?["epic"], true); c.ScanGog = B(scan?["gog"], true); c.ScanOthers = B(scan?["others"], true);
                c.Media = B(root?["media"], true);
                if (root?["apps"] is JsonArray arr)
                    foreach (var a in arr)
                    {
                        string name = (string)a?["name"], path = (string)a?["path"];
                        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(path)) continue;
                        string args = a["args"] is JsonArray aa
                            ? string.Join(" ", aa.Select(x => Quote((string)x)))
                            : (string)a["args"] ?? "";
                        c.Apps.Add((name, Environment.ExpandEnvironmentVariables(path), args,
                            Environment.ExpandEnvironmentVariables((string)a["image"] ?? "")));
                    }
            }
            catch (Exception e) { Log.Write("config.json: " + e.Message); }
            return c;
        }

        static string Quote(string s) => s == null ? "" : (s.Contains(' ') ? "\"" + s + "\"" : s);
    }

    /// <summary>Alles, was man im Einstellungs-Bildschirm aendern kann.</summary>
    public sealed class Settings
    {
        public string Background = "hero";   // hero, waves, light, image
        public string Color = "green";
        public string ImagePath = "";
        public string Music = "space";        // calm, waves, space, off
        public string LastMusic = "space";
        public int MusicVolume = 60;
        public int SfxVolume = 80;
        public string IconSize = "large";    // small, medium, large, xl
        public bool Particles = false;
        public bool Intro = true;
        public bool Clock24 = true;
        public string Avatar = "photo";
        public bool Notifications = true;
        public bool Vibration = true;
        public bool HapticNav = true;
        public bool TriggerHaptics = true;
        public string VibrationStrength = "medium";   // weak, medium, strong
        public bool ReduceMotion = false;
        public int ScreenSaver = 10;                   // Minuten, 0 = aus
        public int AutoSleep = 0;                      // Minuten, 0 = aus
        public bool ShowMedia = true;
        public bool ReturnAfterGame = true;
        public bool HomeInGame = true;   // Home-Taste im Spiel holt Monolith (frueher "GuideInGame", standardmaessig aus)
        public bool Trailers = false;                  // Trailer des gewaehlten Spiels stumm im Hintergrund
        public int DailyLimit = 0;                    // Jugendschutz: Minuten Spielzeit pro Tag, 0 = aus
        public bool LimitCloseGame = false;            // bei erreichtem Limit das Spiel schliessen
        public bool AccentFromArt = true;              // Akzentfarbe hinter dem Menue aus dem Spielbild
        public bool HighResArt = false;                // 4K: Titelbilder und Kacheln in doppelter Aufloesung (mehr Speicher)
    }

    /// <summary>Zaehler fuer Trophaeen und Profil.</summary>
    public sealed class Stats
    {
        public long FirstStart;
        public int Launches;
        public int Screenshots;
        public bool NightOwl;
        public Dictionary<string, long> Trophies = new();
    }

    /// <summary>Favoriten, Verlauf und Einstellungen, in %APPDATA%\Konsole\state.json.</summary>
    public sealed class AppState
    {
        public HashSet<string> Favorites = new();
        public Dictionary<string, long> LastPlayed = new();
        public bool? Music, Sounds;
        public Settings Settings;
        public Stats Stats = new();
        public HashSet<string> Hidden = new();
        public Dictionary<string, int> LastSessionMin = new();                   // Spiel -> Minuten der letzten Sitzung
        public Dictionary<string, Dictionary<string, int>> Days = new();        // "yyyy-MM-dd" -> Spiel -> Minuten
        public Dictionary<string, List<string>> Collections = new();            // eigene Sammlungen: Name -> Spiele
        static readonly JsonSerializerOptions SOpt = new() { IncludeFields = true, WriteIndented = true };

        /// <summary>Datei dieses Profils. null = Gast, dann wird nichts gespeichert.</summary>
        public string FilePath;

        public static AppState Guest() => new AppState { Settings = new Settings() };

        public static AppState Load(string path)
        {
            var s = new AppState { FilePath = path };
            if (path == null) return s;
            JsonNode n = null;
            foreach (var f in new[] { path, path + ".bak" })   // beschaedigte Datei: Sicherungskopie nehmen
            {
                try { if (File.Exists(f)) { n = JsonNode.Parse(File.ReadAllText(f)); if (f != path) Log.Write("state.json beschädigt, Sicherung geladen"); break; } }
                catch (Exception e) { Log.Write($"{Path.GetFileName(f)}: {e.Message}"); }
            }
            if (n == null) return s;
            try
            {
                if (n?["favorites"] is JsonArray f) foreach (var x in f) s.Favorites.Add((string)x);
                if (n?["lastPlayed"] is JsonObject lp) foreach (var kv in lp) s.LastPlayed[kv.Key] = kv.Value.GetValue<long>();
                if (n?["music"] != null) s.Music = n["music"].GetValue<bool>();
                if (n?["sounds"] != null) s.Sounds = n["sounds"].GetValue<bool>();
                if (n?["settings"] is JsonObject so) s.Settings = so.Deserialize<Settings>(SOpt);
                if (n?["stats"] is JsonObject sto) s.Stats = sto.Deserialize<Stats>(SOpt) ?? new Stats();
                if (n?["hidden"] is JsonArray h) foreach (var x in h) s.Hidden.Add((string)x);
                if (n?["lastSession"] is JsonObject ls) s.LastSessionMin = ls.Deserialize<Dictionary<string, int>>() ?? new();
                if (n?["days"] is JsonObject dy) s.Days = dy.Deserialize<Dictionary<string, Dictionary<string, int>>>() ?? new();
                if (n?["collections"] is JsonObject co) s.Collections = co.Deserialize<Dictionary<string, List<string>>>() ?? new();
            }
            catch (Exception e) { Log.Write("state.json: " + e.Message); }
            return s;
        }

        public void Save()
        {
            if (FilePath == null) return;   // Gast: nichts speichern
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                var o = new JsonObject
                {
                    ["favorites"] = new JsonArray(Favorites.Select(x => (JsonNode)x).ToArray()),
                    ["lastPlayed"] = new JsonObject(LastPlayed.Select(kv => new KeyValuePair<string, JsonNode>(kv.Key, kv.Value))),
                };
                if (Music.HasValue) o["music"] = Music.Value;
                if (Sounds.HasValue) o["sounds"] = Sounds.Value;
                if (Settings != null) o["settings"] = JsonSerializer.SerializeToNode(Settings, SOpt);
                o["stats"] = JsonSerializer.SerializeToNode(Stats, SOpt);
                o["hidden"] = new JsonArray(Hidden.Select(x => (JsonNode)x).ToArray());
                o["lastSession"] = JsonSerializer.SerializeToNode(LastSessionMin);
                o["days"] = JsonSerializer.SerializeToNode(Days);
                o["collections"] = JsonSerializer.SerializeToNode(Collections);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, o.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                if (File.Exists(FilePath)) File.Copy(FilePath, FilePath + ".bak", true);   // letzte gute Fassung behalten
                File.Move(tmp, FilePath, true);
            }
            catch (Exception e) { Log.Write("state speichern: " + e.Message); }
        }
    }

    public static class Log
    {
        static readonly object L = new();
        public static void Write(string msg)
        {
            try
            {
                var dir = AppPaths.Data;
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, "monolith.log");
                lock (L)
                {
                    // Protokoll klein halten: ab 1 MB wird es zu monolith.old.log (nur eine alte Datei)
                    var fi = new FileInfo(file);
                    if (fi.Exists && fi.Length > 1_048_576) File.Move(file, Path.Combine(dir, "monolith.old.log"), true);
                    File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {msg}\n");
                }
            }
            catch { }
        }
    }

    public static class Library
    {
        public static string SteamRoot { get; private set; }
        /// <summary>Steam-Konto-ID des angemeldeten Profils: Spielzeit und "zuletzt gespielt" kommen dann aus genau diesem Konto.</summary>
        public static string PreferredSteamAccount;

        public static List<Item> Scan(Config cfg, AppState state)
        {
            if (Demo.On) return Demo.Items();
            var items = new List<Item>();
            void Try(string what, Func<IEnumerable<Item>> f)
            {
                try { items.AddRange(f()); } catch (Exception e) { Log.Write($"Scan {what}: {e.Message}"); }
            }
            SteamRoot = FindSteam();
            if (cfg.ScanSteam) Try("Steam", ScanSteam);
            if (cfg.ScanEpic) Try("Epic", ScanEpic);
            if (cfg.ScanGog) Try("GOG", ScanGog);
            if (cfg.ScanOthers)
            {
                Try("Xbox", Launchers.ScanXbox);
                Try("EA", Launchers.ScanEa);
                Try("Ubisoft", Launchers.ScanUbisoft);
                Try("Battle.net", Launchers.ScanBattleNet);
                // Doppelte weg: ueber Steam gekaufte EA-/Ubisoft-Spiele tragen sich auch dort ein
                static string Key(string n) => Regex.Replace((n ?? "").ToLowerInvariant(), "[^a-z0-9]", "");
                var steamNames = new HashSet<string>(items.Where(i => i.Source == Source.Steam).Select(i => Key(i.Name)));
                items.RemoveAll(i => i.Source is Source.Xbox or Source.EA or Source.Ubisoft or Source.BattleNet
                    && (steamNames.Contains(Key(i.Name)) || (i.InstallDir ?? i.Exe ?? "").Contains(@"\steamapps\", StringComparison.OrdinalIgnoreCase)));
            }
            for (int i = 0; i < cfg.Apps.Count; i++)
            {
                var a = cfg.Apps[i];
                var it = new Item { Id = "app:" + i, Name = a.Name, Source = Source.App, ImagePath = File.Exists(a.Image) ? a.Image : null };
                if (Regex.IsMatch(a.Path, @"^[a-z][\w+.-]*:(?![\\/])", RegexOptions.IgnoreCase) || a.Path.Contains("://"))
                    it.LaunchUri = a.Path;
                else { it.Exe = a.Path; it.Args = a.Args; it.Cwd = Path.GetDirectoryName(a.Path); }
                items.Add(it);
            }
            // Medien wie auf der Konsole: Galerie und Streaming-Dienste (oeffnen im Browser bzw. in der App)
            if (cfg.Media)
            {
                items.Add(new Item { Id = "media:gallery", Name = "Medien-Galerie", Source = Source.App, Media = true, Tint = "#2C6BED", LaunchUri = "konsole:gallery" });
                foreach (var (id, name, url, tint) in new[]
                {
                    ("youtube", "YouTube", "https://www.youtube.com/tv", "#E62117"),
                    ("netflix", "Netflix", "https://www.netflix.com/", "#B20710"),
                    ("spotify", "Spotify", "https://open.spotify.com/", "#1DB954"),
                    ("twitch", "Twitch", "https://www.twitch.tv/", "#9146FF"),
                    ("prime", "Prime Video", "https://www.primevideo.com/", "#1A98FF"),
                    ("disney", "Disney+", "https://www.disneyplus.com/", "#0E2A6B"),
                })
                    items.Add(new Item { Id = "media:" + id, Name = name, Source = Source.App, Media = true, Tint = tint, LaunchUri = url });
            }
            foreach (var it in items)
            {
                it.Favorite = state.Favorites.Contains(it.Id);
                if (state.LastPlayed.TryGetValue(it.Id, out var lp)) it.LastPlayed = Math.Max(it.LastPlayed, lp);
            }
            items.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            return items;
        }

        public static void Launch(Item it)
        {
            if (it.LaunchUri != null && it.LaunchUri.StartsWith("shell:"))   // Xbox-/Store-Spiele ueber den App-Ordner
                Process.Start(new ProcessStartInfo("explorer.exe", it.LaunchUri) { UseShellExecute = true });
            else if (it.LaunchUri != null)
                Process.Start(new ProcessStartInfo(it.LaunchUri) { UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo(it.Exe, it.Args ?? "")
                {
                    UseShellExecute = true,
                    WorkingDirectory = Directory.Exists(it.Cwd) ? it.Cwd : "",
                });
        }

        // ------------------------------------------------------------ Steam

        static string FindSteam()
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
                var p = (k?.GetValue("SteamPath") as string)?.Replace('/', '\\');
                return Directory.Exists(p) ? p : null;
            }
            catch { return null; }
        }

        static readonly HashSet<string> SkipIds = new() { "228980", "1070560", "1391110", "1628350", "1493710", "2180100", "2805730" };
        static readonly Regex SkipName = new(@"redistributable|^proton |steam linux runtime|^steamvr .*driver", RegexOptions.IgnoreCase);

        /// <summary>Alle Steam-Bibliotheksordner (Steam-Ordner und weitere Laufwerke).</summary>
        public static HashSet<string> SteamLibraryFolders()
        {
            var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (SteamRoot == null) return folders;
            folders.Add(SteamRoot);
            try
            {
                var lf = Path.Combine(SteamRoot, "steamapps", "libraryfolders.vdf");
                if (File.Exists(lf) && Vdf.Get(Vdf.Parse(File.ReadAllText(lf)), "libraryfolders") is Dictionary<string, object> libs)
                    foreach (var v in libs.Values)
                        if (v is Dictionary<string, object> d && d.TryGetValue("path", out var p) && p is string ps)
                            folders.Add(ps);
            }
            catch (Exception e) { Log.Write("libraryfolders: " + e.Message); }
            return folders;
        }

        static IEnumerable<Item> ScanSteam()
        {
            if (SteamRoot == null) yield break;
            var folders = SteamLibraryFolders();

            var user = SteamUserInfo();
            var seen = new HashSet<string>();
            foreach (var folder in folders)
            {
                var apps = Path.Combine(folder, "steamapps");
                if (!Directory.Exists(apps)) continue;
                foreach (var acf in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
                {
                    Dictionary<string, object> st;
                    try { st = Vdf.Get(Vdf.Parse(File.ReadAllText(acf)), "AppState") as Dictionary<string, object>; }
                    catch { continue; }
                    if (st == null) continue;
                    var id = Vdf.Get(st, "appid") as string;
                    var name = Vdf.Get(st, "name") as string;
                    if (id == null || name == null || SkipIds.Contains(id) || SkipName.IsMatch(name) || !seen.Add(id)) continue;
                    user.TryGetValue(id, out var info);
                    long.TryParse(Vdf.Get(st, "SizeOnDisk") as string, out var size);
                    var dir = Vdf.Get(st, "installdir") as string;
                    yield return new Item
                    {
                        Id = "steam:" + id, AppId = id, Name = name, Source = Source.Steam,
                        LastPlayed = info.last, Playtime = info.play, LaunchUri = "steam://rungameid/" + id,
                        SizeOnDisk = size, InstallDir = dir == null ? null : Path.Combine(apps, "common", dir),
                    };
                }
            }
        }

        static Dictionary<string, (long last, int play)> SteamUserInfo()
        {
            var r = new Dictionary<string, (long, int)>();
            var ud = Path.Combine(SteamRoot, "userdata");
            if (!Directory.Exists(ud)) return r;
            var preferred = PreferredSteamAccount == null ? null : Path.Combine(ud, PreferredSteamAccount, "config", "localconfig.vdf");
            var cfg = preferred != null && File.Exists(preferred) ? preferred : Directory.EnumerateDirectories(ud)
                .Select(d => Path.Combine(d, "config", "localconfig.vdf"))
                .Where(File.Exists)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
            if (cfg == null) return r;
            var apps = Vdf.Get(Vdf.Parse(File.ReadAllText(cfg)), "UserLocalConfigStore", "Software", "Valve", "Steam", "apps") as Dictionary<string, object>;
            if (apps == null) return r;
            foreach (var kv in apps)
                if (kv.Value is Dictionary<string, object> d)
                {
                    long.TryParse(Vdf.Get(d, "LastPlayed") as string, out var lp);
                    int.TryParse(Vdf.Get(d, "Playtime") as string, out var pt);
                    r[kv.Key] = (lp, pt);
                }
            return r;
        }

        static readonly Dictionary<string, string[]> ArtNames = new()
        {
            ["capsule"] = new[] { "library_600x900.jpg", "library_capsule.jpg" },
            ["hero"] = new[] { "library_hero.jpg" },
            ["hero2x"] = new[] { "library_hero_2x.jpg" },
            ["logo"] = new[] { "logo.png" },
            ["header"] = new[] { "library_header.jpg", "header.jpg" },
        };

        public static string FindSteamArt(string appId, string kind)
        {
            if (SteamRoot == null) return null;
            var lc = Path.Combine(SteamRoot, "appcache", "librarycache");
            var dir = Path.Combine(lc, appId);
            foreach (var n in ArtNames[kind])
            {
                if (Directory.Exists(dir))
                {
                    var hit = Directory.EnumerateFiles(dir, n, SearchOption.AllDirectories).FirstOrDefault();
                    if (hit != null) return hit;
                }
                var flat = Path.Combine(lc, appId + "_" + n);
                if (File.Exists(flat)) return flat;
            }
            return null;
        }

        public static string CdnName(string kind) => kind switch
        {
            "capsule" => "library_600x900.jpg", "hero" => "library_hero.jpg", "hero2x" => "library_hero_2x.jpg", "logo" => "logo.png", _ => "header.jpg",
        };

        // ------------------------------------------------------------ Epic & GOG

        static IEnumerable<Item> ScanEpic()
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "Epic", "EpicGamesLauncher", "Data", "Manifests");
            if (!Directory.Exists(dir)) yield break;
            foreach (var f in Directory.EnumerateFiles(dir, "*.item"))
            {
                JsonNode m;
                try { m = JsonNode.Parse(File.ReadAllText(f)); } catch { continue; }
                var app = (string)m?["AppName"];
                if (app == null) continue;
                if (m["bIsApplication"] is JsonNode isApp && !isApp.GetValue<bool>()) continue;
                var main = (string)m["MainGameAppName"] ?? app;
                if (main != app) continue;
                yield return new Item
                {
                    Id = "epic:" + app, Name = (string)m["DisplayName"] ?? app, Source = Source.Epic,
                    LaunchUri = $"com.epicgames.launcher://apps/{m["CatalogNamespace"]}%3A{m["CatalogItemId"]}%3A{app}?action=launch&silent=true",
                };
            }
        }

        static IEnumerable<Item> ScanGog()
        {
            using var root = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games");
            if (root == null) yield break;
            foreach (var id in root.GetSubKeyNames())
            {
                using var k = root.OpenSubKey(id);
                if (k == null || !string.IsNullOrEmpty(k.GetValue("dependsOn") as string)) continue;
                var name = k.GetValue("gameName") as string;
                var exe = k.GetValue("exe") as string;
                if (name == null || exe == null) continue;
                yield return new Item
                {
                    Id = "gog:" + id, Name = name, Source = Source.Gog, Exe = exe,
                    Cwd = (k.GetValue("workingDir") as string) ?? Path.GetDirectoryName(exe),
                };
            }
        }
    }

    /// <summary>Minimaler Parser fuer Valves KeyValues-Textformat (.vdf/.acf).</summary>
    public static class Vdf
    {
        static readonly Regex Tok = new(@"""((?:[^""\\]|\\.)*)""|([{}])", RegexOptions.Compiled);

        public static Dictionary<string, object> Parse(string text)
        {
            text = Regex.Replace(text, @"(?m)^\s*//.*$", "");
            var root = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            var stack = new Stack<Dictionary<string, object>>();
            stack.Push(root);
            string key = null;
            foreach (Match m in Tok.Matches(text))
            {
                if (m.Groups[2].Success)
                {
                    if (m.Groups[2].Value == "{")
                    {
                        var d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                        stack.Peek()[key ?? ""] = d;
                        stack.Push(d);
                    }
                    else if (stack.Count > 1) stack.Pop();
                    key = null;
                }
                else
                {
                    var s = m.Groups[1].Value.Replace("\\\\", "\\").Replace("\\\"", "\"");
                    if (key == null) key = s;
                    else { stack.Peek()[key] = s; key = null; }
                }
            }
            return root;
        }

        public static object Get(object d, params string[] keys)
        {
            foreach (var k in keys)
            {
                if (d is not Dictionary<string, object> dict || !dict.TryGetValue(k, out d)) return null;
            }
            return d;
        }
    }
}
