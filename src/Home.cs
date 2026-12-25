using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace Konsole
{
    /// <summary>
    /// Startseite im Stil der aktuellen Series-X-Oberflaeche: oben Profil, Schnellzugriff und Uhr, viel Platz fuer das
    /// Titelbild, unten die Reihe der zuletzt gespielten Spiele und vier breite Karten. Weiter unten folgen Gruppen
    /// (Favoriten, eigene Sammlungen, Apps, noch nicht gespielt). Der Spielhub liegt als eigene Seite darueber.
    /// </summary>
    public sealed partial class MainWindow
    {
        const double HX = 102, RowBottom = 792, RowGapX = 28, CardsY = 822, CardGapX = 37, HCardW = 401, HCardH = 222;
        const double GroupsY = 1110, GTile = 266, GGap = 24;
        const int GCols = 6;

        Canvas homePage, hub, groupCanvas;
        TranslateTransform homeScroll;
        TextBlock tagText, tagPoints;
        readonly TextBlock[] topLabels = new TextBlock[5];
        double pageOff, rowOff;

        sealed class HomeCard { public Grid Root; public Border Ring, Art; public Grid Deco; public TextBlock Title, Sub; public ScaleTransform Scale; public Border Bar; public System.Action Act; }
        readonly List<HomeCard> homeCards = new();
        int cardIdx;
        string cardKey;

        sealed class HomeGroup { public string Title; public Canvas Row; public TextBlock Head; public List<RowTile> Tiles = new(); public int Idx; public double Y; }
        readonly List<HomeGroup> groups = new();
        int groupIdx;

        Item hubItem;
        Zone hubReturn = Zone.Row;

        bool HubOpen => zone is Zone.Actions or Zone.Detail;
        RowTile SelTile => Sel >= 0 && Sel < rowTiles.Count ? rowTiles[Sel] : null;
        HomeGroup CurGroup => groupIdx >= 0 && groupIdx < groups.Count ? groups[groupIdx] : null;
        /// <summary>Spiel oder App, um die es gerade geht (Hub, Gruppe oder Reihe).</summary>
        Item SelItem => HubOpen ? hubItem : zone == Zone.Groups && CurGroup is { } g && g.Idx < g.Tiles.Count ? g.Tiles[g.Idx].Item : SelTile?.Item;

        // ================================================================ Aufbau

        void ApplySizeSettings()
        {
            (T, Big, Cols) = S.IconSize switch
            {
                "small" => (128.0, 208.0, 8),
                "medium" => (142.0, 232.0, 7),
                "xl" => (178.0, 292.0, 5),
                _ => (155.0, 256.0, 6),
            };
            Cell = Math.Floor((PageW - (Cols - 1) * LibGap) / Cols);
            CellH = Cell;
        }

        void BuildTopRight()
        {
            topRight = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 82, HX, 0), Height = 50, Visibility = Visibility.Collapsed,
            };
            battery = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 22, 0), Visibility = Visibility.Collapsed };
            battery.Children.Add(U.Icon(U.IcGamepad, 26, U.White(0.9)));
            var cell = new Border { Width = 34, Height = 16, BorderBrush = U.White(0.9), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(3), Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(2) };
            batteryFill = new StackPanel { Orientation = Orientation.Horizontal };
            cell.Child = batteryFill;
            battery.Children.Add(cell);
            topRight.Children.Add(battery);
            clockText = U.Text("", 26, FontWeights.SemiBold);
            clockText.VerticalAlignment = VerticalAlignment.Center;
            clockText.Effect = SoftShadow();
            topRight.Children.Add(clockText);
            stage.Children.Add(topRight);
        }

        /// <summary>Uhr oben rechts ausblenden, sobald die Startseite nach unten gescrollt ist.</summary>
        void UpdateTopRight()
        {
            if (topRight == null || launchOpen || ccOpen || screen is Screen.Intro or Screen.Profile or Screen.PressAny) return;
            topRight.Margin = new Thickness(0, screen == Screen.Home ? 82 : 40, HX, 0);   // in Unterseiten auf Hoehe der Ueberschrift
            U.To(topRight, OpacityProperty, screen == Screen.Home && pageOff > 0 && !HubOpen ? 0 : 1, 250, U.Soft);
        }

        static DropShadowEffect SoftShadow() => new() { BlurRadius = 12, ShadowDepth = 1, Opacity = 0.7, RenderingBias = RenderingBias.Performance };

        void BuildHome()
        {
            home = new Canvas { Width = W, Height = H, Visibility = Visibility.Collapsed, RenderTransformOrigin = new Point(0.5, 0.5) };
            homeScale = new ScaleTransform(1, 1); homeShift = new TranslateTransform();
            home.RenderTransform = new TransformGroup { Children = { homeScale, homeShift } };
            stage.Children.Add(home);

            homeScroll = new TranslateTransform();
            homePage = new Canvas { Width = W, Height = H, RenderTransform = homeScroll };
            home.Children.Add(homePage);

            // Profil oben links
            var face = Avatar(58, 25);
            avatarRing = new Ellipse { Stroke = U.Focus, StrokeThickness = 4, Margin = new Thickness(-8), Opacity = 0 };
            var avBox = new Grid { Width = 58, Height = 58, Children = { avatarRing, face } };
            tagText = U.Text("", 23, FontWeights.SemiBold); tagText.Effect = SoftShadow();
            tagPoints = U.Text("", 20, FontWeights.Normal, U.White(0.9)); tagPoints.Effect = SoftShadow();
            var pBadge = new Border
            {
                Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = Brushes.White, Margin = new Thickness(0, 1, 8, 0),
                Child = U.Icon(U.IcTrophy, 12, U.Hex("#111111")),
            };
            var tag = new StackPanel
            {
                Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                Children = { tagText, new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0), Children = { pBadge, tagPoints } } },
            };
            var who = new StackPanel { Orientation = Orientation.Horizontal, Cursor = Cursors.Hand, Background = Brushes.Transparent, Children = { avBox, tag } };
            who.MouseLeftButtonUp += (_, _) => { zone = Zone.Top; topIdx = 0; ActivateTop(); };
            U.Place(who, HX, 78);
            homePage.Children.Add(who);

            // Schnellzugriff oben in der Mitte
            string[] icons = { U.IcLibrary, U.IcBag, U.IcFriends, U.IcSearch, U.IcGear };
            string[] names = { "Meine Spiele & Apps", "Store", "Freunde", "Suchen", "Einstellungen" };
            for (int i = 0; i < icons.Length; i++)
            {
                int idx = i + 1;
                var b = new Border
                {
                    Width = 64, Height = 64, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(4), BorderBrush = Brushes.Transparent,
                    Background = Brushes.Transparent, Child = U.Icon(icons[i], 32, Brushes.White), Cursor = Cursors.Hand,
                    RenderTransform = new ScaleTransform(1, 1), RenderTransformOrigin = new Point(0.5, 0.5), Effect = SoftShadow(),
                };
                b.MouseLeftButtonUp += (_, _) => { zone = Zone.Top; topIdx = idx; ActivateTop(); };
                double x = W / 2 + (i - 2) * 88;
                U.Place(b, x - 32, 75);
                topIcons[i] = b;
                homePage.Children.Add(b);
                var l = U.Text(names[i], 19, FontWeights.SemiBold);
                l.Width = 320; l.TextAlignment = TextAlignment.Center; l.Opacity = 0; l.Effect = SoftShadow(); l.IsHitTestVisible = false;
                U.Place(l, x - 160, 146);
                topLabels[i] = l;
                homePage.Children.Add(l);
            }

            rowCanvas = new Canvas { Width = W, Height = 10 };
            U.Place(rowCanvas, HX, RowBottom);
            homePage.Children.Add(rowCanvas);

            BuildHomeCards();
            groupCanvas = new Canvas();
            U.Place(groupCanvas, HX, GroupsY);
            homePage.Children.Add(groupCanvas);
            BuildHub();
            LayoutHome();
        }

        void LayoutHome() { }   // Groessen stehen fest bzw. kommen beim naechsten BuildRow neu

        // ================================================================ Kacheln

        /// <summary>Quadratische Kachel mit Fokusrahmen und Namensband. Immer in voller Groesse gebaut, kleiner wird sie nur per Skalierung.</summary>
        RowTile MakeTile(Item it, double size, System.Action<RowTile> click)
        {
            var scale = new ScaleTransform(1, 1); var shift = new TranslateTransform();
            var g = new Grid { Width = size, Height = size, Cursor = Cursors.Hand, RenderTransform = new TransformGroup { Children = { scale, shift } } };
            var ring = new Border { Margin = new Thickness(-7), BorderThickness = new Thickness(4), BorderBrush = U.Focus, CornerRadius = new CornerRadius(4), Opacity = 0 };
            var art = new Grid
            {
                CacheMode = Cached(),
                Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 5, Direction = 270, Opacity = 0.4, RenderingBias = RenderingBias.Performance },
            };
            Border fb;
            if (it == null)
                fb = new Border { CornerRadius = R4, Background = U.Hex("#2B2B2B"), Child = new Viewbox { Margin = new Thickness(size * 0.3), Child = U.Icon(U.IcLibrary, 24, Brushes.White) } };
            else if (it.Tint != null) fb = TintTile(it, 4);
            else fb = new Border { CornerRadius = R4, Background = U.FallbackBrush(it.Name), Child = FallbackContent(it, true) };
            art.Children.Add(fb);
            if (it != null && it.Tint == null)
            {
                var img = new Border { CornerRadius = new CornerRadius(4), Opacity = 0 };
                art.Children.Add(img);
                LoadArt(img, it, 360);
            }
            var name = U.Text(it?.Name ?? "Meine Spiele & Apps", 21, FontWeights.SemiBold);
            name.TextTrimming = TextTrimming.CharacterEllipsis; name.VerticalAlignment = VerticalAlignment.Center;
            var band = new Border
            {
                VerticalAlignment = VerticalAlignment.Bottom, Height = 50, Padding = new Thickness(14, 0, 14, 2), CornerRadius = new CornerRadius(0, 0, 4, 4),
                Background = new SolidColorBrush(Color.FromArgb(215, 28, 28, 28)), Child = name, Opacity = 0,
            };
            g.Children.Add(ring); g.Children.Add(art); g.Children.Add(band);
            if (IsRunning(it))
            {
                var dot = new Ellipse { Width = 10, Height = 10, Fill = Brushes.White, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
                g.Children.Add(new Border
                {
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(10), Padding = new Thickness(9, 3, 11, 4),
                    CornerRadius = new CornerRadius(4), Background = U.Fill,
                    Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { dot, U.Text(it == SuspendedApp ? "Pausiert" : "Läuft", 15, FontWeights.SemiBold) } },
                });
            }
            var tile = new RowTile { Root = g, Ring = ring, Name = band, Item = it, IsLibrary = it == null, Scale = scale, Shift = shift };
            g.MouseLeftButtonUp += (_, _) => click(tile);
            return tile;
        }

        List<Item> RowItems()
        {
            var g = items.Where(i => i.Source != Source.App && !st.Hidden.Contains(i.Id)).ToList();
            // zuletzt benutzt: Spiele und Apps gemischt, wie auf der Konsole
            var recent = items.Where(i => i.LastPlayed > 0 && !st.Hidden.Contains(i.Id) && (!i.Media || S.ShowMedia)).OrderByDescending(i => i.LastPlayed).Take(12).ToList();
            foreach (var o in g.Where(i => !recent.Contains(i)).OrderByDescending(i => i.Favorite)) { if (recent.Count >= 9) break; recent.Add(o); }
            return recent;
        }

        void BuildRow(bool animate, string keepId = null)
        {
            foreach (var t in rowTiles) rowCanvas.Children.Remove(t.Root);
            rowTiles.Clear();
            var list = RowItems();
            var running = RunningItem;
            if (running != null) { list.Remove(running); list.Insert(0, running); }
            if (SuspendedApp is { } paused) { list.Remove(paused); list.Insert(0, paused); }
            foreach (var it in list) rowTiles.Add(MakeTile(it, Big, RowClick));
            rowTiles.Add(MakeTile(null, Big, RowClick));
            if (keepId != null)
            {
                int k = rowTiles.FindIndex(t => t.Item?.Id == keepId);
                if (k >= 0) Sel = k;
            }
            Sel = Math.Clamp(Sel, 0, rowTiles.Count - 1);
            foreach (var t in rowTiles) { U.Place(t.Root, 0, -T); rowCanvas.Children.Insert(0, t.Root); }   // ohne Startwert laesst sich die Position nicht animieren
            LayoutRow(false);
            if (animate)
                for (int i = 0; i < rowTiles.Count; i++)
                    U.To(rowTiles[i].Shift, TranslateTransform.XProperty, 0, 600, U.Out, Math.Max(0, i - Sel) * 25, 60);
            BuildGroups();
            RefreshHomeCards();
            UpdateInfo();
            UpdateHomeFocus();
        }

        void RowClick(RowTile tile)
        {
            int i = rowTiles.IndexOf(tile);
            if (i == Sel && zone == Zone.Row) Play();
            else { zone = Zone.Row; SelectRow(i); }
        }

        /// <summary>Reihe anordnen: das gewaehlte Spiel ist gross und steht unten buendig, der Rest bleibt klein.</summary>
        void LayoutRow(bool anim)
        {
            double ms = anim ? 380 : 1, view = W - 2 * HX;
            bool grow = zone == Zone.Row || zone == Zone.Top || HubOpen;
            double big = grow ? Big : T;
            double selX = Sel * (T + RowGapX);
            if (selX + big - rowOff > view) rowOff = selX + big - view;
            if (selX - rowOff < 0) rowOff = selX;
            // naechste Kachel soll angeschnitten sichtbar bleiben
            if (Sel > 0 && selX - rowOff < T * 0.6) rowOff = Math.Max(0, selX - T - RowGapX);
            for (int i = 0; i < rowTiles.Count; i++)
            {
                var t = rowTiles[i];
                double size = i == Sel ? big : T;
                double x = i * (T + RowGapX) + (i > Sel ? big - T : 0) - rowOff;
                U.To(t.Root, Canvas.LeftProperty, x, ms);
                U.To(t.Root, Canvas.TopProperty, -size, ms);
                U.To(t.Scale, ScaleTransform.ScaleXProperty, size / Big, ms);
                U.To(t.Scale, ScaleTransform.ScaleYProperty, size / Big, ms);
            }
        }

        void SelectRow(int i)
        {
            if (i < 0 || i >= rowTiles.Count) { audio.Play("edge"); return; }
            if (i != Sel) audio.Play("move");
            Sel = i;
            UpdateInfo();
            UpdateHomeFocus();
        }

        // ================================================================ Karten

        void BuildHomeCards()
        {
            void Add(System.Action act)
            {
                var scale = new ScaleTransform(1, 1);
                var art = new Border { CornerRadius = R4, Background = U.Hex("#2B2B2B") };
                var deco = new Grid();
                var shade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
                shade.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0.4));
                shade.GradientStops.Add(new GradientStop(Color.FromArgb(215, 0, 0, 0), 1));
                var title = U.Text("", 23, FontWeights.SemiBold); title.TextTrimming = TextTrimming.CharacterEllipsis;
                var sub = U.Text("", 18, FontWeights.Normal, U.White(0.8)); sub.TextTrimming = TextTrimming.CharacterEllipsis;
                var bar = new Border { Height = 5, CornerRadius = new CornerRadius(2), Background = U.Focus, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 9, 0, 0), Visibility = Visibility.Collapsed };
                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(24, 0, 24, 18), Children = { title, sub, bar } };
                var ring = new Border { Margin = new Thickness(-7), BorderThickness = new Thickness(4), BorderBrush = U.Focus, CornerRadius = new CornerRadius(4), Opacity = 0 };
                var g = new Grid
                {
                    Width = HCardW, Height = HCardH, Cursor = Cursors.Hand, RenderTransform = scale, RenderTransformOrigin = new Point(0.5, 0.5),
                    Children = { ring, art, deco, new Border { CornerRadius = R4, Background = U.Frozen(shade) }, text },
                };
                int idx = homeCards.Count;
                g.MouseLeftButtonUp += (_, _) => { zone = Zone.Cards; cardIdx = idx; UpdateHomeFocus(); audio.Play("select"); act(); };
                U.Place(g, HX + idx * (HCardW + CardGapX), CardsY);
                homePage.Children.Add(g);
                homeCards.Add(new HomeCard { Root = g, Ring = ring, Art = art, Deco = deco, Title = title, Sub = sub, Scale = scale, Bar = bar, Act = act });
            }
            Add(() => OpenLibrary(false));
            Add(OpenStore);
            Add(() => { if (DownloadCount() > 0) OpenDownloads(); else OpenFriends(); });
            Add(OpenSettings);
        }

        Path CardIcon(string data, double size)
        {
            var p = U.Icon(data, size, Brushes.White);
            p.HorizontalAlignment = HorizontalAlignment.Left; p.VerticalAlignment = VerticalAlignment.Top; p.Margin = new Thickness(24, 24, 0, 0);
            return p;
        }

        /// <summary>Karteninhalt nur neu zeichnen, wenn sich wirklich etwas geaendert hat (laeuft jede Sekunde mit).</summary>
        void RefreshHomeCards()
        {
            if (homeCards.Count < 4) return;
            var dl = downloads.Where(d => d.Done > 0 && d.Done < d.Total).OrderByDescending(d => d.Total).FirstOrDefault();
            int pct = dl != null ? (int)(dl.Done * 100 / dl.Total) : 0, online = friends.Count(f => f.State != "offline");
            var playing = friends.FirstOrDefault(f => f.State == "in-game" && f.Game != null);
            var games = items.Where(i => i.Source != Source.App).OrderByDescending(i => i.LastPlayed).Take(4).ToList();
            int count = items.Count(i => i.Source != Source.App);
            var key = $"{dl?.Name}|{pct}|{online}|{playing?.Name}|{playing?.Game}|{count}|{string.Join(",", games.Select(g => g.Id))}|{storeDeal?.name}";
            if (key == cardKey) return;
            cardKey = key;

            var c = homeCards[0];
            c.Title.Text = "Spiele durchstöbern";
            c.Sub.Text = count == 1 ? "1 Spiel installiert" : $"{count} Spiele installiert";
            c.Deco.Children.Clear(); c.Deco.ClipToBounds = true;
            // Collage aus den letzten Spielen
            var strip = new Grid { OpacityMask = null };
            for (int i = 0; i < games.Count; i++)
            {
                strip.ColumnDefinitions.Add(new ColumnDefinition());
                var img = new Border { Opacity = 0, CornerRadius = new CornerRadius(i == 0 ? 4 : 0, i == games.Count - 1 ? 4 : 0, i == games.Count - 1 ? 4 : 0, i == 0 ? 4 : 0) };
                Grid.SetColumn(img, i);
                strip.Children.Add(img);
                LoadCollage(img, games[i]);
            }
            c.Deco.Children.Add(strip);

            c = homeCards[1];
            c.Title.Text = storeDeal != null ? storeDeal.Value.name : "Store";
            c.Sub.Text = storeDeal != null ? $"Im Angebot: −{storeDeal.Value.off} %" : "Neue Spiele und Angebote";
            c.Deco.Children.Clear();
            if (storeDeal == null) { c.Art.Background = U.Hex("#5B2D90"); c.Deco.Children.Add(CardIcon(U.IcBag, 58)); }
            else
            {
                LoadStoreImage(c.Art, storeDeal.Value.image, 620);
                c.Deco.Children.Add(new Border
                {
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(16), Padding = new Thickness(10, 4, 12, 5),
                    CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Color.FromArgb(225, 22, 22, 22)), Child = U.Text("STORE", 15, FontWeights.Bold),
                });
            }

            c = homeCards[2];
            c.Deco.Children.Clear();
            c.Bar.Visibility = Visibility.Collapsed;
            if (dl != null)
            {
                c.Title.Text = dl.Name; c.Sub.Text = $"{pct} %   ·   {GB(dl.Done)} von {GB(dl.Total)}";
                c.Art.Background = U.Hex("#0E5A9C"); c.Deco.Children.Add(CardIcon(U.IcDownload, 54));
                c.Bar.Visibility = Visibility.Visible; c.Bar.Width = Math.Max(6, (HCardW - 48) * pct / 100.0);
            }
            else
            {
                c.Title.Text = online > 0 ? $"{online} Freunde online" : "Freunde";
                c.Sub.Text = playing != null ? $"{playing.Name} spielt {playing.Game}" : online > 0 ? "Niemand im Spiel" : "Sieh nach, wer da ist";
                c.Art.Background = U.Hex("#0B6A6A"); c.Deco.Children.Add(CardIcon(U.IcFriends, 62));
            }

            c = homeCards[3];
            c.Title.Text = "Startseite anpassen"; c.Sub.Text = "Farbe, Hintergrund und Größe";
            if (c.Deco.Children.Count == 0) { c.Art.Background = U.Hex("#107C10"); c.Deco.Children.Add(CardIcon(U.IcBrush, 54)); }
        }

        async void LoadCollage(Border target, Item it)
        {
            var src = await TileArt(it, 360);
            if (src == null) return;
            target.Background = new ImageBrush(src) { Stretch = Stretch.UniformToFill };
            U.To(target, OpacityProperty, 1, 450, U.Soft);
        }

        (string name, int off, string image)? storeDeal;
        bool dealAsked;

        /// <summary>Ein aktuelles Angebot fuer die Store-Karte holen (einmal pro Start, ohne Internet bleibt die einfache Karte).</summary>
        async void LoadStoreDeal()
        {
            if (dealAsked) return;
            dealAsked = true;
            try
            {
                var json = await StoreHttp.GetStringAsync($"https://store.steampowered.com/api/featuredcategories?cc={StoreCountry()}&l={(L.Code == "en" ? "english" : "german")}");
                using var doc = JsonDocument.Parse(json);
                foreach (var x in doc.RootElement.GetProperty("specials").GetProperty("items").EnumerateArray())
                {
                    int off = x.GetProperty("discount_percent").GetInt32();
                    var name = x.GetProperty("name").GetString();
                    if (off <= 0 || string.IsNullOrEmpty(name)) continue;
                    var id = x.GetProperty("id").GetInt32().ToString();
                    storeDeal = (name, off, x.TryGetProperty("header_image", out var h) && h.GetString() is { Length: > 0 } u ? u : HeaderUrl(id));
                    break;
                }
                RefreshHomeCards();
            }
            catch (Exception e) { Log.Write("Store-Karte: " + e.Message); }
        }

        /// <summary>Jede Sekunde: Name, Punkte und Karten aktuell halten.</summary>
        void HomeTick()
        {
            if (screen != Screen.Home || tagText == null) return;
            if (tagText.Text != UserName) tagText.Text = UserName;
            var p = TrophyPoints().ToString("N0", De);
            if (tagPoints.Text != p) tagPoints.Text = p;
            RefreshHomeCards();
            LoadStoreDeal();
        }

        // ================================================================ Gruppen

        void BuildGroups()
        {
            var keep = CurGroup?.Title; int keepIdx = CurGroup?.Idx ?? 0;
            groupCanvas.Children.Clear(); groups.Clear();
            var vis = items.Where(i => !st.Hidden.Contains(i.Id)).ToList();
            var g = vis.Where(i => i.Source != Source.App).ToList();
            void Add(string title, IEnumerable<Item> list)
            {
                var l = list.Take(12).ToList();   // hoechstens zwei Zeilen; alles Weitere steht in der Bibliothek
                if (l.Count == 0) return;
                var head = U.Text(title, 27, FontWeights.SemiBold);
                double y = groups.Count == 0 ? 0 : groups[^1].Y + 58 + ((groups[^1].Tiles.Count - 1) / GCols + 1) * (GTile + GGap) + 44;
                U.Place(head, 0, y);
                var row = new Canvas();
                U.Place(row, 0, y + 58);
                groupCanvas.Children.Add(head); groupCanvas.Children.Add(row);
                var gr = new HomeGroup { Title = title, Row = row, Head = head, Y = y };
                groups.Add(gr);
                int gi = groups.Count - 1;
                foreach (var it in l)
                {
                    var t = MakeTile(it, GTile, tile =>
                    {
                        int i = gr.Tiles.IndexOf(tile);
                        if (zone == Zone.Groups && groupIdx == gi && gr.Idx == i) { Launch(it); return; }
                        zone = Zone.Groups; groupIdx = gi; gr.Idx = i; audio.Play("move"); UpdateHomeFocus();
                    });
                    U.Place(t.Root, gr.Tiles.Count % GCols * (GTile + GGap), gr.Tiles.Count / GCols * (GTile + GGap));
                    gr.Tiles.Add(t);
                    row.Children.Add(t.Root);
                }
            }
            Add("Favoriten", g.Where(i => i.Favorite).OrderByDescending(i => i.LastPlayed));
            foreach (var (name, ids) in st.Collections.OrderBy(c => c.Key))
                Add(name, vis.Where(i => ids.Contains(i.Id)));
            Add("Apps & Medien", vis.Where(i => i.Source == Source.App && (!i.Media || S.ShowMedia)).OrderBy(i => i.Media ? 0 : 1));
            Add("Noch nicht gespielt", g.Where(i => i.LastPlayed <= 0));
            Add("Am meisten gespielt", g.Where(i => i.Playtime > 0).OrderByDescending(i => i.Playtime).Take(12));
            groupIdx = Math.Max(0, groups.FindIndex(x => x.Title == keep));
            if (CurGroup is { } cur) cur.Idx = Math.Clamp(keepIdx, 0, cur.Tiles.Count - 1);
            if (groups.Count == 0 && zone == Zone.Groups) zone = Zone.Row;
        }

        // ================================================================ Fokus

        void UpdateHomeFocus()
        {
            if (home == null) return;
            bool overlay = ccOpen || dialogOpen || popupOpen;
            for (int i = 0; i < topIcons.Length; i++)
            {
                bool f = !overlay && zone == Zone.Top && topIdx == i + 1;
                topIcons[i].BorderBrush = f ? U.Focus : Brushes.Transparent;
                topIcons[i].Background = f ? U.Black(0.45) : Brushes.Transparent;
                U.To(topLabels[i], OpacityProperty, f ? 1 : 0, 180, U.Soft);
            }
            avatarRing.Opacity = !overlay && zone == Zone.Top && topIdx == 0 ? 1 : 0;

            LayoutRow(true);
            for (int i = 0; i < rowTiles.Count; i++)
            {
                bool f = zone == Zone.Row && i == Sel;
                U.To(rowTiles[i].Ring, OpacityProperty, f && !overlay ? 1 : 0, 160, U.Soft);
                U.To(rowTiles[i].Name, OpacityProperty, f ? 1 : 0, 200, U.Soft);
                Panel.SetZIndex(rowTiles[i].Root, f ? 1 : 0);
            }
            for (int i = 0; i < homeCards.Count; i++)
            {
                bool f = !overlay && zone == Zone.Cards && i == cardIdx;
                U.To(homeCards[i].Ring, OpacityProperty, f ? 1 : 0, 160, U.Soft);
                U.To(homeCards[i].Scale, ScaleTransform.ScaleXProperty, f ? 1.03 : 1, 300);
                U.To(homeCards[i].Scale, ScaleTransform.ScaleYProperty, f ? 1.03 : 1, 300);
            }
            for (int g = 0; g < groups.Count; g++)
            {
                var gr = groups[g];
                bool on = zone == Zone.Groups && g == groupIdx;
                for (int i = 0; i < gr.Tiles.Count; i++)
                {
                    bool f = on && i == gr.Idx;
                    U.To(gr.Tiles[i].Ring, OpacityProperty, f && !overlay ? 1 : 0, 160, U.Soft);
                    U.To(gr.Tiles[i].Name, OpacityProperty, f ? 1 : 0, 200, U.Soft);
                }
            }
            // Seite mitscrollen: oben Reihe und Karten, darunter eine Gruppe nach der anderen
            double off = zone == Zone.Groups ? GroupsY + CurGroup.Y + CurGroup.Idx / GCols * (GTile + GGap) - 150 : HubOpen ? pageOff : 0;
            pageOff = off;
            U.To(homeScroll, TranslateTransform.YProperty, -off, 520, U.Out);

            // Spielhub blendet ueber die Startseite
            bool h = HubOpen;
            if (h) hub.Visibility = Visibility.Visible;
            U.To(hub, OpacityProperty, h ? 1 : 0, 260, U.Soft, 0, null, () => { if (!HubOpen) hub.Visibility = Visibility.Collapsed; });
            U.To(homePage, OpacityProperty, h ? 0 : 1, 260, U.Soft);
            homePage.IsHitTestVisible = !h;
            if (screen == Screen.Home && !launchOpen && !ccOpen)
                U.To(dim, OpacityProperty, h ? 0.55 : off > 0 ? 0.82 : 0, 420, U.Soft);

            UpdateHubButtons(overlay);
            UpdateDetailFocus(overlay);
            UpdateHints();
        }

        // ================================================================ Eingabe

        void SetZone(Zone z)
        {
            zone = z; audio.Play("move");
            if (z == Zone.Row) ScheduleBackground();
            UpdateHomeFocus();
        }

        void HomeInput(Btn b)
        {
            // LB/RB springen abschnittsweise
            if (b == Btn.LB && !HubOpen) b = Btn.Up;
            else if (b == Btn.RB && !HubOpen) b = Btn.Down;
            if (b == Btn.X && !HubOpen) { OpenLibrary(!padMode); libHead = true; headIdx = chips.Count; UpdateLibFocus(); if (padMode) OpenOsk(); return; }
            switch (zone)
            {
                case Zone.Top:
                    if (b is Btn.Left or Btn.Right)
                    {
                        int n = Math.Clamp(topIdx + (b == Btn.Left ? -1 : 1), 0, topIcons.Length);
                        if (n == topIdx) audio.Play("edge"); else { topIdx = n; audio.Play("move"); UpdateHomeFocus(); }
                    }
                    else if (b is Btn.Down or Btn.B) SetZone(Zone.Row);
                    else if (b == Btn.Up) audio.Play("edge");
                    else if (b == Btn.A) ActivateTop();
                    break;
                case Zone.Row:
                    if (b == Btn.Left) SelectRow(Sel - 1);
                    else if (b == Btn.Right) SelectRow(Sel + 1);
                    else if (b == Btn.Down) { cardIdx = 0; SetZone(Zone.Cards); }
                    else if (b == Btn.Up) SetZone(Zone.Top);
                    else if (b == Btn.A) Play();
                    else if (b == Btn.Y) ToggleFavorite(SelItem);
                    else if (b == Btn.B) OpenCc();
                    break;
                case Zone.Cards:
                    if (b is Btn.Left or Btn.Right)
                    {
                        int n = Math.Clamp(cardIdx + (b == Btn.Left ? -1 : 1), 0, homeCards.Count - 1);
                        if (n == cardIdx) audio.Play("edge"); else { cardIdx = n; audio.Play("move"); UpdateHomeFocus(); }
                    }
                    else if (b is Btn.Up or Btn.B) SetZone(Zone.Row);
                    else if (b == Btn.Down) { if (groups.Count > 0) { groupIdx = 0; SetZone(Zone.Groups); } else audio.Play("edge"); }
                    else if (b == Btn.A) { audio.Play("select"); homeCards[cardIdx].Act(); }
                    break;
                case Zone.Groups:
                    var g = CurGroup;
                    if (g == null) { SetZone(Zone.Row); break; }
                    int gc = g.Idx % GCols, gl = g.Idx / GCols, last = (g.Tiles.Count - 1) / GCols;
                    if (b is Btn.Left or Btn.Right)
                    {
                        int n = g.Idx + (b == Btn.Left ? -1 : 1);
                        if (n < 0 || n >= g.Tiles.Count || n / GCols != gl) audio.Play("edge"); else { g.Idx = n; audio.Play("move"); UpdateHomeFocus(); }
                    }
                    else if (b == Btn.Up)
                    {
                        if (gl > 0) { g.Idx -= GCols; SetZone(Zone.Groups); }
                        else if (groupIdx > 0) { groupIdx--; var p = CurGroup; p.Idx = Math.Min(p.Tiles.Count - 1, (p.Tiles.Count - 1) / GCols * GCols + gc); SetZone(Zone.Groups); }
                        else SetZone(Zone.Cards);
                    }
                    else if (b == Btn.Down)
                    {
                        if (gl < last) { g.Idx = Math.Min(g.Tiles.Count - 1, g.Idx + GCols); SetZone(Zone.Groups); }
                        else if (groupIdx < groups.Count - 1) { groupIdx++; CurGroup.Idx = Math.Min(CurGroup.Tiles.Count - 1, gc); SetZone(Zone.Groups); }
                        else audio.Play("edge");
                    }
                    else if (b == Btn.B) SetZone(Zone.Row);
                    else if (b == Btn.A) { if (IsRunning(SelItem)) ResumeGame(SelItem); else Launch(SelItem); }
                    else if (b == Btn.Y) ToggleFavorite(SelItem);
                    break;
                case Zone.Actions:
                    HubActionInput(b);
                    break;
                case Zone.Detail:
                    DetailInput(b);
                    break;
            }
        }

        void ActivateTop()
        {
            UpdateHomeFocus();
            switch (topIdx)
            {
                case 0: OpenCc("profile"); break;
                case 1: OpenLibrary(false); break;
                case 2: OpenStore(); break;
                case 3: OpenFriends(); break;
                case 4: HomeInput(Btn.X); break;
                default: OpenSettings(); break;
            }
        }

        void Play()
        {
            var tile = SelTile;
            if (tile == null) { Rescan(); return; }
            if (tile.IsLibrary) { OpenLibrary(false); return; }
            PlayItem(tile.Item);
        }

        void PlayItem(Item it) { if (IsRunning(it)) ResumeGame(it); else Launch(it); }

        /// <summary>Menue-Taste: Optionen der gewaehlten Kachel. false, wenn gerade keine Kachel gewaehlt ist.</summary>
        bool TileMenu()
        {
            Item it = screen == Screen.Home && zone is Zone.Row or Zone.Groups or Zone.Actions or Zone.Detail ? SelItem
                    : screen == Screen.Library && !libHead && gridIdx < libTiles.Count ? libTiles[gridIdx].Item : null;
            if (it == null || it == StoreItem) return false;
            ShowOptions(it);
            return true;
        }

        void OpenHub(Item it)
        {
            if (it == null || it.Source == Source.App) return;
            if (screen != Screen.Home) GoHome();
            if (!HubOpen) hubReturn = zone;
            hubItem = it;
            zone = Zone.Actions; actIdx = 0;
            audio.Play("open");
            UpdateInfo();
            UpdateHomeFocus();
        }

        void CloseHub()
        {
            audio.Play("back");
            zone = hubReturn is Zone.Groups && groups.Count > 0 ? Zone.Groups : Zone.Row;
            UpdateHomeFocus();
            ScheduleBackground();
        }

    }
}
