using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Konsole
{
    /// <summary>
    /// Downloads und Updates von Steam, gelesen aus den appmanifest-Dateien (so zeigt es auch Steam selbst an).
    /// Installiert wird ueber Steam (Store-Seite → Installieren), Monolith zeigt den Fortschritt und meldet, wenn es fertig ist.
    /// </summary>
    public partial class MainWindow
    {
        sealed record Dl(string AppId, string Name, long Total, long Done, bool Update);

        List<Dl> downloads = new();
        DispatcherTimer dlTimer;
        bool dlReading;

        static List<Dl> ReadDownloads()
        {
            var list = new List<Dl>();
            if (Demo.On) { list.Add(new Dl("1030300", "Hollow Knight: Silksong", 7L << 30, (long)(4.4 * (1L << 30)), false)); return list; }
            foreach (var folder in Library.SteamLibraryFolders())
            {
                var apps = Path.Combine(folder, "steamapps");
                if (!Directory.Exists(apps)) continue;
                foreach (var acf in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
                {
                    try
                    {
                        if (Vdf.Get(Vdf.Parse(File.ReadAllText(acf)), "AppState") is not Dictionary<string, object> s) continue;
                        long L(string k) => long.TryParse(Vdf.Get(s, k) as string, out var v) ? v : 0;
                        int flags = (int)L("StateFlags");
                        long total = L("BytesToDownload"), done = L("BytesDownloaded");
                        bool installed = (flags & 4) != 0;
                        // nicht fertig installiert, Update noetig (2) oder Bytes fehlen noch
                        bool busy = !installed || (flags & 2) != 0 || total > 0 && done < total;
                        if (!busy) continue;
                        list.Add(new Dl(Vdf.Get(s, "appid") as string, Vdf.Get(s, "name") as string ?? "?", total, done, installed));
                    }
                    catch { }
                }
            }
            return list;
        }

        /// <summary>Nur was wirklich laedt (wartende Updates zaehlen nicht).</summary>
        int DownloadCount() => downloads.Count(d => d.Done > 0 && d.Done < d.Total);

        /// <summary>Alle paar Sekunden im Hintergrund nachsehen; fertige Downloads melden.</summary>
        void StartDownloadWatch()
        {
            dlTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(4) };
            dlTimer.Tick += async (_, _) =>
            {
                if (dlReading) return;
                dlReading = true;
                try
                {
                    var now = await Task.Run(ReadDownloads);
                    foreach (var old in downloads.Where(o => now.All(n => n.AppId != o.AppId)))
                    {
                        NotifyRich($"„{old.Name}“ ist fertig {(old.Update ? "aktualisiert" : "installiert")}", screen != Screen.Profile,
                            old.AppId != null ? HeaderUrl(old.AppId) : null, old.Update ? null : "Steht jetzt auf der Startseite", false);
                        if (!old.Update) Delay(1500, Rescan);   // neues Spiel in die Bibliothek
                    }
                    downloads = now;
                    if (popupOpen && popupTitle.Text == "Downloads") ShowDownloadsPopup(popupIdx);
                    else if (ccOpen && !popupOpen) RefreshLiveCards();   // Fortschritt auf der Download-Karte
                }
                catch (Exception e) { Log.Write("Downloads: " + e.Message); }
                finally { dlReading = false; }
            };
            dlTimer.Start();
        }

        static string GB(long b) => b >= 1L << 30 ? $"{b / (double)(1L << 30):0.0} GB" : $"{b / (double)(1L << 20):0} MB";

        void OpenDownloads() => ShowDownloadsPopup(0);

        void ShowDownloadsPopup(int focus)
        {
            var e = new List<(string, bool, System.Action)>();
            foreach (var d in downloads.Take(8))
            {
                int pct = d.Total > 0 ? (int)(d.Done * 100 / d.Total) : 0;
                var waiting = d.Update ? "Update wartet" : "Wartet";
                var label = d.Done > 0 && d.Total > 0 ? $"{d.Name}   ·   {pct} %   ·   {GB(d.Done)} / {GB(d.Total)}"
                          : d.Total > 0 ? $"{d.Name}   ·   {waiting}   ·   {GB(d.Total)}" : $"{d.Name}   ·   {waiting}";
                e.Add((label, false, () => OpenUri("steam://open/downloads")));
            }
            if (downloads.Count == 0) e.Add(("Gerade lädt nichts herunter", false, () => { }));
            e.Add(("Spiele im Store finden", false, OpenStore));
            e.Add(("Downloads in Steam verwalten", false, () => OpenUri("steam://open/downloads")));
            ShowPopup("Downloads", e, G + 120, 160, Math.Min(focus, e.Count - 1));
        }
    }
}
