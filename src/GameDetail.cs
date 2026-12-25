using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace Konsole
{
    /// <summary>Spielseite unter der Startseite (nach unten scrollen) und das "…"-Optionsmenue eines Spiels.</summary>
    public sealed partial class MainWindow
    {
        const double DCardW = 394, DCardH = 132, DGap = 16, PosterW = 400, PosterH = 600, HubTop = 200;
        const int DCols = 3;
        Border hubPoster; WrapPanel hubTags; readonly List<Border> hubBtns = new();
        Canvas detailPanel;
        readonly List<DetailCard> detailCards = new();
        int detailIdx;

        sealed class DetailCard
        {
            public Border Root;
            public System.Action Act;
        }

        bool HasDetail => SelItem != null && SelItem.Source != Source.App;

        void BuildDetail()
        {
            detailPanel = new Canvas();
            U.Place(detailPanel, HX + PosterW + 48, HubTop + 140);
            hub.Children.Add(detailPanel);
        }

        /// <summary>Spielseite: Titel oben links, hohes Titelbild, daneben Merkmale und Infokacheln, unten die Leiste mit den Aktionen.</summary>
        void BuildHub()
        {
            hub = new Canvas { Width = W, Height = H, Opacity = 0, Visibility = Visibility.Collapsed };
            home.Children.Add(hub);
            heroTitle = U.Text("", 52, FontWeights.SemiBold);
            heroTitle.Width = 1300; heroTitle.TextTrimming = TextTrimming.CharacterEllipsis;
            U.Place(heroTitle, HX, 66);
            hub.Children.Add(heroTitle);
            heroMeta = U.Text("", 21, FontWeights.Normal, U.White(0.85));
            U.Place(heroMeta, HX, 138);
            hub.Children.Add(heroMeta);
            hubPoster = new Border { Width = PosterW, Height = PosterH, CornerRadius = R4, Background = TileBg };
            U.Place(hubPoster, HX, HubTop);
            hub.Children.Add(hubPoster);
            hubTags = new WrapPanel { Width = 1200 };
            U.Place(hubTags, HX + PosterW + 48, HubTop);
            hub.Children.Add(hubTags);
            var head = U.Text("Spielinfo", 25, FontWeights.SemiBold);
            U.Place(head, HX + PosterW + 48, HubTop + 88);
            hub.Children.Add(head);
            // Aktionsleiste ueber die ganze Breite
            var strip = new Rectangle { Width = W + 4000, Height = 2000, Fill = U.Hex("#1A1A1A") };
            U.Place(strip, -2000, 850);
            hub.Children.Add(strip);
            actionsPanel = new StackPanel { Orientation = Orientation.Horizontal };
            U.Place(actionsPanel, HX, 882);
            hub.Children.Add(actionsPanel);
            BuildDetail();
        }

        /// <summary>Inhalt der Spielseite und Hintergrund zum gewaehlten Spiel.</summary>
        void UpdateInfo()
        {
            ++infoToken;
            ScheduleBackground();
            var it = hubItem;
            if (!HubOpen || it == null) return;
            heroTitle.Text = it.Name;
            var meta = new List<string>();
            if (IsRunning(it)) meta.Add("Läuft gerade");
            meta.Add(it.LastPlayed > 0 ? $"Zuletzt gespielt {Ago(it.LastPlayed)}" : "Noch nicht gespielt");
            if (st.LastSessionMin.TryGetValue(it.Id, out var sess) && sess > 0) meta.Add($"Letzte Sitzung {Duration(sess)}");
            heroMeta.Text = string.Join("   ·   ", meta);
            hubPoster.Background = TileBg;
            LoadPoster(it, infoToken);
            hubTags.Children.Clear();
            hubTags.Children.Add(Tag(it.SourceLabel));
            if (it.Favorite) hubTags.Children.Add(Tag("Favorit"));
            if (it.Playtime >= 60) hubTags.Children.Add(Tag($"{Playtime(it.Playtime)} gespielt"));
            foreach (var c in st.Collections.Where(c => c.Value.Contains(it.Id)).Take(4)) hubTags.Children.Add(Tag(c.Key));

            actionsPanel.Children.Clear(); hubBtns.Clear();
            void Btn(double w, string icon, string label, System.Action act)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                row.Children.Add(U.Icon(icon, 26, Brushes.White));
                if (label != null) { var t = U.Text(label, 23, FontWeights.SemiBold); t.Margin = new Thickness(16, 0, 0, 2); row.Children.Add(t); }
                var b = new Border { Width = w, Height = 72, Margin = new Thickness(0, 0, 14, 0), CornerRadius = R4, BorderThickness = new Thickness(4), Background = TileBg, Child = row, Cursor = Cursors.Hand };
                int idx = hubBtns.Count;
                b.MouseLeftButtonUp += (_, _) => { zone = Zone.Actions; actIdx = idx; UpdateHomeFocus(); act(); };
                b.Tag = act;
                hubBtns.Add(b); actionsPanel.Children.Add(b);
            }
            Btn(PosterW, U.IcPlay, IsRunning(it) ? "Zurück zum Spiel" : "Spielen", () => PlayItem(it));
            Btn(88, it.Favorite ? U.IcStarFull : U.IcStar, null, () => ToggleFavorite(it));
            if (currentProfile != null) Btn(88, U.IcStack, null, () => ShowCollections(it));
            if (it.Source == Source.Steam) Btn(260, U.IcBag, "Im Store", () => OpenBrowser($"https://store.steampowered.com/app/{it.AppId}/", it.Name, false));
            Btn(88, U.IcMore, null, () => ShowOptions(it));
            actIdx = Math.Clamp(actIdx, 0, hubBtns.Count - 1);
            RefreshDetail();
        }

        async void LoadPoster(Item it, int token)
        {
            var src = await Art.Get(it, "capsule", 600);
            if (src != null && token == infoToken) hubPoster.Background = new ImageBrush(src) { Stretch = Stretch.UniformToFill };
        }

        void UpdateHubButtons(bool overlay)
        {
            for (int i = 0; i < hubBtns.Count; i++)
            {
                bool f = !overlay && zone == Zone.Actions && i == actIdx;
                StyleTile(hubBtns[i], f);
                if (i == 0) hubBtns[0].Background = U.Fill;
                if (i == 0 && f) hubBtns[0].BorderBrush = Brushes.White;   // gruener Rahmen waere auf Gruen nicht zu sehen
            }
        }

        void HubActionInput(Btn b)
        {
            if (b is Btn.Left or Btn.Right)
            {
                int n = Math.Clamp(actIdx + (b == Btn.Left ? -1 : 1), 0, hubBtns.Count - 1);
                if (n == actIdx) audio.Play("edge"); else { actIdx = n; audio.Play("move"); UpdateHomeFocus(); }
            }
            else if (b == Btn.B) CloseHub();
            else if (b == Btn.Down) audio.Play("edge");
            else if (b == Btn.Up) { if (detailCards.Count > 0) { detailIdx = (detailCards.Count - 1) / DCols * DCols; SetZone(Zone.Detail); } else audio.Play("edge"); }
            else if (b == Btn.A) ((System.Action)hubBtns[actIdx].Tag)();
            else if (b == Btn.Y) ToggleFavorite(hubItem);
        }

        void RefreshDetail()
        {
            foreach (var c in detailCards) detailPanel.Children.Remove(c.Root);
            detailCards.Clear();
            var it = hubItem;
            if (it == null || it.Source == Source.App) return;
            bool steam = it.Source == Source.Steam;
            Card(U.IcCalendar, "Spielzeit", it.Playtime > 0 ? Playtime(it.Playtime) : "–", steam ? "Insgesamt laut Steam" : "Wird nur bei Steam erfasst", null);
            Card(U.IcHistory, "Zuletzt gespielt", it.LastPlayed > 0 ? Ago(it.LastPlayed) : "Noch nie",
                it.LastPlayed > 0 ? DateTimeOffset.FromUnixTimeSeconds(it.LastPlayed).LocalDateTime.ToString(Fmt("dddd, d. MMMM yyyy", "dddd, MMMM d, yyyy"), De) : "", null);
            if (it.SizeOnDisk > 0)
                Card(U.IcStorage, "Speicherplatz", Size(it.SizeOnDisk), it.InstallDir != null ? $"Laufwerk {System.IO.Path.GetPathRoot(it.InstallDir)?.TrimEnd('\\').ToUpperInvariant()}" : "", null);
            string dir = it.InstallDir ?? it.Cwd;
            if (dir != null && Directory.Exists(dir))
                Card(U.IcFolder, "Installationsordner", "Öffnen", Shorten(dir), () => OpenUri(dir));
            if (steam)
            {
                // Erfolge und Neuigkeiten kommen im Hintergrund dazu (siehe LoadDetailExtras)
                detailAch.TryGetValue(it.AppId, out var ach);
                Card(U.IcTrophy, "Erfolge", ach == null ? "–" : $"{ach.Unlocked} / {ach.Total}",
                    ach == null ? "Errungenschaften in Steam" : $"{(ach.Total > 0 ? ach.Unlocked * 100 / ach.Total : 0)} % freigeschaltet",
                    () => OpenBrowser($"https://steamcommunity.com/stats/{it.AppId}/achievements", it.Name, false));
                detailNews.TryGetValue(it.AppId, out var news);
                Card(U.IcBell, "Neuigkeiten", news?.Title ?? "Patchnotes und News", news != null ? news.Date.ToString(Fmt("d. MMMM yyyy", "MMMM d, yyyy"), De) : "Von Steam",
                    () => OpenBrowser(news?.Url ?? $"https://store.steampowered.com/news/app/{it.AppId}", it.Name, false));
                LoadDetailExtras(it);   // (Steam-Bibliothek bleibt im "…"-Menue, damit alles in zwei Reihen passt)
                Card(U.IcCamera, "Steam-Screenshots", "Anzeigen", "Screenshots aus Steam", () => OpenUri($"steam://open/screenshots/{it.AppId}"));
                Card(U.IcBag, "Store", "Im Store ansehen", "Angebote, Bewertungen, DLC", () => OpenBrowser($"https://store.steampowered.com/app/{it.AppId}/", it.Name, false));
            }
            UpdateDetailFocus(false);

            void Card(string icon, string label, string value, string sub, System.Action act)
            {
                int i = detailCards.Count;
                var b = FlatTile(DCardW, DCardH, icon, value, sub, () => { zone = Zone.Detail; detailIdx = i; UpdateHomeFocus(); act?.Invoke(); });
                var texts = (StackPanel)((Grid)b.Child).Children[1];
                texts.Children.Insert(0, U.Text(label, 17, FontWeights.Normal, U.White(0.65)));
                U.Place(b, (i % DCols) * (DCardW + DGap), (i / DCols) * (DCardH + DGap));
                var card = new DetailCard { Root = b, Act = act };
                detailCards.Add(card);
                detailPanel.Children.Add(b);
            }
        }

        /// <summary>Eigene Sammlungen (z. B. "Mit Freunden", "Angefangen"): Spiel hinein oder heraus.</summary>
        void ShowCollections(Item it)
        {
            var e = new List<(string, bool, System.Action)>();
            foreach (var (name, ids) in st.Collections.OrderBy(c => c.Key))
            {
                var n = name; var list = ids;
                e.Add((n, list.Contains(it.Id), () =>
                {
                    if (list.Remove(it.Id)) ShowToast($"„{it.Name}“ aus „{n}“ entfernt");
                    else { list.Add(it.Id); ShowToast($"„{it.Name}“ in „{n}“"); }
                    st.Save();
                }));
            }
            e.Add(("Neue Sammlung …", false, () => OpenEntry("Name der Sammlung", "", false, name =>
            {
                name = name.Trim();
                if (name.Length == 0) { EntryReject("Bitte gib einen Namen ein."); return false; }
                if (!st.Collections.TryGetValue(name, out var l)) st.Collections[name] = l = new List<string>();
                if (!l.Contains(it.Id)) l.Add(it.Id);
                st.Save();
                Delay(250, () => ShowToast($"„{it.Name}“ in „{name}“"));
                return true;
            })));
            ShowPopup("Sammlungen", e, 520, 300, 0);
        }

        readonly Dictionary<string, SteamExtras.Achievements> detailAch = new();
        readonly Dictionary<string, SteamExtras.News> detailNews = new();

        /// <summary>Erfolge und Neuigkeiten einmal pro Spiel laden; danach die Karten neu zeichnen.</summary>
        async void LoadDetailExtras(Item it)
        {
            var id = it.AppId;
            if (id == null || detailAch.ContainsKey(id) && detailNews.ContainsKey(id)) return;
            detailAch[id] = null; detailNews[id] = null;   // nur einmal anfragen
            var ach = await System.Threading.Tasks.Task.Run(() => SteamExtras.GetAchievements(id));
            var news = await SteamExtras.GetNews(id);
            detailAch[id] = ach; detailNews[id] = news;
            if (hubItem == it && (ach != null || news != null))
            {
                RefreshDetail();
                if (zone == Zone.Detail) UpdateHomeFocus();
            }
        }

        static string Shorten(string p) => p.Length <= 44 ? p : "…" + p[^43..];

        void UpdateDetailFocus(bool overlay)
        {
            for (int i = 0; i < detailCards.Count; i++)
            {
                StyleTile(detailCards[i].Root, !overlay && zone == Zone.Detail && i == detailIdx);
            }
        }

        void DetailInput(Btn b)
        {
            int n = detailCards.Count;
            if (n == 0 || b == Btn.B) { CloseHub(); return; }
            int col = detailIdx % DCols;
            int next = detailIdx;
            switch (b)
            {
                case Btn.Left: next = col > 0 ? detailIdx - 1 : -1; break;
                case Btn.Right: next = col < DCols - 1 && detailIdx + 1 < n ? detailIdx + 1 : -1; break;
                case Btn.Up:
                    next = detailIdx >= DCols ? detailIdx - DCols : -1; break;
                case Btn.Down:
                    if (detailIdx / DCols == (n - 1) / DCols) { zone = Zone.Actions; audio.Play("move"); UpdateHomeFocus(); return; }
                    next = detailIdx + DCols < n ? detailIdx + DCols : (detailIdx / DCols < (n - 1) / DCols ? n - 1 : -1); break;
                case Btn.A:
                    var act = detailCards[detailIdx].Act;
                    if (act == null) { audio.Play("edge"); return; }
                    audio.Play("select"); act(); return;
                case Btn.Y: ToggleFavorite(SelItem); return;
                default: return;
            }
            if (next < 0) { audio.Play("edge"); return; }
            detailIdx = next; audio.Play("move"); UpdateHomeFocus();
        }

        void OpenUri(string uri)
        {
            try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
            catch (Exception e) { Log.Write($"Öffnen {uri}: {e.Message}"); ShowToast("Konnte nicht geöffnet werden."); }
        }

        /// <summary>Das "…"-Menue eines Spiels oder einer App.</summary>
        void ShowOptions(Item it)
        {
            if (it == null || it == StoreItem) return;
            var e = new List<(string, bool, System.Action)>();
            if (!IsRunning(it)) e.Add((it.Source == Source.App ? "Öffnen" : "Spielen", false, () => Launch(it)));
            if (it == SuspendedApp)
            {
                e.Add(("Fortsetzen", false, ResumeBrowser));
                e.Add(($"{it.Name} schließen", false, () => { audio.Play("back"); CloseBrowser(); }));
            }
            else if (IsRunning(it))
            {
                e.Add(("Zurück zum Spiel", false, () => ResumeGame(it)));
                e.Add(("Spiel schließen", false, () => Confirm("Spiel schließen", $"„{it.Name}“ schließen? Nicht gespeicherter Fortschritt geht verloren.", "Schließen",
                    async () =>
                    {
                        ShowToast($"„{it.Name}“ wird geschlossen …");
                        if (await Running.QuitGame(it)) { await System.Threading.Tasks.Task.Delay(1500); CheckRunning(); ShowToast($"„{it.Name}“ wurde geschlossen"); }
                        else ShowToast($"„{it.Name}“ ließ sich nicht schließen.");
                    })));
            }
            e.Add((it.Favorite ? "Aus Favoriten entfernen" : "Zu Favoriten hinzufügen", false, () => ToggleFavorite(it)));
            if (it.Source != Source.App && currentProfile != null) e.Add(("Zu Sammlung hinzufügen …", false, () => ShowCollections(it)));
            if (it.Source != Source.App && !(HubOpen && screen == Screen.Home))
                e.Insert(1, ("Spielhub öffnen", false, () => OpenHub(it)));
            if (it.Source == Source.Steam)
            {
                e.Add(("In der Steam-Bibliothek öffnen", false, () => OpenUri($"steam://nav/games/details/{it.AppId}")));
                e.Add(("Im Store ansehen", false, () => OpenBrowser($"https://store.steampowered.com/app/{it.AppId}/", it.Name, false)));
            }
            string dir = it.InstallDir ?? it.Cwd;
            if (dir != null && Directory.Exists(dir)) e.Add(("Installationsordner öffnen", false, () => OpenUri(dir)));
            if (it.Source == Source.Steam)
                e.Add(("Spieldateien überprüfen", false, () => OpenUri($"steam://validate/{it.AppId}")));
            e.Add(("Auf der Startseite ausblenden", false, () =>
            {
                st.Hidden.Add(it.Id); st.Save();
                ShowToast($"„{it.Name}“ ausgeblendet. Zurückholen unter Einstellungen → System.");
                if (screen == Screen.Home) { if (HubOpen) zone = Zone.Row; BuildRow(true); }
            }));
            if (it.Source == Source.Steam)
                e.Add(("Deinstallieren …", false, () => Confirm("Deinstallieren", $"„{it.Name}“ über Steam deinstallieren? Steam fragt danach noch einmal nach.", "Deinstallieren",
                    () => OpenUri($"steam://uninstall/{it.AppId}"))));
            // mittig ueber der Seite, wie das Menue-Tasten-Fenster des Vorbilds
            double h = 70 + e.Count * 66;
            ShowPopup(it.Name, e, (W - 560) / 2, (H - h) / 2, 0);
        }
    }
}
