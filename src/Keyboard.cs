using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Konsole
{
    /// <summary>Bildschirmtastatur fuer die Suche, komplett mit dem Controller bedienbar.</summary>
    public sealed partial class MainWindow
    {
        Grid oskLayer; Border oskBox; TextBlock oskText;
        readonly List<List<(Border b, TextBlock t, string key)>> oskRows = new();
        int oskRow, oskCol; bool oskOpen;
        StackPanel oskSug;                                      // Vorschlaege: passende Spiele, eine Reihe ueber den Tasten (oskRow == -1)
        readonly List<(Border b, TextBlock t, string name)> oskSugs = new();

        static readonly string[][] OskLayout =
        {
            new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0" },
            new[] { "Q", "W", "E", "R", "T", "Z", "U", "I", "O", "P" },
            new[] { "A", "S", "D", "F", "G", "H", "J", "K", "L", "Ö" },
            new[] { "Y", "X", "C", "V", "B", "N", "M", "Ä", "Ü", "-" },
            new[] { "␣ Leerzeichen", "⌫ Löschen", "Alles löschen", "Fertig" },
        };

        void BuildOsk()
        {
            oskLayer = new Grid { Visibility = Visibility.Collapsed, Background = U.Black(0.45) };
            var panel = new StackPanel();
            oskText = U.Text("", 30, FontWeights.Normal);
            var field = new Border
            {
                Height = 64, CornerRadius = R4, Background = U.White(0.1), Padding = new Thickness(28, 0, 28, 0), Margin = new Thickness(0, 0, 0, 22),
                Child = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { U.Icon(U.IcSearch, 24, U.White(0.6)), oskText } },
            };
            oskText.Margin = new Thickness(16, 0, 0, 0);
            panel.Children.Add(field);
            oskSug = new StackPanel { Orientation = Orientation.Horizontal, Height = 58, Margin = new Thickness(4, -8, 4, 12) };
            panel.Children.Add(oskSug);
            foreach (var row in OskLayout)
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
                var list = new List<(Border, TextBlock, string)>();
                foreach (var k in row)
                {
                    bool wide = k.Length > 1;
                    var t = U.Text(k, wide ? 21 : 27, FontWeights.Normal);
                    t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center;
                    var b = new Border
                    {
                        Width = wide ? 207 : 76, Height = 70, Margin = new Thickness(4), CornerRadius = R4,
                        Background = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)), Child = t, Cursor = Cursors.Hand,
                    };
                    int r = oskRows.Count, c = list.Count;
                    b.MouseLeftButtonUp += (_, _) => { oskRow = r; oskCol = c; OskPress(); };
                    list.Add((b, t, k));
                    sp.Children.Add(b);
                }
                oskRows.Add(list);
                panel.Children.Add(sp);
            }
            var hint = U.Text("A Taste   ·   X Löschen   ·   Y Leerzeichen   ·   B Schließen", 18, FontWeights.Normal, U.White(0.5));
            hint.HorizontalAlignment = HorizontalAlignment.Center; hint.Margin = new Thickness(0, 18, 0, 0);
            panel.Children.Add(hint);
            oskBox = new Border
            {
                Padding = new Thickness(34, 30, 34, 26), CornerRadius = R4, Background = CardBg,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 90),
                Effect = new DropShadowEffect { BlurRadius = 70, ShadowDepth = 16, Opacity = 0.6 }, Child = panel,
                RenderTransform = new TranslateTransform(),
            };
            oskLayer.Children.Add(oskBox);
            stage.Children.Add(oskLayer);
        }

        void OpenOsk()
        {
            if (oskLayer == null) BuildOsk();
            oskOpen = true; oskRow = 1; oskCol = 0;
            FocusSink();
            libHead = true; headIdx = chips.Count;
            oskLayer.Visibility = Visibility.Visible;
            U.To(oskLayer, OpacityProperty, 1, 220, U.Soft, 0, 0);
            U.To((TranslateTransform)oskBox.RenderTransform, TranslateTransform.YProperty, 0, 500, U.Out, 0, 80);
            audio.Play("open");
            UpdateOsk();
            UpdateLibFocus();
        }

        void CloseOsk()
        {
            if (!oskOpen) return;
            oskOpen = false;
            audio.Play("close");
            U.To(oskLayer, OpacityProperty, 0, 200, U.Soft, 0, null, () => { if (!oskOpen) oskLayer.Visibility = Visibility.Collapsed; });
            if (libTiles.Count > 0) { libHead = false; gridIdx = 0; }
            UpdateLibFocus();
        }

        void UpdateOsk()
        {
            RenderSuggestions();
            oskText.Text = search.Text.Length == 0 ? "Suchen" : search.Text + "▏";
            oskText.Foreground = search.Text.Length == 0 ? U.White(0.45) : Brushes.White;
            for (int r = 0; r < oskRows.Count; r++)
                for (int c = 0; c < oskRows[r].Count; c++)
                {
                    bool f = r == oskRow && c == oskCol;
                    var (b, t, _) = oskRows[r][c];
                    ((SolidColorBrush)b.Background).Color = f ? U.Fill.Color : Color.FromArgb(26, 255, 255, 255);
                    t.Foreground = Brushes.White;
                }
            UpdateHints();
        }

        /// <summary>Bis zu 4 Spiele, deren Name (oder ein Wort darin) mit dem Getippten beginnt.</summary>
        void RenderSuggestions()
        {
            var q = search.Text.Trim();
            var names = q.Length == 0 ? new List<string>() : items.Where(i => i.Source != Source.App)
                .Select(i => i.Name).Distinct()
                .Select(n => (n, score: n.StartsWith(q, StringComparison.CurrentCultureIgnoreCase) ? 0
                    : n.Split(' ', '-', ':').Any(w => w.StartsWith(q, StringComparison.CurrentCultureIgnoreCase)) ? 1
                    : n.Contains(q, StringComparison.CurrentCultureIgnoreCase) ? 2 : 9))
                .Where(x => x.score < 9).OrderBy(x => x.score).ThenBy(x => x.n.Length).Take(4).Select(x => x.n).ToList();
            if (names.SequenceEqual(oskSugs.Select(s => s.name)))
            {
                for (int i = 0; i < oskSugs.Count; i++) Highlight(i);
                return;
            }
            oskSug.Children.Clear(); oskSugs.Clear();
            foreach (var n in names)
            {
                var t = U.Text(n, 21, FontWeights.Normal);
                t.VerticalAlignment = VerticalAlignment.Center; t.TextTrimming = TextTrimming.CharacterEllipsis; t.MaxWidth = 170;
                var b = new Border
                {
                    Height = 50, Padding = new Thickness(20, 0, 20, 0), Margin = new Thickness(0, 0, 10, 0), CornerRadius = R4,
                    Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), Child = t, Cursor = Cursors.Hand, Opacity = 0,
                };
                int idx = oskSugs.Count;
                b.MouseLeftButtonUp += (_, _) => { oskRow = -1; oskCol = idx; OskPress(); };
                oskSugs.Add((b, t, n));
                oskSug.Children.Add(b);
                U.To(b, OpacityProperty, 1, 220, U.Soft, idx * 40);
            }
            if (oskRow == -1 && oskSugs.Count == 0) { oskRow = 0; oskCol = 0; }
            if (oskRow == -1) oskCol = Math.Min(oskCol, oskSugs.Count - 1);
            for (int i = 0; i < oskSugs.Count; i++) Highlight(i);

            void Highlight(int i)
            {
                bool f = oskRow == -1 && oskCol == i;
                ((SolidColorBrush)oskSugs[i].b.Background).Color = f ? U.Fill.Color : Color.FromArgb(40, 255, 255, 255);
                oskSugs[i].t.Foreground = Brushes.White;
            }
        }

        void OskPress()
        {
            if (oskRow == -1)
            {
                // Vorschlag gewaehlt: genau dieses Spiel suchen und Tastatur schliessen
                if (oskCol < oskSugs.Count) { audio.Play("select"); search.Text = oskSugs[oskCol].name; CloseOsk(); }
                return;
            }
            var key = oskRows[oskRow][oskCol].key;
            audio.Play("move");
            if (key.StartsWith("␣")) search.Text += " ";
            else if (key.StartsWith("⌫")) { if (search.Text.Length > 0) search.Text = search.Text[..^1]; }
            else if (key == "Alles löschen") search.Text = "";
            else if (key == "Fertig") { CloseOsk(); return; }
            else search.Text += key.ToLowerInvariant();
            UpdateOsk();
        }

        void OskInput(Btn b)
        {
            switch (b)
            {
                case Btn.B: case Btn.Start: CloseOsk(); return;
                case Btn.A: OskPress(); return;
                case Btn.X: if (search.Text.Length > 0) search.Text = search.Text[..^1]; audio.Play("back"); UpdateOsk(); return;
                case Btn.Y: search.Text += " "; audio.Play("move"); UpdateOsk(); return;
                case Btn.Left: case Btn.Right:
                    int n = oskCol + (b == Btn.Left ? -1 : 1);
                    if (n < 0 || n >= (oskRow == -1 ? oskSugs.Count : oskRows[oskRow].Count)) { audio.Play("edge"); return; }
                    oskCol = n; audio.Play("move"); UpdateOsk(); return;
                case Btn.Up: case Btn.Down:
                    int r = oskRow + (b == Btn.Up ? -1 : 1);
                    if (r < (oskSugs.Count > 0 ? -1 : 0) || r >= oskRows.Count) { audio.Play("edge"); return; }
                    if (r == -1) { oskRow = -1; oskCol = 0; audio.Play("move"); UpdateOsk(); return; }
                    // Spalte proportional uebernehmen (unterste Reihe hat breitere Tasten)
                    double frac = oskRow == -1 ? 0.05 : (oskCol + 0.5) / oskRows[oskRow].Count;
                    oskRow = r; oskCol = Math.Clamp((int)(frac * oskRows[r].Count), 0, Math.Max(0, oskRows[r].Count - 1));
                    audio.Play("move"); UpdateOsk(); return;
            }
        }
    }
}
