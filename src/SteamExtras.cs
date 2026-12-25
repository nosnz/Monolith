using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace Konsole
{
    /// <summary>
    /// Erfolge (aus Steams lokalem Zwischenspeicher appcache\stats, kein Konto-Schluessel noetig) und
    /// Neuigkeiten/Patchnotes (oeffentliche Steam-News-Schnittstelle, gesendet wird nur die Spiel-Nummer).
    /// </summary>
    public static class SteamExtras
    {
        public sealed record Achievements(int Unlocked, int Total);
        public sealed record News(string Title, string Url, DateTime Date);

        // ---------------------------------------------------------------- Erfolge

        public static Achievements GetAchievements(string appId)
        {
            if (Demo.On) return Demo.Achievements(appId);
            try
            {
                if (Library.SteamRoot == null || appId == null) return null;
                var dir = Path.Combine(Library.SteamRoot, "appcache", "stats");
                var schemaFile = Path.Combine(dir, $"UserGameStatsSchema_{appId}.bin");
                if (!File.Exists(schemaFile)) return null;
                var schema = ReadBinaryKv(File.ReadAllBytes(schemaFile));

                // Statistik-Id -> Bits, die Erfolge sind
                var bitsPerStat = new Dictionary<string, List<int>>();
                foreach (var stats in FindAll(schema, "stats"))
                    foreach (var (statId, sv) in stats)
                        if (sv is Dictionary<string, object> s && s.TryGetValue("bits", out var b) && b is Dictionary<string, object> bits)
                            // die Bitnummer ist der Name des Eintrags ("0", "1", ...), aeltere Dateien haben zusaetzlich "bit"
                            bitsPerStat[statId] = bits.Where(x => x.Value is Dictionary<string, object>)
                                .Select(x => int.TryParse(x.Key, out var k) ? k : x.Value is Dictionary<string, object> v && v.TryGetValue("bit", out var bv) ? Convert.ToInt32(bv) : -1)
                                .Where(x => x >= 0).ToList();
                int total = bitsPerStat.Values.Sum(l => l.Count);
                if (total == 0) return null;

                // Datei des Kontos: bevorzugt das verknuepfte, sonst das aktive, sonst irgendeins
                string account = Library.PreferredSteamAccount ?? SteamAccounts.ActiveAccountId();
                var userFile = account != null ? Path.Combine(dir, $"UserGameStats_{account}_{appId}.bin") : null;
                if (userFile == null || !File.Exists(userFile))
                    userFile = Directory.EnumerateFiles(dir, $"UserGameStats_*_{appId}.bin").FirstOrDefault();
                int unlocked = 0;
                if (userFile != null)
                {
                    var user = ReadBinaryKv(File.ReadAllBytes(userFile));
                    foreach (var (statId, bits) in bitsPerStat)
                    {
                        var entry = FindAll(user, statId).FirstOrDefault();
                        if (entry == null || !entry.TryGetValue("data", out var dv)) continue;
                        long data = Convert.ToInt64(dv);
                        unlocked += bits.Count(bit => bit < 64 && (data >> bit & 1) == 1);
                    }
                }
                return new Achievements(unlocked, total);
            }
            catch (Exception e) { Log.Write($"Erfolge {appId}: {e.Message}"); return null; }
        }

        /// <summary>Alle verschachtelten Eintraege mit diesem Namen (Tiefensuche).</summary>
        static IEnumerable<Dictionary<string, object>> FindAll(Dictionary<string, object> d, string key)
        {
            foreach (var (k, v) in d)
            {
                if (v is not Dictionary<string, object> child) continue;
                if (k == key) yield return child;
                foreach (var x in FindAll(child, key)) yield return x;
            }
        }

        /// <summary>Steams binaeres KeyValues-Format (0 = Block, 1 = Text, 2 = Int32, 3 = Float, 7 = UInt64, 8 = Ende).</summary>
        static Dictionary<string, object> ReadBinaryKv(byte[] data)
        {
            int pos = 0;
            string Str()
            {
                int start = pos;
                while (pos < data.Length && data[pos] != 0) pos++;
                var s = Encoding.UTF8.GetString(data, start, pos - start);
                pos++;
                return s;
            }
            Dictionary<string, object> Block()
            {
                var d = new Dictionary<string, object>();
                while (pos < data.Length)
                {
                    byte t = data[pos++];
                    if (t == 8 || t == 11) break;
                    string name = Str();
                    switch (t)
                    {
                        case 0: d[name] = Block(); break;
                        case 1: d[name] = Str(); break;
                        case 2: case 4: case 6: d[name] = BitConverter.ToInt32(data, pos); pos += 4; break;
                        case 3: d[name] = BitConverter.ToSingle(data, pos); pos += 4; break;
                        case 7: case 10: d[name] = BitConverter.ToInt64(data, pos); pos += 8; break;
                        default: return d;   // unbekannter Typ: abbrechen statt Unsinn zu lesen
                    }
                }
                return d;
            }
            return Block();
        }

        // ---------------------------------------------------------------- Neuigkeiten

        static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
        static readonly Dictionary<string, News> newsCache = new();

        public static async Task<News> GetNews(string appId)
        {
            if (appId == null) return null;
            lock (newsCache) if (newsCache.TryGetValue(appId, out var c)) return c;
            News result = null;
            try
            {
                var lang = L.Code == "en" ? "english" : "german";
                var json = await Http.GetStringAsync($"https://api.steampowered.com/ISteamNews/GetNewsForApp/v2/?appid={appId}&count=10&maxlength=1&l={lang}");
                using var doc = JsonDocument.Parse(json);
                var items = doc.RootElement.GetProperty("appnews").GetProperty("newsitems");
                // Steam liefert die neuesten Meldungen in allen Sprachen: die erste in lateinischer Schrift nehmen
                // (sonst stand z. B. eine russische Meldung im englischen Monolith)
                static bool Latin(string s)
                {
                    int letters = 0, latin = 0;
                    foreach (var c in s ?? "") if (char.IsLetter(c)) { letters++; if (c < 0x250) latin++; }
                    return letters == 0 || latin >= letters * 0.85;
                }
                var pick = items.EnumerateArray().FirstOrDefault(x => Latin(x.GetProperty("title").GetString()));
                if (pick.ValueKind == JsonValueKind.Object)
                {
                    var n = pick;
                    result = new News(n.GetProperty("title").GetString(), n.GetProperty("url").GetString(),
                        DateTimeOffset.FromUnixTimeSeconds(n.GetProperty("date").GetInt64()).LocalDateTime);
                }
            }
            catch (Exception e) { Log.Write($"News {appId}: {e.Message}"); }
            lock (newsCache) newsCache[appId] = result;
            return result;
        }
    }
}
