using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace Konsole
{
    /// <summary>
    /// Gemeinsames Geruest aller Unterseiten: deckend dunkelgrau ohne Spielbild, links eine dunklere Leiste mit Profil und
    /// Bereichen, rechts flache rechteckige Kacheln. Ausgewaehltes traegt einen Rahmen in der Akzentfarbe, der aktive Bereich einen Balken.
    /// </summary>
    public sealed partial class MainWindow
    {
        const double RailW = 480, PageX = RailW + 72, PageW = W - PageX - 72;
        static readonly Brush PageBg = U.Hex("#1F1F1F"), RailBg = U.Hex("#161616"), TileBg = U.Hex("#2E2E2E"), TileHot = U.Hex("#3D3D3D"), CardBg = U.Hex("#262626");
        static readonly CornerRadius R4 = new(4);

        /// <summary>Leere Seite. Eingesetzt wird sie direkt ueber der Startseite, damit Guide, Fenster und Hinweise darueber liegen.</summary>
        Canvas NewPage(bool rail)
        {
            var v = new Canvas { Width = W, Height = H, Visibility = Visibility.Collapsed, Opacity = 0, RenderTransform = new TranslateTransform() };
            var bg = new Rectangle { Width = W + 4000, Height = H + 4000, Fill = PageBg };
            U.Place(bg, -2000, -2000);
            v.Children.Add(bg);
            if (rail)
            {
                var r = new Rectangle { Width = RailW + 2000, Height = H + 4000, Fill = RailBg };
                U.Place(r, -2000, -2000);
                v.Children.Add(r);
            }
            stage.Children.Insert(stage.Children.IndexOf(home) + 1, v);
            return v;
        }

        void EnterPage(Screen s, Canvas v)
        {
            screen = s;
            audio.Play("open");
            foreach (var i in topIcons) i.Visibility = Visibility.Collapsed;
            avatarRing.Opacity = 0;
            v.Visibility = Visibility.Visible;
            U.To(v, OpacityProperty, 1, 200, U.Soft, 0, 0);
            U.To((TranslateTransform)v.RenderTransform, TranslateTransform.XProperty, 0, 340, U.Out, 0, 60);
            U.To(home, OpacityProperty, 0, 200, U.Soft);
            ScheduleBackground();
        }

        void LeavePage(Screen s, Canvas v)
        {
            screen = Screen.Home;
            audio.Play("back");
            foreach (var i in topIcons) i.Visibility = Visibility.Visible;
            U.To(v, OpacityProperty, 0, 180, U.Soft, 0, null, () => { if (screen != s) v.Visibility = Visibility.Collapsed; });
            U.To(home, OpacityProperty, 1, 260, U.Soft);
            if (HubOpen) zone = Zone.Row;
            BuildRow(false, SelItem?.Id);
            RefreshFocus();
        }

        // ---------------------------------------------------------------- Leiste

        /// <summary>Profil oben in der Leiste: rundes Bild, Name, darunter Punkte.</summary>
        void RailProfile(Canvas page, double y = 58)
        {
            var name = U.Text("", 23, FontWeights.SemiBold); name.TextTrimming = TextTrimming.CharacterEllipsis; name.MaxWidth = 290;
            var pts = U.Text("", 18, FontWeights.Normal, U.White(0.7));
            var box = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children = { Avatar(60, 26), new StackPanel { Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { name, pts } } },
            };
            U.Place(box, 48, y);
            page.Children.Add(box);
            page.IsVisibleChanged += (_, _) => { if (page.IsVisible) { name.Text = UserName; pts.Text = $"{TrophyPoints()} Punkte"; } };
        }

        sealed class RailItem { public Border Box; public Rectangle Bar; public TextBlock Label, Num; public string Key; public bool Sub; }

        RailItem MakeRailItem(string key, string icon, string label, string num, System.Action click, double height = 64)
        {
            var bar = new Rectangle { Width = 6, Fill = U.Focus, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, -4, -4, -4), Visibility = Visibility.Collapsed };
            var t = U.Text(label, 22, FontWeights.Normal); t.VerticalAlignment = VerticalAlignment.Center; t.TextTrimming = TextTrimming.CharacterEllipsis;
            t.Margin = new Thickness(icon != null ? 48 : 0, 0, 62, 0);
            var n = U.Text(num ?? "", 18, FontWeights.Normal, U.White(0.6)); n.HorizontalAlignment = HorizontalAlignment.Right; n.VerticalAlignment = VerticalAlignment.Center; n.Margin = new Thickness(0, 0, 14, 0);
            var g = new Grid();
            if (icon != null) { var ic = U.Icon(icon, 25, Brushes.White); ic.HorizontalAlignment = HorizontalAlignment.Left; g.Children.Add(ic); }
            g.Children.Add(t); g.Children.Add(n); g.Children.Add(bar);
            var pad = new Border { Padding = new Thickness(20, 0, 0, 0), Child = g };
            var b = new Border { Width = RailW - 60, Height = height, BorderThickness = new Thickness(4), BorderBrush = Brushes.Transparent, Background = Brushes.Transparent, Child = pad, Cursor = Cursors.Hand, CornerRadius = R4 };
            b.MouseLeftButtonUp += (_, _) => click();
            return new RailItem { Box = b, Bar = bar, Label = t, Num = n, Key = key };
        }

        static void StyleRail(RailItem r, bool active, bool focus)
        {
            r.Box.Background = active ? U.Hex("#333333") : focus ? U.Hex("#262626") : Brushes.Transparent;
            r.Box.BorderBrush = focus ? U.Focus : Brushes.Transparent;
            r.Bar.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            r.Label.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        }

        // ---------------------------------------------------------------- Kacheln

        /// <summary>Flache rechteckige Kachel mit Umriss-Symbol links und Text daneben.</summary>
        Border FlatTile(double w, double h, string icon, string label, string sub, System.Action click)
        {
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(icon != null ? 82 : 24, 0, 20, 0) };
            var l = U.Text(label, 23, FontWeights.SemiBold); l.TextTrimming = TextTrimming.CharacterEllipsis;
            texts.Children.Add(l);
            if (!string.IsNullOrEmpty(sub))
            {
                var s = U.Text(sub, 17, FontWeights.Normal, U.White(0.65)); s.TextTrimming = TextTrimming.CharacterEllipsis; s.Margin = new Thickness(0, 3, 0, 0);
                texts.Children.Add(s);
            }
            var g = new Grid();
            if (icon != null) { var ic = U.Icon(icon, 32, Brushes.White); ic.HorizontalAlignment = HorizontalAlignment.Left; ic.Margin = new Thickness(26, 0, 0, 0); g.Children.Add(ic); }
            g.Children.Add(texts);
            var b = new Border { Width = w, Height = h, Background = TileBg, BorderThickness = new Thickness(4), BorderBrush = Brushes.Transparent, CornerRadius = R4, Child = g, Cursor = Cursors.Hand };
            b.MouseLeftButtonUp += (_, _) => click?.Invoke();
            return b;
        }

        static void StyleTile(Border b, bool focus) { b.BorderBrush = focus ? U.Focus : Brushes.Transparent; b.Background = focus ? TileHot : TileBg; }

        /// <summary>Verschiebung so anpassen, dass der Bereich y..y+h sichtbar ist.</summary>
        static void ScrollTo(TranslateTransform t, ref double off, double y, double h, double view)
        {
            if (y + off < 0) off = -y; else if (y + h + off > view) off = view - y - h;
            U.To(t, TranslateTransform.YProperty, off, 320, U.Out);
        }

        /// <summary>Rechteck, das seinen Inhalt abschneidet (Scrollbereich).</summary>
        static Canvas Viewport(Canvas page, double x, double y, double w, double h, UIElement child)
        {
            var c = new Canvas { Width = w + 20, Height = h + 20, ClipToBounds = true };
            U.Place(c, x - 10, y - 10); U.Place(child, 10, 10);
            c.Children.Add(child); page.Children.Add(c);
            return c;
        }

        static Border Tag(string text) => new()
        {
            Background = U.Hex("#3A3A3A"), CornerRadius = R4, Padding = new Thickness(12, 5, 12, 6), Margin = new Thickness(0, 0, 10, 10), Child = U.Text(text, 16, FontWeights.SemiBold),
        };
    }
}
