using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Konsole
{
    /// <summary>
    /// Store wie auf der Konsole: Reihen mit Angeboten, Bestsellern, Neuheiten und kommenden Spielen aus dem
    /// Steam-Store (oeffentliche Store-Schnittstelle), grosses Bild des gewaehlten Spiels, Suche.
    /// Gekauft und installiert wird ueber Steam (Store-Seite im eingebauten Browser).
    /// </summary>
    public partial class MainWindow
    {
        sealed record StoreGame(string AppId, string Name, int Discount, int Final, int Original, string Currency, string Image);
        sealed class StoreRow { public string Title; public List<StoreGame> Games = new(); public TranslateTransform Shift; public List<Border> Cards = new(); public int Idx; public List<(Border img, string url)> Imgs = new(); public int Loaded; }

        Canvas storeView; StackPanel storeRowsPanel, storeRailPanel; TranslateTransform storeRowsShift;
        TextBlock storeStatus;
        readonly List<StoreRow> storeRows = new();
        readonly List<(RailItem item, System.Action act)> storeRail = new();
        int storeRow, storeRailIdx; bool storeInRail; double storeOff;
        static readonly HttpClient StoreHttp = new() { Timeout = TimeSpan.FromSeconds(10) };

        // erste Reihe als Mosaik: eine grosse Kachel, daneben je zwei kleine uebereinander; darunter normale Reihen
        const double SCardW = 308, SCardH = 142, SGap = 16, SBigW = 640, SBigH = 300, SRowH = 296, SHeroH = 392;
        static int SCol(int r, int i) => r == 0 ? (i + 1) / 2 : i;
        static double SX(int r, int i) => r == 0 ? (i == 0 ? 0 : SBigW + SGap + (SCol(0, i) - 1) * (SCardW + SGap)) : i * (SCardW + SGap);

        void BuildStore()
        {
            storeView = NewPage(true);
            RailProfile(storeView);
            storeRailPanel = new StackPanel();
            U.Place(storeRailPanel, 30, 170);
            storeView.Children.Add(storeRailPanel);
            storeStatus = U.Text("", 24, FontWeights.Normal, U.White(0.7));
            U.Place(storeStatus, PageX, 460);
            storeView.Children.Add(storeStatus);
            storeRowsShift = new TranslateTransform();
            storeRowsPanel = new StackPanel { RenderTransform = storeRowsShift };
            Viewport(storeView, PageX, 110, W - PageX, H - 200, storeRowsPanel);
            BuildStoreRail();
        }

        void BuildStoreRail()
        {
            storeRail.Clear(); storeRailPanel.Children.Clear();
            void Add(string icon, string label, System.Action act)
            {
                int idx = storeRail.Count;
                var r = MakeRailItem(label, icon, label, null, () => { storeInRail = true; storeRailIdx = idx; UpdateStoreFocus(); audio.Play("select"); act(); });
                r.Box.Margin = new Thickness(0, 0, 0, 2);
                storeRail.Add((r, act)); storeRailPanel.Children.Add(r.Box);
            }
            Add(U.IcSearch, "Suchen", SearchStore);
            Add(U.IcHome, "Startseite", () => _ = LoadStore(null));
            for (int i = 0; i < storeRows.Count; i++)
            {
                int row = i;
                var t = storeRows[i].Title;
                Add(t switch { "Angebote" => U.IcTag, "Bestseller" => U.IcStar, "Neuheiten" => U.IcBolt, "Demnächst" => U.IcCalendar, "Im Besitz" => U.IcLibrary, _ => U.IcList }, t, () => { storeInRail = false; storeRow = row; UpdateStoreFocus(); });
            }
            Add(U.IcHeart, "Wunschliste", OpenWishlist);
            storeRailIdx = Math.Clamp(storeRailIdx, 0, storeRail.Count - 1);
        }

        void OpenWishlist() => OpenBrowser("https://store.steampowered.com/wishlist/", "Wunschliste", false);

        void SearchStore() => OpenEntry("Im Store suchen", "", false, q =>
        {
            q = q.Trim();
            _ = LoadStore(q.Length == 0 ? null : q);
            return true;
        });

        void OpenStore()
        {
            GoHome();
            if (screen != Screen.Home) return;
            if (storeView == null) BuildStore();
            EnterPage(Screen.Store, storeView);
            UpdateHints();
            if (storeRows.Count == 0) _ = LoadStore(null); else UpdateStoreFocus();
        }

        void CloseStore() { if (screen == Screen.Store) LeavePage(Screen.Store, storeView); }

        /// <summary>Land fuer Preise und Waehrung: aus den Windows-Regionseinstellungen, nicht aus der Sprache.</summary>
        static string StoreCountry()
        {
            try { return Windows.System.UserProfile.GlobalizationPreferences.HomeGeographicRegion ?? "DE"; } catch { return "DE"; }
        }

        async Task LoadStore(string search)
        {
            storeStatus.Text = "Store wird geladen …";
            storeRowsPanel.Opacity = 0.25;
            var rows = new List<StoreRow>();
            var lang = L.Code == "en" ? "english" : "german";
            var cc = StoreCountry();
            try
            {
                if (search != null)
                {
                    var json = await StoreHttp.GetStringAsync($"https://store.steampowered.com/api/storesearch/?term={Uri.EscapeDataString(search)}&l={lang}&cc={cc}");
                    using var doc = JsonDocument.Parse(json);
                    var row = new StoreRow { Title = $"Suche: „{search}“" };
                    foreach (var x in doc.RootElement.GetProperty("items").EnumerateArray())
                    {
                        int fin = 0, orig = 0; string cur = "";
                        if (x.TryGetProperty("price", out var p))
                        {
                            fin = p.GetProperty("final").GetInt32(); orig = p.GetProperty("initial").GetInt32(); cur = p.GetProperty("currency").GetString();
                        }
                        var id = x.GetProperty("id").GetInt32().ToString();
                        row.Games.Add(new StoreGame(id, x.GetProperty("name").GetString(), orig > 0 ? (orig - fin) * 100 / orig : 0, fin, orig, cur, HeaderUrl(id)));
                    }
                    if (row.Games.Count > 0) rows.Add(row);
                }
                else
                {
                    var json = await StoreHttp.GetStringAsync($"https://store.steampowered.com/api/featuredcategories?cc={cc}&l={lang}");
                    using var doc = JsonDocument.Parse(json);
                    foreach (var (key, title) in new[] { ("specials", "Angebote"), ("top_sellers", "Bestseller"), ("new_releases", "Neuheiten"), ("coming_soon", "Demnächst") })
                    {
                        if (!doc.RootElement.TryGetProperty(key, out var cat) || !cat.TryGetProperty("items", out var arr)) continue;
                        var row = new StoreRow { Title = title };
                        var seen = new HashSet<string>();
                        foreach (var x in arr.EnumerateArray())
                        {
                            var id = x.GetProperty("id").GetInt32().ToString();
                            if (!seen.Add(id)) continue;
                            int I(string k) => x.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;
                            string S(string k) => x.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                            row.Games.Add(new StoreGame(id, S("name") ?? "?", I("discount_percent"), I("final_price"), I("original_price"), S("currency") ?? "", S("header_image") ?? HeaderUrl(id)));
                        }
                        if (row.Games.Count > 0) rows.Add(row);
                    }
                }
            }
            catch (Exception e)
            {
                Log.Write("Store: " + e.Message);
                storeRowsPanel.Children.Clear(); storeRows.Clear(); BuildStoreRail();
                storeStatus.Text = "Der Store ist gerade nicht erreichbar. Bist du mit dem Internet verbunden?";
                return;
            }
            if (search == null)   // eigene, noch nicht installierte Spiele gleich unter dem Mosaik
            {
                var own = Demo.On ? null : await OwnedRow();
                if (own != null) rows.Insert(Math.Min(1, rows.Count), own);
            }
            if (rows.Count == 0) { storeRowsPanel.Children.Clear(); storeRows.Clear(); BuildStoreRail(); storeStatus.Text = search != null ? $"Nichts gefunden für „{search}“." : "Der Store ist gerade nicht erreichbar."; return; }
            storeStatus.Text = "";
            RenderStore(rows);
        }

        static string HeaderUrl(string id) => $"https://shared.akamai.steamstatic.com/store_item_assets/steam/apps/{id}/header.jpg";

        void RenderStore(List<StoreRow> rows)
        {
            storeRows.Clear();
            storeRowsPanel.Children.Clear(); storeRowsPanel.Opacity = 1;
            for (int ri = 0; ri < rows.Count; ri++)
            {
                var r = rows[ri];
                var title = U.Text(r.Title, 25, FontWeights.SemiBold);
                title.Margin = new Thickness(0, 0, 0, 14);
                r.Shift = new TranslateTransform();
                var strip = new Canvas { RenderTransform = r.Shift };
                int i = 0;
                foreach (var g in r.Title == "Im Besitz" ? r.Games : r.Games.Take(ri == 0 ? 13 : 20))   // "Im Besitz" zeigt alle Spiele
                {
                    bool hero = ri == 0, big = hero && i == 0;
                    double w = big ? SBigW : SCardW, h = big ? SBigH : SCardH;
                    var img = new Border { CornerRadius = R4, Background = g.Image != null ? U.Shimmer : TileBg };
                    r.Imgs.Add((img, g.Image));   // Bilder erst laden, wenn man in die Naehe kommt (siehe LoadRowImages)
                    if (g.Image == null) img.Child = new Viewbox { Margin = new Thickness(44), Child = U.Icon(U.IcUser, 24, Brushes.White) };   // z. B. "Bei Steam anmelden"
                    var ring = new Border { Margin = new Thickness(-7), BorderThickness = new Thickness(4), BorderBrush = U.Focus, CornerRadius = new CornerRadius(8), Opacity = 0 };
                    var box = new Grid { Width = w, Height = h, Children = { ring, img } };
                    var name = U.Text(g.Name, big ? 25 : 18, FontWeights.SemiBold); name.TextTrimming = TextTrimming.CharacterEllipsis; name.MaxWidth = w - (hero ? 32 : 0);
                    var price = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
                    if (g.Discount > 0)
                        price.Children.Add(new Border { Background = U.Fill, CornerRadius = new CornerRadius(2), Padding = new Thickness(7, 0, 7, 1), Margin = new Thickness(0, 0, 10, 0), Child = U.Text($"−{g.Discount} %", 16, FontWeights.SemiBold) });
                    price.Children.Add(U.Text(PriceText(g), 16, FontWeights.Normal, U.White(0.8)));
                    var card = new Canvas { Width = w, Height = h, Cursor = Cursors.Hand, Children = { box } };
                    if (hero)
                    {
                        var fade = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(230, 0, 0, 0), 90);
                        box.Children.Add(new Border { VerticalAlignment = VerticalAlignment.Bottom, Height = big ? 130 : 92, CornerRadius = new CornerRadius(0, 0, 4, 4), Background = U.Frozen(fade) });
                        box.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(16, 0, 16, 11), Children = { name, price } });
                    }
                    else
                    {
                        var text = new StackPanel { Width = w, Children = { name, price } };
                        U.Place(text, 0, h + 12); card.Children.Add(text);
                    }
                    U.Place(card, SX(ri, i), hero && i > 0 ? (i - 1) % 2 * (SCardH + SGap) : 0);
                    int rr = ri, ii = i;
                    card.MouseLeftButtonUp += (_, _) => { storeInRail = false; storeRow = rr; r.Idx = ii; UpdateStoreFocus(); StoreInput(Btn.A); };
                    r.Cards.Add(ring);
                    strip.Children.Add(card);
                    i++;
                }
                storeRowsPanel.Children.Add(new StackPanel { Height = ri == 0 ? SHeroH : SRowH, Children = { title, strip } });
                storeRows.Add(r);
            }
            storeRow = 0; storeInRail = false; storeOff = 0;
            BuildStoreRail();
            UpdateStoreFocus();
        }

        /// <summary>Bilder einer Reihe bis kurz hinter die gewaehlte Karte laden (lange Reihen bleiben so fluessig).</summary>
        void LoadRowImages(StoreRow r, int idx)
        {
            int until = Math.Min(r.Imgs.Count, idx + 10);
            for (; r.Loaded < until; r.Loaded++) LoadStoreImage(r.Imgs[r.Loaded].img, r.Imgs[r.Loaded].url);
        }

        static string PriceText(StoreGame g)
        {
            if (g.Final == -1) return g.AppId == "login" ? "Zeigt deine Spiele" : g.Original == 1 ? "Installiert" : "Bereit zum Installieren";
            if (g.Final <= 0 && g.Original <= 0) return "Kostenlos oder bald erhältlich";
            var c = g.Currency switch { "EUR" => "€", "USD" => "$", "GBP" => "£", _ => g.Currency };
            string P(int cents) => (cents / 100.0).ToString("0.00", De) + " " + c;
            return g.Discount > 0 ? $"{P(g.Final)}   statt {P(g.Original)}" : P(g.Final);
        }

        static readonly Dictionary<string, ImageSource> storeImages = new();

        async void LoadStoreImage(Border target, string url, int decode = 460)
        {
            if (url == null) return;
            var key = url + "|" + decode;
            if (storeImages.TryGetValue(key, out var cached)) { target.Background = new ImageBrush(cached) { Stretch = Stretch.UniformToFill }; return; }
            if (target.Background is null or SolidColorBrush) target.Background = U.Shimmer;   // Platzhalter waehrend des Ladens
            {
                ImageSource src;
                try
                {
                    var bytes = await StoreHttp.GetByteArrayAsync(url);
                    // Entpacken im Hintergrund, damit die Oberflaeche beim Scrollen nicht ruckelt
                    src = await System.Threading.Tasks.Task.Run(() =>
                    {
                        var bi = new BitmapImage();
                        bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.DecodePixelWidth = decode; bi.StreamSource = new System.IO.MemoryStream(bytes); bi.EndInit(); bi.Freeze();
                        return (ImageSource)bi;
                    });
                    if (storeImages.Count > 300) storeImages.Clear();
                    storeImages[key] = src;
                }
                catch { if (target.Background == U.Shimmer) target.Background = U.White(0.08); return; }
                U.FadeInImage(target, src);
            }
        }

        StoreGame StoreSel => storeRow < storeRows.Count && storeRows[storeRow].Idx < storeRows[storeRow].Games.Count ? storeRows[storeRow].Games[storeRows[storeRow].Idx] : null;

        void UpdateStoreFocus()
        {
            if (storeView == null) return;
            bool overlay = ccOpen || dialogOpen || popupOpen;
            for (int i = 0; i < storeRail.Count; i++)
                StyleRail(storeRail[i].item, i == storeRow + 2 && storeRows.Count > 0, !overlay && storeInRail && i == storeRailIdx);
            for (int r = 0; r < storeRows.Count; r++)
            {
                var row = storeRows[r];
                if (Math.Abs(r - storeRow) < 4) LoadRowImages(row, row.Idx);
                // nur Karten rund um die Auswahl anfassen (lange Reihen mit Hunderten Spielen)
                for (int i = Math.Max(0, row.Idx - 8); i < Math.Min(row.Cards.Count, row.Idx + 9); i++)
                    U.To(row.Cards[i], OpacityProperty, !overlay && !storeInRail && r == storeRow && i == row.Idx ? 1 : 0, 120, U.Soft);
                // Reihe seitlich mitlaufen lassen, damit die gewaehlte Karte sichtbar bleibt
                double right = SX(r, row.Idx) + (r == 0 && row.Idx == 0 ? SBigW : SCardW);
                U.To(row.Shift, TranslateTransform.XProperty, -Math.Max(0, right - PageW), 320, U.Out);
            }
            storeOff = storeRow == 0 ? 0 : -(SHeroH + (storeRow - 1) * SRowH - 200);
            U.To(storeRowsShift, TranslateTransform.YProperty, storeOff, 340, U.Out);
            UpdateHints();
        }

        void StoreInput(Btn b)
        {
            if (storeDetailOpen) { StoreDetailInput(b); return; }
            if (b == Btn.B) { CloseStore(); return; }
            if (b == Btn.Start) { OpenCc(); return; }
            if (b == Btn.X) { audio.Play("select"); SearchStore(); return; }
            if (b == Btn.Back) return;
            if (b == Btn.Y) { audio.Play("select"); OpenWishlist(); return; }
            if (storeInRail || storeRows.Count == 0)
            {
                storeInRail = true;
                if (b is Btn.Up or Btn.Down)
                {
                    int k = Math.Clamp(storeRailIdx + (b == Btn.Up ? -1 : 1), 0, storeRail.Count - 1);
                    if (k == storeRailIdx) { audio.Play("edge"); return; }
                    storeRailIdx = k; audio.Play("move");
                    // auf einer Reihe stehen zeigt sie rechts schon an
                    if (k >= 2 && k - 2 < storeRows.Count) storeRow = k - 2;
                    UpdateStoreFocus();
                }
                else if (b == Btn.Right && storeRows.Count > 0) { storeInRail = false; audio.Play("move"); UpdateStoreFocus(); }
                else if (b == Btn.A) { audio.Play("select"); storeRail[storeRailIdx].act(); }
                else audio.Play("edge");
                return;
            }
            var row = storeRows[storeRow];
            switch (b)
            {
                case Btn.Left: case Btn.Right:
                    int step = storeRow == 0 && (b == Btn.Left ? row.Idx > 1 : row.Idx > 0) ? 2 : 1;
                    int n = row.Idx + (b == Btn.Left ? -step : step);
                    if (b == Btn.Left && SCol(storeRow, row.Idx) == 0) { storeInRail = true; storeRailIdx = storeRow + 2; audio.Play("move"); UpdateStoreFocus(); return; }
                    if (n < 0) n = 0;
                    if (n >= row.Cards.Count) { audio.Play("edge"); return; }
                    row.Idx = n; audio.Play("move"); UpdateStoreFocus(); return;
                case Btn.Up: case Btn.Down:
                    if (storeRow == 0 && row.Idx > 0)   // im Mosaik erst zwischen oben und unten wechseln
                    {
                        bool top = row.Idx % 2 == 1;
                        if (b == Btn.Down && top && row.Idx + 1 < row.Cards.Count || b == Btn.Up && !top) { row.Idx += b == Btn.Down ? 1 : -1; audio.Play("move"); UpdateStoreFocus(); return; }
                    }
                    int r = storeRow + (b == Btn.Up ? -1 : 1);
                    if (r < 0 || r >= storeRows.Count) { audio.Play("edge"); return; }
                    storeRow = r; audio.Play("move"); UpdateStoreFocus(); return;
                case Btn.A:
                    var g = StoreSel;
                    if (g == null) return;
                    if (g.AppId == "login")
                    {
                        // einmal bei Steam anmelden; danach laedt der Store die gekauften Spiele neu
                        audio.Play("select");
                        storeReloadAfterBrowser = true; ownedApps = null;
                        OpenBrowser("https://store.steampowered.com/login/", "Steam", false);
                        return;
                    }
                    OpenStoreDetail(g);   // fuer jedes Spiel die Spielseite (Spielen / Installieren / Kaufen je nach Besitz)
                    return;
            }
        }
    }
}
