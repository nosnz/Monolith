using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Konsole
{
    /// <summary>
    /// Spielseite im Store: Beschreibung, Preis und die Knoepfe Kaufen / Installieren (bzw. Spielen).
    /// Gekauft wird auf Steams Kaufseite im eingebauten Browser, installiert ueber Steam. Steams kurzes
    /// Installationsfenster bedient Monolith mit dem Controller und kommt danach von selbst zurueck.
    /// </summary>
    public partial class MainWindow
    {
        bool storeDetailOpen, storeReloadAfterBrowser;
        StoreGame detailGame;
        Canvas detailPanel2; TranslateTransform pageShift;
        StackPanel detailButtons, pageThumbs, pageMore;
        TextBlock detailDesc, detailInfo, pageReviews;
        Border pageFrame; Image pageVideo; TextBlock pageMediaHint;
        readonly List<(Border box, TextBlock text, System.Action act)> detailBtns = new();
        readonly List<(Border box, string full, bool trailer)> pageMedia = new();
        int detailBtnIdx, pageZone, pageMediaIdx;   // Zone 0 = Knoepfe, 1 = Trailer/Bilder, 2 = Text darunter
        double pageScroll;
        const double FrameX = 1110, FrameY = 200, FrameW = 708, FrameH = 398, PMoreY = 970;
        TextBlock pageTitle; Border pagePoster; WrapPanel pageTags; Canvas pageScrollBox;

        void BuildStorePage()
        {
            pageTitle = U.Text("", 50, FontWeights.SemiBold); pageTitle.Width = 1400; pageTitle.TextTrimming = TextTrimming.CharacterEllipsis;
            U.Place(pageTitle, HX, 62);
            pageReviews = U.Text("", 20, FontWeights.Normal, U.White(0.85));
            U.Place(pageReviews, HX, 134);
            pagePoster = new Border { Width = 360, Height = 540, CornerRadius = R4, Background = TileBg };
            U.Place(pagePoster, HX, FrameY);
            // Mitte: Merkmale und Beschreibung
            pageTags = new WrapPanel { Width = 570 };
            detailDesc = U.Text("", 21, FontWeights.Normal, U.White(0.9));
            detailDesc.TextWrapping = TextWrapping.Wrap; detailDesc.Width = 560; detailDesc.MaxHeight = 340; detailDesc.LineHeight = 31; detailDesc.TextTrimming = TextTrimming.WordEllipsis;
            detailInfo = U.Text("", 18, FontWeights.Normal, U.White(0.65)); detailInfo.Width = 560; detailInfo.TextWrapping = TextWrapping.Wrap;
            var mid = new StackPanel { Children = { pageTags, Spacer(10), detailDesc, Spacer(18), detailInfo } };
            U.Place(mid, HX + 400, FrameY);

            // rechts: Trailer / Bild, darunter die Vorschaubilder (Trailer zuerst)
            pageVideo = new Image { Stretch = Stretch.UniformToFill, Opacity = 0 };
            pageMediaHint = U.Text("", 17, FontWeights.SemiBold);
            var hintBox = new Border { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12), Padding = new Thickness(12, 4, 12, 5), CornerRadius = R4, Background = U.Black(0.65), Child = pageMediaHint };
            pageFrame = new Border { Width = FrameW, Height = FrameH, CornerRadius = R4, Background = TileBg, ClipToBounds = true, BorderThickness = new Thickness(4), BorderBrush = Brushes.Transparent,
                Child = new Grid { Children = { pageVideo, hintBox } } };
            U.Place(pageFrame, FrameX, FrameY);
            pageThumbs = new StackPanel { Orientation = Orientation.Horizontal };
            U.Place(pageThumbs, FrameX, FrameY + FrameH + 14);

            // Aktionsleiste ueber die ganze Breite
            var strip = new System.Windows.Shapes.Rectangle { Width = W + 4000, Height = 136, Fill = U.Hex("#161616") };
            U.Place(strip, -2000, 790);
            detailButtons = new StackPanel { Orientation = Orientation.Horizontal };
            U.Place(detailButtons, HX, 822);

            // unten: Ueber das Spiel, Merkmale, Sprachen, Systemanforderungen
            pageMore = new StackPanel { Width = W - 2 * HX };
            U.Place(pageMore, HX, PMoreY);

            pageShift = new TranslateTransform();
            pageScrollBox = new Canvas { Width = W, Height = H, RenderTransform = pageShift, Children = { pageTitle, pageReviews, pagePoster, mid, pageFrame, pageThumbs, strip, detailButtons, pageMore } };
            var bg = new System.Windows.Shapes.Rectangle { Width = W + 4000, Height = H + 4000, Fill = PageBg };
            U.Place(bg, -2000, -2000);
            detailPanel2 = new Canvas { Width = W, Height = H, Visibility = Visibility.Collapsed, Children = { bg, pageScrollBox } };
            storeView.Children.Add(detailPanel2);
        }

        async void LoadPagePoster(StoreGame g)
        {
            pagePoster.Background = TileBg;
            var src = await Art.Get(new Item { Id = "store:" + g.AppId, Name = g.Name, Source = Source.Steam, AppId = g.AppId }, "capsule", 600);
            if (detailGame != g) return;
            if (src != null) pagePoster.Background = new ImageBrush(src) { Stretch = Stretch.UniformToFill };
            else LoadStoreImage(pagePoster, g.Image);
        }

        static FrameworkElement Spacer(double h) => new Border { Height = h };

        void OpenStoreDetail(StoreGame g)
        {
            detailGame = g;
            if (detailPanel2 == null) BuildStorePage();
            storeDetailOpen = true;
            audio.Play("select");
            detailDesc.Text = "…"; detailInfo.Text = ""; pageReviews.Text = "";
            pageThumbs.Children.Clear(); pageMedia.Clear(); pageMore.Children.Clear();
            pageVideo.Opacity = 0; pageFrame.Background = TileBg; pageMediaHint.Text = "";
            pageZone = 0; pageScroll = 0; pageShift.Y = 0;
            pageTitle.Text = g.Name; pageTags.Children.Clear();
            LoadPagePoster(g);
            BuildDetailButtons(g);
            detailPanel2.Visibility = Visibility.Visible;
            bool flew = FlyCardToFrame();
            U.To(detailPanel2, OpacityProperty, 1, 300, U.Soft, flew ? 140 : 0, 0);
            UpdatePageFocus();
            UpdateHints();
            LoadStoreDetails(g);
        }

        /// <summary>
        /// Uebergang wie auf der Konsole: das Bild der gewaehlten Karte fliegt an seinen Platz auf der Spielseite
        /// und bleibt dort stehen, bis Trailer oder Screenshot geladen sind. false = keine Karte mit Bild.
        /// </summary>
        bool FlyCardToFrame()
        {
            try
            {
                if (S.ReduceMotion || storeRow >= storeRows.Count) return false;
                var r = storeRows[storeRow];
                if (r.Idx >= r.Imgs.Count || r.Imgs[r.Idx].img.Background is not ImageBrush ib) return false;
                var src = r.Imgs[r.Idx].img;
                var p = src.TranslatePoint(new Point(0, 0), stage);
                var move = new TranslateTransform(p.X, p.Y);
                var fly = new Border
                {
                    Width = src.ActualWidth, Height = src.ActualHeight, CornerRadius = R4, Background = ib, IsHitTestVisible = false,
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, RenderTransform = move,
                };
                stage.Children.Add(fly);
                pageFrame.Background = ib;   // Platzhalter im Rahmen, bis Trailer/Screenshot da ist
                pageFrame.Opacity = 0;
                const int ms = 480;
                U.To(move, TranslateTransform.XProperty, FrameX, ms, U.Out);
                U.To(move, TranslateTransform.YProperty, FrameY, ms, U.Out);
                U.To(fly, WidthProperty, FrameW, ms, U.Out);
                U.To(fly, HeightProperty, FrameH, ms, U.Out);
                Delay(ms - 40, () =>
                {
                    pageFrame.Opacity = 1;
                    U.To(fly, OpacityProperty, 0, 160, U.Soft, 0, null, () => stage.Children.Remove(fly));
                });
                return true;
            }
            catch (Exception e) { Log.Write("Übergang: " + e.Message); pageFrame.Opacity = 1; return false; }
        }

        void CloseStoreDetail()
        {
            storeDetailOpen = false;
            ++trailerToken; DisposeTrailerPlayer();   // Trailer der Seite stoppen
            audio.SetPaused(!IsActive);               // Menuemusik wieder an (war waehrend Trailer-Ton aus)
            audio.Play("back");
            U.To(detailPanel2, OpacityProperty, 0, 200, U.Soft, 0, null, () => { if (!storeDetailOpen) detailPanel2.Visibility = Visibility.Collapsed; });
            UpdateStoreFocus();
        }

        void UpdatePageFocus()
        {
            UpdateDetailButtons();
            pageFrame.BorderBrush = pageZone == 1 ? U.Focus : Brushes.Transparent;
            for (int i = 0; i < pageMedia.Count; i++)
                pageMedia[i].box.BorderBrush = pageZone == 1 && i == pageMediaIdx ? U.Focus : i == pageMediaIdx ? U.White(0.5) : Brushes.Transparent;
            // nach unten scrollen, wenn man im Text ist
            double y = pageZone == 2 ? -pageScroll - PMoreY + 120 : 0;
            U.To(pageShift, TranslateTransform.YProperty, y, 450, U.Out);
        }

        /// <summary>Trailer bzw. Screenshot im grossen Rahmen zeigen.</summary>
        async void ShowPageMedia(int idx)
        {
            if (idx < 0 || idx >= pageMedia.Count || detailGame == null) return;
            pageMediaIdx = idx;
            var m = pageMedia[idx];
            var g = detailGame;
            int token = ++trailerToken;
            DisposeTrailerPlayer();
            audio.SetPaused(!IsActive);
            if (m.trailer)
            {
                pageMediaHint.Text = "▶  Trailer";
                var url = await TrailerUrl(g.AppId);
                if (token != trailerToken || detailGame != g || url == null) return;
                PlayTrailer(url, token, pageVideo, true);
            }
            else
            {
                pageMediaHint.Text = $"{idx + (pageMedia[0].trailer ? 0 : 1)} / {pageMedia.Count(x => !x.trailer)}";
                U.To(pageVideo, OpacityProperty, 0, 200, U.Soft);
                LoadStoreImage(pageFrame, m.full, 1280);
            }
            UpdatePageFocus();
        }

        void BuildDetailButtons(StoreGame g)
        {
            detailButtons.Children.Clear(); detailBtns.Clear();
            void AddBtn(string label, System.Action act)
            {
                var t = U.Text(label, 24, FontWeights.SemiBold);
                t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center;
                var b = new Border { MinWidth = 260, Height = 70, Padding = new Thickness(30, 0, 30, 0), Margin = new Thickness(0, 0, 18, 0), CornerRadius = R4, Background = TileBg, BorderThickness = new Thickness(4), Child = t };
                detailBtns.Add((b, t, act));
                detailButtons.Children.Add(b);
            }
            var installed = items.FirstOrDefault(i => i.Source == Source.Steam && i.AppId == g.AppId);
            bool? owned = ownedApps == null ? null : ownedApps.Contains(g.AppId);   // null = nicht bei Steam angemeldet
            if (installed != null) AddBtn("Spielen", () => { CloseStore(); Launch(installed); });
            else if (owned == true) AddBtn("Installieren", () => ChooseDriveAndInstall(g.AppId, g.Name));
            else
            {
                AddBtn("Kaufen", () =>
                {
                    storeReloadAfterBrowser = true;   // nach dem Kauf: Store neu laden, dann steht hier "Installieren"
                    OpenBrowser($"https://store.steampowered.com/app/{g.AppId}/", g.Name, false);
                });
                if (owned == null) AddBtn("Installieren", () => ChooseDriveAndInstall(g.AppId, g.Name));   // Besitz unbekannt
            }
            AddBtn("Store-Seite", () => OpenBrowser($"https://store.steampowered.com/app/{g.AppId}/", g.Name, false));
            detailBtnIdx = 0;
            UpdateDetailButtons();
        }

        void UpdateDetailButtons()
        {
            for (int i = 0; i < detailBtns.Count; i++)
            {
                bool f = i == detailBtnIdx && pageZone == 0;
                StyleTile(detailBtns[i].box, f);
                if (i == 0) { detailBtns[0].box.Background = U.Fill; if (f) detailBtns[0].box.BorderBrush = Brushes.White; }
            }
        }

        /// <summary>HTML aus dem Store (Beschreibung, Anforderungen) in lesbaren Text.</summary>
        static string Plain(string html)
        {
            if (string.IsNullOrEmpty(html)) return "";
            var t = System.Text.RegularExpressions.Regex.Replace(html, @"<\s*(br|/p|/li|/h\d|/div)\s*/?>", "\n", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            t = System.Text.RegularExpressions.Regex.Replace(t, @"<\s*li\s*>", "• ", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            t = System.Text.RegularExpressions.Regex.Replace(t, "<[^>]+>", "");
            t = System.Net.WebUtility.HtmlDecode(t);
            t = System.Text.RegularExpressions.Regex.Replace(t, @"[ \t]+", " ");
            t = System.Text.RegularExpressions.Regex.Replace(t, @"\n\s*\n+", "\n\n");
            return t.Trim();
        }

        void AddSection(string title, string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            var h = U.Text(title, 27, FontWeights.SemiBold); h.Margin = new Thickness(0, 30, 0, 12);
            var b = U.Text(text, 22, FontWeights.Normal, U.White(0.8)); b.TextWrapping = TextWrapping.Wrap; b.Width = 1500;
            pageMore.Children.Add(h); pageMore.Children.Add(b);
        }

        async void LoadStoreDetails(StoreGame g)
        {
            var lang = L.Code == "en" ? "english" : "german";
            try
            {
                var json = await StoreHttp.GetStringAsync($"https://store.steampowered.com/api/appdetails?appids={g.AppId}&cc={StoreCountry()}&l={lang}");
                if (detailGame != g) return;
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement.GetProperty(g.AppId);
                if (!root.GetProperty("success").GetBoolean()) { detailDesc.Text = ""; return; }
                var d = root.GetProperty("data");
                string S(string k) => d.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                IEnumerable<string> List(string k, string field = "description") =>
                    d.TryGetProperty(k, out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() : x.TryGetProperty(field, out var f) ? f.GetString() : null).Where(s => s != null) : Enumerable.Empty<string>();

                detailDesc.Text = System.Net.WebUtility.HtmlDecode(S("short_description") ?? "");
                var info = new List<string>();
                foreach (var x in List("genres").Take(4)) pageTags.Children.Add(Tag(x));
                var devs = string.Join(", ", List("developers").Take(2)); if (devs.Length > 0) info.Add(devs);
                if (d.TryGetProperty("release_date", out var rd) && rd.TryGetProperty("date", out var date)) info.Add(date.GetString());
                detailInfo.Text = string.Join("   ·   ", info.Where(s => !string.IsNullOrWhiteSpace(s)));
                if (d.TryGetProperty("metacritic", out var mc) && mc.TryGetProperty("score", out var score))
                    pageReviews.Text = (pageReviews.Text.Length > 0 ? pageReviews.Text + "   ·   " : "") + $"Metacritic {score.GetInt32()}";

                // Trailer (falls vorhanden) und Screenshots
                bool hasMovie = d.TryGetProperty("movies", out var mv) && mv.GetArrayLength() > 0;
                void Thumb(string thumb, string full, bool trailer)
                {
                    var box = new Border { Width = 108, Height = 61, Margin = new Thickness(0, 0, 10, 0), CornerRadius = R4, BorderThickness = new Thickness(2.5), Background = U.White(0.08), ClipToBounds = true };
                    if (thumb != null) LoadStoreImage(box, thumb);
                    if (trailer) box.Child = new Viewbox { Margin = new Thickness(16), Child = U.Text("▶", 40, FontWeights.Normal) };
                    pageMedia.Add((box, full, trailer));
                    pageThumbs.Children.Add(box);
                }
                if (hasMovie) Thumb(mv[0].TryGetProperty("thumbnail", out var mt) ? mt.GetString() : null, null, true);
                if (d.TryGetProperty("screenshots", out var shots))
                    foreach (var s in shots.EnumerateArray().Take(hasMovie ? 5 : 6))
                        Thumb(s.GetProperty("path_thumbnail").GetString(), s.GetProperty("path_full").GetString(), false);
                if (pageMedia.Count > 0) ShowPageMedia(0);

                // weiter unten
                AddSection("Über das Spiel", Plain(S("about_the_game") ?? S("detailed_description")));
                AddSection("Merkmale", string.Join("   ·   ", List("categories").Take(12)));
                var lang2 = Plain(S("supported_languages")); if (lang2.Length > 400) lang2 = lang2[..400] + " …";
                AddSection("Sprachen", lang2);
                if (d.TryGetProperty("pc_requirements", out var req) && req.ValueKind == JsonValueKind.Object && req.TryGetProperty("minimum", out var min))
                    AddSection("Systemanforderungen", Plain(min.GetString()));
                var pubs = string.Join(", ", List("publishers").Take(2));
                if (pubs.Length > 0) AddSection("Publisher", pubs);
            }
            catch (Exception e) { Log.Write("Store-Details: " + e.Message); if (detailGame == g) detailDesc.Text = ""; }

            // Bewertungen (wie "Sehr positiv · 12.345 Rezensionen")
            try
            {
                var json = await StoreHttp.GetStringAsync($"https://store.steampowered.com/appreviews/{g.AppId}?json=1&language=all&purchase_type=all&num_per_page=0&l={lang}");
                if (detailGame != g || !json.TrimStart().StartsWith("{")) return;   // Steam antwortet bei Last manchmal mit einer HTML-Seite
                using var doc = JsonDocument.Parse(json);
                var q = doc.RootElement.GetProperty("query_summary");
                var desc = q.TryGetProperty("review_score_desc", out var rs) ? rs.GetString() : null;
                int total = q.TryGetProperty("total_reviews", out var tr) ? tr.GetInt32() : 0;
                if (!string.IsNullOrEmpty(desc) && total > 0)
                    pageReviews.Text = $"{desc}   ·   {total.ToString("N0", De)} Rezensionen" + (pageReviews.Text.Length > 0 ? "   ·   " + pageReviews.Text : "");
            }
            catch (Exception e) { Log.Write("Rezensionen: " + e.Message); }
        }

        void StoreDetailInput(Btn b)
        {
            if (b == Btn.B) { CloseStoreDetail(); return; }
            switch (pageZone)
            {
                case 0:   // Knoepfe
                    if (b is Btn.Left or Btn.Right)
                    {
                        int n = detailBtnIdx + (b == Btn.Left ? -1 : 1);
                        if (n < 0 || n >= detailBtns.Count) { audio.Play("edge"); return; }
                        detailBtnIdx = n; audio.Play("move"); UpdatePageFocus(); return;
                    }
                    if (b == Btn.A) { audio.Play("select"); detailBtns[detailBtnIdx].act(); return; }
                    if (b == Btn.Up && pageMedia.Count > 0) { pageZone = 1; audio.Play("move"); UpdatePageFocus(); }
                    else if (b == Btn.Down) { pageZone = 0; audio.Play("move"); UpdatePageFocus(); }
                    else if (b == Btn.Up) audio.Play("edge");
                    return;
                case 1:   // Trailer und Screenshots
                    if (b is Btn.Left or Btn.Right)
                    {
                        int n = pageMediaIdx + (b == Btn.Left ? -1 : 1);
                        if (n < 0 || n >= pageMedia.Count) { audio.Play("edge"); return; }
                        audio.Play("move"); ShowPageMedia(n); return;
                    }
                    if (b == Btn.Up) { audio.Play("edge"); return; }
                    if (b == Btn.Down) { pageZone = 2; pageScroll = 0; audio.Play("move"); UpdatePageFocus(); return; }
                    if (b == Btn.A && trailerPlayer != null) { trailerPlayer.IsMuted = !trailerPlayer.IsMuted; audio.SetPaused(!trailerPlayer.IsMuted); return; }   // Ton an/aus
                    return;
                default:  // Text darunter: blaettern
                    double max = Math.Max(0, pageMore.ActualHeight - 700);
                    if (b == Btn.Down)
                    {
                        if (pageScroll >= max) { audio.Play("edge"); return; }
                        pageScroll = Math.Min(max, pageScroll + 320); audio.Play("move"); UpdatePageFocus(); return;
                    }
                    if (b == Btn.Up)
                    {
                        if (pageScroll <= 0) { pageZone = 0; }
                        else pageScroll = Math.Max(0, pageScroll - 320);
                        audio.Play("move"); UpdatePageFocus(); return;
                    }
                    return;
            }
        }

        // ---------------------------------------------------------------- Installieren ueber Steam

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);

        IntPtr steamDialog;
        bool installWatch;

        /// <summary>Steam soll das Spiel installieren. Steams Fenster dafuer wird mit dem Controller bedient.</summary>
        void InstallFromSteam(string appId, string name, string folder = null)
        {
            if (Library.SteamRoot == null) { ShowToast("Steam ist nicht installiert."); return; }
            if (storeDetailOpen) CloseStoreDetail();
            try { Process.Start(new ProcessStartInfo($"steam://install/{appId}") { UseShellExecute = true }); }
            catch (Exception e) { Log.Write("Installieren: " + e.Message); ShowToast("Steam konnte nicht gestartet werden."); return; }
            // Steam laesst sich das Ziel nicht von aussen vorgeben: im Steam-Fenster das gewaehlte Laufwerk nehmen
            ShowToast(folder != null && Library.SteamLibraryFolders().Count > 1
                ? $"Im Steam-Fenster unter „Installationsort“ {System.IO.Path.GetPathRoot(folder)} wählen (Steuerkreuz), dann A."
                : "Steam öffnet das Installationsfenster. A bestätigt, B bricht ab.");
            Log.Write($"Installation angefordert: {name} ({appId})");
            steamDialog = IntPtr.Zero;
            installWatch = true;
            var started = DateTime.Now;
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            timer.Tick += (_, _) =>
            {
                var fg = GetForegroundWindow();
                if (steamDialog == IntPtr.Zero)
                {
                    // auf Steams Fenster warten (gehoert zu steam.exe oder steamwebhelper.exe)
                    if (IsSteamWindow(fg)) steamDialog = fg;
                    else if ((DateTime.Now - started).TotalSeconds > 20) Finish(false);
                    return;
                }
                // Fenster zu (oder nicht mehr vorne): fertig, zurueck zu Monolith
                if (!IsWindow(steamDialog) || !IsSteamWindow(fg) || (DateTime.Now - started).TotalMinutes > 3) Finish(true);
            };
            timer.Start();

            void Finish(bool sawDialog)
            {
                timer.Stop();
                installWatch = false; steamDialog = IntPtr.Zero;
                BringToFront();
                if (sawDialog) Delay(600, () => { ShowToast($"„{name}“: Fortschritt unter Downloads im Guide"); });
                else ShowToast("Steam hat kein Installationsfenster gezeigt. Ist das Spiel schon in deiner Bibliothek?");
            }
        }

        static bool IsSteamWindow(IntPtr h)
        {
            if (h == IntPtr.Zero) return false;
            GetWindowThreadProcessId(h, out var pid);
            try { var n = Process.GetProcessById(pid).ProcessName.ToLowerInvariant(); return n is "steam" or "steamwebhelper"; }
            catch { return false; }
        }

        /// <summary>Controller, waehrend Steams Installationsfenster vorne ist: A = bestaetigen (Enter), B = abbrechen (Esc).</summary>
        void SteamDialogButton(Btn b)
        {
            if (!installWatch || steamDialog == IntPtr.Zero || !IsSteamWindow(GetForegroundWindow())) return;
            if (b == Btn.A) PressKey(0x0D);
            else if (b == Btn.B) PressKey(0x1B);
            else if (b is Btn.Up or Btn.Down or Btn.Left or Btn.Right) PressKey(b switch { Btn.Up => 0x26, Btn.Down => 0x28, Btn.Left => 0x25, _ => 0x27 }, true);
        }
    }
}
