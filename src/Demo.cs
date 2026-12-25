using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Konsole
{
    /// <summary>
    /// Demo-Modus (Monolith.exe --demo): ein erfundener Spieler "Alex" mit Beispielbibliothek, erfundenen Freunden und
    /// Beispiel-Download, in einem eigenen, jedes Mal leeren Datenordner. Nichts vom echten PC erscheint
    /// (keine eigenen Spiele, kein Kontobild, keine Freunde, keine Clips). Spiele lassen sich im Demo-Modus nicht starten.
    /// Mit --shots &lt;Ordner&gt; fotografiert Monolith alle wichtigen Bildschirme selbst (ohne Tastendruecke) und beendet sich.
    /// </summary>
    public static class Demo
    {
        public static bool On;
        public static bool Walk;         // Bedientest: laeuft alle Wege per Controller-Tasten ab und prueft, wo man landet
        public static int Part;          // 0 = alles, 1 = Start/Hub/Guide/Bibliothek, 2 = Store/Freunde/Profil/Einstellungen/Galerie
        public static string ShotsDir;   // gesetzt = Fotomodus: Fenster ausserhalb des Bildschirms

        static readonly (string id, string name, int min, double hoursAgo, double gb, bool fav, int ach, int achTotal)[] Games =
        {
            ("1245620", "ELDEN RING", 8130, 3, 60, true, 29, 42),
            ("1091500", "Cyberpunk 2077", 5420, 26, 70, true, 38, 57),
            ("1086940", "Baldur's Gate 3", 6210, 50, 122, true, 31, 54),
            ("1174180", "Red Dead Redemption 2", 4330, 100, 120, false, 33, 51),
            ("1551360", "Forza Horizon 5", 2920, 150, 110, false, 61, 158),
            ("730", "Counter-Strike 2", 12040, 220, 34, false, 1, 1),
            ("1145360", "Hades", 2110, 330, 15, false, 36, 49),
            ("367520", "Hollow Knight", 1530, 420, 9, false, 41, 63),
            ("413150", "Stardew Valley", 3810, 560, 1, false, 22, 40),
            ("620", "Portal 2", 905, 900, 12, false, 37, 51),
        };

        public static List<Item> Items()
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            return Games.Select(g => new Item
            {
                Id = "steam:" + g.id, Name = g.name, Source = Source.Steam, AppId = g.id, Playtime = g.min,
                LastPlayed = now - (long)(g.hoursAgo * 3600), SizeOnDisk = (long)(g.gb * (1L << 30)), Favorite = g.fav,
                LaunchUri = "about:blank",
            }).OrderByDescending(i => i.LastPlayed).ToList();
        }

        public static SteamExtras.Achievements Achievements(string appId)
        {
            var g = Games.FirstOrDefault(x => x.id == appId);
            return g.id == null ? null : new SteamExtras.Achievements(g.ach, g.achTotal);
        }

        public static List<MainWindow.Friend> Friends() => new()
        {
            new("1", "PixelFox", null, "in-game", "ELDEN RING", "Playing ELDEN RING"),
            new("2", "NightRider", null, "in-game", "Cyberpunk 2077", "Playing Cyberpunk 2077"),
            new("3", "Mika", null, "in-game", "Forza Horizon 5", "Playing Forza Horizon 5"),
            new("4", "Sora", null, "online", null, "Online"),
            new("5", "Jonas", null, "online", null, "Online"),
            new("6", "Lena", null, "offline", null, "Last online 2 hrs ago"),
            new("7", "Kaito", null, "offline", null, "Last online yesterday"),
            new("8", "Ruby", null, "offline", null, "Last online 3 days ago"),
        };

        /// <summary>Fertiges Beispielprofil im (leeren) Demo-Ordner.</summary>
        public static ProfileStore Profiles()
        {
            try { if (Directory.Exists(AppPaths.Data)) Directory.Delete(AppPaths.Data, true); } catch { }
            try
            {
                var pics = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), AppPaths.Name);
                if (Directory.Exists(pics)) Directory.Delete(pics, true);
            }
            catch { }
            var s = new ProfileStore { Language = "en", Intro = false };
            var p = s.Create("Alex");
            p.Avatar = "teal";
            s.Save();
            return s;
        }

        /// <summary>Ein wenig Verlauf, damit Profil, Wochenrueckblick und Karten etwas zeigen.</summary>
        public static void FillState(AppState st)
        {
            var today = DateTime.Today;
            var ids = Games.Select(g => "steam:" + g.id).ToArray();
            var rnd = new Random(7);
            for (int d = 0; d < 7; d++)
            {
                var day = new Dictionary<string, int>();
                day[ids[d % 3]] = 40 + rnd.Next(120);
                if (d % 2 == 0) day[ids[3 + d % 4]] = 20 + rnd.Next(60);
                st.Days[today.AddDays(-d).ToString("yyyy-MM-dd")] = day;
            }
            st.LastSessionMin[ids[0]] = 95;
            st.LastSessionMin[ids[1]] = 140;
            st.Stats.Launches = 212; st.Stats.Screenshots = 48;
            st.Stats.FirstStart = DateTimeOffset.UtcNow.AddDays(-120).ToUnixTimeSeconds();
        }
    }

    public partial class MainWindow
    {
        static bool Offscreen => Demo.ShotsDir != null;

        /// <summary>Bildschirm intern als Bild speichern (wie gezeichnet, ohne Bildschirmaufnahme), auf 1920x1080.</summary>
        void SaveFrame(string file)
        {
            try
            {
                var el = (FrameworkElement)Content;
                int w = (int)Math.Round(el.ActualWidth), h = (int)Math.Round(el.ActualHeight);
                if (w <= 0) return;
                double s = 1920.0 / w;
                var rtb = new RenderTargetBitmap(1920, (int)Math.Round(h * s), 96 * s, 96 * s, PixelFormats.Pbgra32);
                rtb.Render(el);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(rtb));
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                using var fs = File.Create(file);
                enc.Save(fs);
                Log.Write("Demo-Bild: " + Path.GetFileName(file));
            }
            catch (Exception e) { Log.Write("Demo-Bild: " + e.Message); }
        }

        /// <summary>Alle Bildschirme der Reihe nach oeffnen und fotografieren. Laeuft nur im Demo-Modus.</summary>
        async void RunDemoShots()
        {
            var dir = Demo.ShotsDir;
            async Task Shot(string name, int waitMs) { await Task.Delay(waitMs); SaveFrame(Path.Combine(dir, name + ".png")); }
            try
            {
                if (Demo.Part == 2) await Task.Delay(3000); else await Shot("home", 5000);
                if (Demo.Part != 2)
                {
                zone = Zone.Cards; cardIdx = 1; UpdateHomeFocus();
                await Shot("home-cards", 1200);
                zone = Zone.Groups; groupIdx = 0; UpdateHomeFocus();
                await Shot("home-groups", 1500);
                zone = Zone.Row; UpdateHomeFocus();
                ShowOptions(SelItem);
                await Shot("options", 1200);
                ClosePopup(false);
                OpenHub(SelItem);
                await Shot("game-hub", 3000);
                CloseHub();
                await Task.Delay(1200);
                OpenCc();
                await Shot("guide", 1500);
                guideTab = 5; RenderGuide(false);
                await Shot("guide-system", 900);
                CloseCc();
                await Task.Delay(1200);
                OpenLibrary(false);
                await Shot("library", 4000);
                CloseLibrary();
                await Task.Delay(800);
                }
                if (Demo.Part == 1) { Application.Current.Shutdown(); return; }
                OpenStore();
                await Shot("store", 6000);
                if (StoreSel != null) { OpenStoreDetail(StoreSel); await Shot("store-page", 6000); CloseStoreDetail(); }
                await Task.Delay(800);
                CloseStore();
                await Task.Delay(1200);
                OpenFriends();
                await Shot("friends", 3000);
                CloseFriends();
                await Task.Delay(1200);
                OpenProfileView();
                await Shot("profile", 3000);
                profTab = 1; RenderProfileView(); await Shot("profile-awards", 900);
                profTab = 2; RenderProfileView(); await Shot("profile-games", 1500);
                CloseProfileView();
                await Task.Delay(1200);
                OpenSettings();
                await Shot("settings", 1500);
                catIdx = 1; inOptions = true; RenderSettingsOptions(); await Shot("settings-user", 800);
                ShowPowerMenu(); await Shot("power", 900); ClosePopup(false);
                Confirm("Neu starten", "Den PC jetzt neu starten? Nicht gespeicherte Arbeit geht verloren.", "Neu starten", () => { }); ShowToast("Screenshot gespeichert"); await Shot("dialog", 900); CloseDialog();
                CloseSettings();
                await Task.Delay(1200);
                // Galerie mit den eben gemachten Bildern (statt echter Screenshots vom PC)
                Directory.CreateDirectory(ShotDir);
                foreach (var f in new[] { "home", "store", "library", "friends", "guide", "profile" })
                {
                    var src = Path.Combine(dir, f + ".png");
                    if (File.Exists(src)) File.Copy(src, Path.Combine(ShotDir, $"Monolith_{f}.png"), true);
                }
                OpenGallery();
                await Shot("gallery", 3500);
                CloseGallery();
            }
            catch (Exception e) { Log.Write("Demo-Bilder: " + e); }
            await Task.Delay(1000);
            Application.Current.Shutdown();
        }
    }
}
