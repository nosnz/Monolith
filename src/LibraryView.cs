using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Konsole
{
    /// <summary>"Meine Spiele &amp; Apps": Leiste mit Profil, Suche, Bereichen, Verwalten und Speicherring; rechts das Kachelraster.</summary>
    public sealed partial class MainWindow
    {
        const double LibGap = 22, LibGridY = 196, LibGridH = H - LibGridY - 80;
        Canvas storageRing; TextBlock storageText;
        double gridOff;

        void BuildLibrary()
        {
            library = NewPage(true);
            RailProfile(library);

            search = new TextBox
            {
                Background = Brushes.Transparent, Foreground = Brushes.White, CaretBrush = Brushes.White,
                BorderThickness = new Thickness(0), FontSize = 21, FontFamily = U.Font, VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(0), FocusVisualStyle = null,
            };
            search.TextChanged += (_, _) =>
            {
                searchHint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                gridIdx = 0; RenderGrid();
            };
            search.GotKeyboardFocus += (_, _) => { libHead = true; headIdx = chips.Count; UpdateLibFocus(); };
            searchHint = U.Text("Suchen", 21, FontWeights.Normal, U.White(0.6));
            searchHint.IsHitTestVisible = false; searchHint.VerticalAlignment = VerticalAlignment.Center;
            var icon = U.Icon(U.IcSearch, 23, U.White(0.85)); icon.HorizontalAlignment = HorizontalAlignment.Left;
            searchBox = new Border
            {
                Width = RailW - 60, Height = 58, CornerRadius = R4, Padding = new Thickness(18, 0, 16, 0), Background = U.Hex("#2A2A2A"),
                BorderThickness = new Thickness(4), BorderBrush = Brushes.Transparent,
                Child = new Grid { Children = { icon, new Grid { Margin = new Thickness(40, 0, 0, 0), Children = { searchHint, search } } } },
            };
            U.Place(searchBox, 30, 146);
            library.Children.Add(searchBox);
            chipPanel = new StackPanel { Width = RailW - 60 };
            U.Place(chipPanel, 30, 222);
            library.Children.Add(chipPanel);

            // Speicherplatz unten in der Leiste
            storageRing = new Canvas { Width = 84, Height = 84 };
            U.Place(storageRing, 48, 950);
            library.Children.Add(storageRing);
            storageText = U.Text("", 18, FontWeights.Normal, U.White(0.8)); storageText.LineHeight = 26;
            U.Place(storageText, 152, 978);
            library.Children.Add(storageText);

            libTitle = U.Text("", 36, FontWeights.SemiBold);
            U.Place(libTitle, PageX, 60);
            library.Children.Add(libTitle);
            libCount = U.Text("", 20, FontWeights.Normal, U.White(0.65));
            U.Place(libCount, PageX, 118);
            library.Children.Add(libCount);

            gridShift = new TranslateTransform();
            gridPanel = new Canvas { RenderTransform = gridShift };
            Viewport(library, PageX, LibGridY, PageW, LibGridH, gridPanel);
        }

        void DrawStorage()
        {
            storageRing.Children.Clear();
            long free = 0, total = 0;
            foreach (var d in DriveInfo.GetDrives())
                try { if (d.IsReady && d.DriveType == DriveType.Fixed) { free += d.AvailableFreeSpace; total += d.TotalSize; } } catch { }
            if (total == 0) { storageText.Text = ""; return; }
            double used = 1 - free / (double)total, a = Math.Min(used, 0.9999) * 2 * Math.PI;
            storageRing.Children.Add(new Ellipse { Width = 84, Height = 84, Stroke = U.Hex("#3A3A3A"), StrokeThickness = 8 });
            var fig = new PathFigure { StartPoint = new Point(42, 4) };
            fig.Segments.Add(new ArcSegment(new Point(42 + 38 * Math.Sin(a), 42 - 38 * Math.Cos(a)), new Size(38, 38), 0, used > 0.5, SweepDirection.Clockwise, true));
            storageRing.Children.Add(new System.Windows.Shapes.Path { Data = new PathGeometry { Figures = { fig } }, Stroke = U.Focus, StrokeThickness = 8 });
            var t = U.Text($"{used * 100:0} %", 19, FontWeights.SemiBold); t.Width = 84; t.TextAlignment = TextAlignment.Center;
            U.Place(t, 0, 28); storageRing.Children.Add(t);
            storageText.Text = $"{Size(free)} frei";
        }

        void RenderChips()
        {
            chipPanel.Children.Clear(); chips.Clear();
            DrawStorage();
            var g = items.Where(i => !i.Media).ToList();
            var defs = new List<(string key, string icon, string label, string num)> { ("all", U.IcLibrary, "Alle", g.Count.ToString()) };
            if (g.Any(i => i.Favorite)) defs.Add(("fav", U.IcHeart, "Favoriten", g.Count(i => i.Favorite).ToString()));
            void Src(Source s, string key, string label) { int n = g.Count(i => i.Source == s); if (n > 0) defs.Add((key, s == Source.App ? U.IcApps : U.IcGamepad, label, n.ToString())); }
            Src(Source.Steam, "steam", "Steam"); Src(Source.Epic, "epic", "Epic Games"); Src(Source.Gog, "gog", "GOG");
            foreach (var s in new[] { Source.Xbox, Source.EA, Source.Ubisoft, Source.BattleNet }) Src(s, "src:" + s, new Item { Source = s }.SourceLabel);
            Src(Source.App, "app", "Apps");
            foreach (var c in st.Collections.Where(c => c.Value.Count > 0).OrderBy(c => c.Key).Take(3))
                defs.Add(("col:" + c.Key, U.IcStack, c.Key, c.Value.Count.ToString()));
            if (!defs.Any(d => d.key == filter)) filter = "all";
            defs.Add(("sort", U.IcSort, sortRecent ? "Sortiert: Zuletzt gespielt" : "Sortiert: A–Z", null));
            int dl = DownloadCount();
            defs.Add(("queue", U.IcDownload, "Warteschlange", dl > 0 ? dl.ToString() : null));
            double h = Math.Min(62, (930 - 222 - 50) / (double)defs.Count);
            foreach (var (key, ic, label, num) in defs)
            {
                if (key == "sort")
                {
                    var head = U.Text("Verwalten", 18, FontWeights.SemiBold, U.White(0.6)); head.Margin = new Thickness(24, 16, 0, 8);
                    chipPanel.Children.Add(head);
                }
                string k = key;
                var r = MakeRailItem(key, ic, label, num, () => { libHead = true; headIdx = chips.FindIndex(c => c.key == k); audio.Play("select"); PickChip(true); }, h);
                chips.Add((r, key, label));
                chipPanel.Children.Add(r.Box);
            }
        }

        static bool IsAction(string key) => key is "sort" or "queue";

        /// <summary>Filter anwenden, sobald man darauf steht; Sortierung und Warteschlange reagieren nur auf A.</summary>
        void PickChip(bool pressed)
        {
            if (headIdx >= chips.Count) return;
            var key = chips[headIdx].key;
            if (key == "queue") { if (pressed) OpenDownloads(); return; }
            if (key == "sort") { if (!pressed) return; sortRecent = !sortRecent; }
            else if (key == filter) { UpdateLibFocus(); return; }
            else filter = key;
            RenderChips();
            gridIdx = 0; RenderGrid();
            UpdateLibFocus();
        }

        void CycleFilter(int d)
        {
            var keys = chips.Where(c => !IsAction(c.key)).Select(c => c.key).ToList();
            int i = keys.IndexOf(filter), n = Math.Clamp(i + d, 0, Math.Max(0, keys.Count - 1));
            if (n == i) { audio.Play("edge"); return; }
            audio.Play("tab");
            headIdx = chips.FindIndex(c => c.key == keys[n]);
            PickChip(false);
        }

        LibTile MakeLibTile(Item it, int i)
        {
            LibTile lt = null;
            var t = MakeTile(it, Cell, _ =>
            {
                int idx = libTiles.IndexOf(lt);
                if (!libHead && idx == gridIdx) PlayItem(it);
                else { libHead = false; gridIdx = idx; FocusSink(); audio.Play("move"); UpdateLibFocus(); }
            });
            if (it.Favorite)
                t.Root.Children.Add(new Border
                {
                    Width = 34, Height = 34, CornerRadius = R4, Background = U.Black(0.7), Margin = new Thickness(8),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Child = U.Icon(U.IcHeart, 18, Brushes.White),
                });
            U.Place(t.Root, (i % Cols) * (Cell + LibGap), (i / Cols) * (Cell + LibGap));
            gridPanel.Children.Add(t.Root);
            return lt = new LibTile { Root = t.Root, Ring = t.Ring, Scale = t.Scale, Name = t.Name, Item = it };
        }

        void UpdateLibFocus()
        {
            bool overlay = ccOpen || dialogOpen || popupOpen;
            for (int i = 0; i < chips.Count; i++)
                StyleRail(chips[i].b, chips[i].key == filter, !overlay && libHead && headIdx == i);
            searchBox.BorderBrush = !overlay && libHead && headIdx == chips.Count ? U.Focus : Brushes.Transparent;
            for (int i = 0; i < libTiles.Count; i++)
            {
                var t = libTiles[i];
                bool f = !libHead && i == gridIdx;
                U.To(t.Ring, OpacityProperty, f && !overlay ? 1 : 0, 120, U.Soft);
                U.To(t.Name, OpacityProperty, f ? 1 : 0, 140, U.Soft);
                Panel.SetZIndex(t.Root, f ? 1 : 0);
            }
            if (!libHead && libTiles.Count > 0) EnsureVisible(gridIdx / Cols);
            else if (libHead) { gridOff = 0; U.To(gridShift, TranslateTransform.YProperty, 0, 320); }
            UpdateHints();
        }

        void EnsureVisible(int row) => ScrollTo(gridShift, ref gridOff, row * (Cell + LibGap), Cell, LibGridH);

        void LibInput(Btn b)
        {
            if (b == Btn.B) { CloseLibrary(); return; }
            if (b is Btn.LB or Btn.RB) { CycleFilter(b == Btn.LB ? -1 : 1); return; }
            if (b == Btn.X)
            {
                libHead = true; headIdx = chips.Count; UpdateLibFocus();
                if (padMode) OpenOsk(); else { audio.Play("select"); Keyboard.Focus(search); }
                return;
            }
            if (libHead)
            {
                // Reihenfolge in der Leiste: Suchfeld, dann die Filter, zuletzt "Verwalten"
                int pos = headIdx >= chips.Count ? 0 : headIdx + 1;
                if (b is Btn.Up or Btn.Down)
                {
                    int n = Math.Clamp(pos + (b == Btn.Up ? -1 : 1), 0, chips.Count);
                    if (n == pos) { audio.Play("edge"); return; }
                    headIdx = n == 0 ? chips.Count : n - 1;
                    audio.Play("move");
                    FocusSink();
                    if (n > 0) PickChip(false);
                    UpdateLibFocus();
                }
                else if (b == Btn.Right)
                {
                    if (libTiles.Count == 0) { audio.Play("edge"); return; }
                    libHead = false; FocusSink(); audio.Play("move"); UpdateLibFocus();
                }
                else if (b == Btn.A)
                {
                    audio.Play("select");
                    if (headIdx >= chips.Count) { if (padMode) OpenOsk(); else Keyboard.Focus(search); }
                    else PickChip(true);
                }
                else if (b == Btn.Left) audio.Play("edge");
                return;
            }
            int col = gridIdx % Cols, cnt = libTiles.Count, next = -1;
            switch (b)
            {
                case Btn.Left:
                    if (col == 0) { libHead = true; headIdx = Math.Max(0, chips.FindIndex(c => c.key == filter)); audio.Play("move"); UpdateLibFocus(); return; }
                    next = gridIdx - 1; break;
                case Btn.Right: next = col < Cols - 1 && gridIdx + 1 < cnt ? gridIdx + 1 : -1; break;
                case Btn.Up: next = gridIdx >= Cols ? gridIdx - Cols : -1; break;
                case Btn.Down: next = gridIdx + Cols < cnt ? gridIdx + Cols : gridIdx / Cols < (cnt - 1) / Cols ? cnt - 1 : -1; break;
                case Btn.A: if (cnt > 0) PlayItem(libTiles[gridIdx].Item); return;
                case Btn.Y: if (cnt > 0) ToggleFavorite(libTiles[gridIdx].Item); return;
                default: return;
            }
            if (next < 0) { audio.Play("edge"); return; }
            gridIdx = next; audio.Play("move"); UpdateLibFocus();
        }
    }
}
