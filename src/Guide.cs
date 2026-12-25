using System;
using System.Collections.Generic;
using System.Linq;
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
    /// Der Guide: faehrt mit der Xbox-Taste von links herein. Oben Reiter als Symbole (LB/RB), darunter eine Liste.
    /// Von hier kommt man aus jedem Bildschirm ueberall hin.
    /// </summary>
    public sealed partial class MainWindow
    {
        const double GuideX = 60, GuideY = 44, GuideW = 600, GuideH = 930;
        TranslateTransform guideShift; StackPanel guideHints;
        StackPanel guideTabs, guideList; TextBlock guideTitle, ccClock, ccDate;
        int guideTab, guideIdx;

        sealed class GuideRow { public Border Box; public System.Action Act; public bool More; }
        readonly List<GuideRow> guideRows = new();
        static readonly (string key, string icon, string title)[] GuidePages =
        {
            ("home", U.IcHome, "Start"), ("friends", U.IcFriends, "Freunde"), ("awards", U.IcTrophy, "Erfolge"),
            ("media", U.IcCamera, "Aufnahmen"), ("news", U.IcBell, "Benachrichtigungen"), ("profile", U.IcUser, "Profil & System"),
        };

        void BuildCc()
        {
            ccLayer = new Grid { Visibility = Visibility.Collapsed };
            // deutlich ueber den Rand hinaus, damit auch breite Bildschirme ganz abgedunkelt sind
            var shade = new Rectangle { Fill = U.Black(0.78), Margin = new Thickness(-2000) };
            shade.MouseLeftButtonUp += (_, _) => CloseCc();
            ccLayer.Children.Add(shade);
            guideShift = new TranslateTransform(-40, 0);
            var c = new Canvas { Width = GuideW, Height = GuideH };
            guideTabs = new StackPanel { Orientation = Orientation.Horizontal };
            var strip = new Border { Width = GuideW, Height = 84, Background = U.Hex("#1A1A1A"), CornerRadius = new CornerRadius(8, 8, 0, 0), Child = guideTabs };
            c.Children.Add(strip);
            for (int i = 0; i < GuidePages.Length; i++)
            {
                int idx = i;
                var b = new Border
                {
                    Width = GuideW / GuidePages.Length, Height = 84, Background = Brushes.Transparent, BorderThickness = new Thickness(0, 0, 0, 5), BorderBrush = Brushes.Transparent,
                    Child = U.Icon(GuidePages[i].icon, 30, new SolidColorBrush(Colors.White)), Cursor = Cursors.Hand,
                };
                b.MouseLeftButtonUp += (_, _) => { audio.Play("tab"); guideTab = idx; guideIdx = 0; RenderGuide(true); };
                guideTabs.Children.Add(b);
            }
            guideTitle = U.Text("", 27, FontWeights.SemiBold);
            U.Place(guideTitle, 28, 108);
            c.Children.Add(guideTitle);
            guideList = new StackPanel { Width = GuideW - 24 };
            U.Place(guideList, 12, 158);
            c.Children.Add(guideList);
            ccLayer.Children.Add(new Border
            {
                Width = GuideW, Height = GuideH, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(GuideX, GuideY, 0, 0),
                CornerRadius = new CornerRadius(8), Background = CardBg, RenderTransform = guideShift, Child = c,
                Effect = new DropShadowEffect { BlurRadius = 50, ShadowDepth = 8, Opacity = 0.5 },
            });
            // rechts oben auf der abgedunkelten Flaeche: grosse Uhr, unten Hinweise zu den Tasten
            ccClock = U.Text("", 58, FontWeights.Light); ccClock.HorizontalAlignment = HorizontalAlignment.Right;
            ccDate = U.Text("", 22, FontWeights.Normal, U.White(0.8)); ccDate.HorizontalAlignment = HorizontalAlignment.Right;
            ccLayer.Children.Add(new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 50, 72, 0), Children = { ccClock, ccDate } });
            guideHints = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(GuideX + 4, 0, 0, 40) };
            void Hint(string k, string text, Color col)
            {
                guideHints.Children.Add(Glyph(k, col));
                var t = U.Text(text, 20, FontWeights.Normal); t.Margin = new Thickness(12, 0, 34, 0); t.VerticalAlignment = VerticalAlignment.Center;
                guideHints.Children.Add(t);
            }
            Hint("Y", "Screenshot", Color.FromRgb(0xFF, 0xD3, 0x4D)); Hint("X", "Clip speichern", Color.FromRgb(0x5A, 0xA8, 0xFF)); Hint("☰", "Ein/Aus", Color.FromRgb(0xD0, 0xD0, 0xD0));
            ccLayer.Children.Add(guideHints);
            stage.Children.Add(ccLayer);
            BuildPopup();
        }

        void OpenCc() => OpenCc("home");

        void OpenCc(string page)
        {
            if (ccOpen || screen is Screen.Intro or Screen.Profile or Screen.PressAny) return;
            ccOpen = true;
            guideTab = Math.Max(0, Array.FindIndex(GuidePages, p => p.key == page)); guideIdx = 0;
            FocusSink();
            audio.Play("open");
            ccLayer.Visibility = Visibility.Visible;
            U.To(topRight, OpacityProperty, 0, 160, U.Soft);   // der Guide zeigt seine eigene grosse Uhr
            U.To(ccLayer, OpacityProperty, 1, 160, U.Soft, 0, 0);
            U.To(guideShift, TranslateTransform.XProperty, 0, 260, U.Out, 0, -40);
            RenderGuide(false);
            RefreshFocus();
        }

        void CloseCc()
        {
            if (!ccOpen) return;
            ccOpen = false;
            if (popupOpen) ClosePopup(false);
            audio.Play("close");
            U.To(guideShift, TranslateTransform.XProperty, -40, 200, U.Soft);
            U.To(ccLayer, OpacityProperty, 0, 200, U.Soft, 0, null, () => { if (!ccOpen) ccLayer.Visibility = Visibility.Collapsed; });
            RefreshFocus();
        }

        void RefreshLiveCards() => RenderGuide(false);

        // ================================================================ Inhalt

        void RenderGuide(bool slide)
        {
            guideRows.Clear(); guideList.Children.Clear();
            var page = GuidePages[guideTab];
            guideTitle.Text = page.title;
            for (int i = 0; i < guideTabs.Children.Count; i++)
            {
                var b = (Border)guideTabs.Children[i];
                b.BorderBrush = i == guideTab ? U.Focus : Brushes.Transparent;
                ((SolidColorBrush)((Path)b.Child).Fill).Color = Color.FromArgb((byte)(i == guideTab ? 255 : 140), 255, 255, 255);
            }
            void Go(System.Action a) { CloseCc(); GoHome(); a(); }
            switch (page.key)
            {
                case "home":
                    Row(U.IcHome, "Startseite", null, () => Go(() => { zone = Zone.Row; UpdateHomeFocus(); }));
                    Row(U.IcLibrary, "Meine Spiele & Apps", null, ShowGamesFlyout, true);
                    Head("Zuletzt benutzt");
                    foreach (var it in RecentForGuide())
                    {
                        var g = it;
                        var r = Row(null, g.Name, IsRunning(g) ? (g == SuspendedApp ? "Pausiert" : "Läuft gerade") : null, () => { CloseCc(); PlayItem(g); });
                        Thumb(r, g);
                    }
                    Head(null);
                    int dl = DownloadCount();
                    Row(U.IcBag, "Store", null, () => Go(OpenStore));
                    Row(U.IcDownload, "Warteschlange", dl > 0 ? $"{dl} aktiv" : null, OpenDownloads);
                    Row(U.IcSound, "Ton & Musik", null, () => { guideTab = GuidePages.Length - 1; guideIdx = 2; RenderGuide(true); });
                    break;
                case "friends":
                    if (friends.Count == 0) Row(U.IcFriends, "Noch keine Freunde", "In Steam anmelden, um sie hier zu sehen", () => { CloseCc(); OpenFriends(); });
                    foreach (var f in friends.Take(9))
                    {
                        var r = Row(null, f.Name, f.Status, () => { CloseCc(); OpenFriends(); });
                        Face(r, f);
                    }
                    if (friends.Count > 0) Row(U.IcFriends, "Alle Freunde", null, () => { CloseCc(); OpenFriends(); });
                    break;
                case "awards":
                    int got = Trophies().Count(t => st.Stats.Trophies.ContainsKey(t.Id));
                    Row(U.IcTrophy, $"{TrophyPoints()} Punkte", $"{got} von {Trophies().Count} Erfolgen", () => Go(OpenProfileView));
                    Head("Zuletzt freigeschaltet");
                    foreach (var t in Trophies().Where(t => st.Stats.Trophies.ContainsKey(t.Id)).OrderByDescending(t => st.Stats.Trophies[t.Id]).Take(6))
                        Row(U.IcStar, t.Name, t.Desc, () => Go(OpenProfileView));
                    Row(U.IcGrid, "Alle Erfolge", null, () => Go(OpenProfileView));
                    break;
                case "media":
                    Row(U.IcCamera, "Screenshot aufnehmen", null, () => { CloseCc(); Delay(450, TakeScreenshot); });
                    Row(U.IcRestart, "Aufnehmen, was gerade passiert ist", "Clip der letzten 30 Sekunden", () => { CloseCc(); TakeClip(); });
                    Row(U.IcImage, "Medien-Galerie", null, () => { CloseCc(); OpenGallery(); });
                    break;
                case "news":
                    if (notifications.Count == 0) Row(U.IcBell, "Keine neuen Benachrichtigungen", null, null);
                    foreach (var (time, text) in notifications.Take(10).ToList()) Row(U.IcBell, text, time.ToString("HH:mm"), null);
                    break;
                default:
                    var who = Row(null, UserName, $"{TrophyPoints()} Punkte", () => Go(OpenProfileView));
                    SetFace(who, Avatar46());
                    Row(U.IcGear, "Einstellungen", null, () => Go(OpenSettings));
                    int vol = SystemAudio.GetVolume();
                    Row(U.IcSound, "Ton", SystemAudio.IsMuted() ? "stumm" : vol < 0 ? null : $"{vol} %", () => ShowAudioMenu());
                    Row(U.IcMusic, "Musik", S.Music != "off" ? "an" : "aus", () =>
                    {
                        if (S.Music != "off") { S.LastMusic = S.Music; S.Music = "off"; }
                        else S.Music = S.LastMusic == "off" ? "space" : S.LastMusic;
                        ApplyAudioSettings(); st.Save(); RenderGuide(false);
                    });
                    Row(U.IcUser, "Benutzer wechseln", null, () => { CloseCc(); GoHome(); Logout(); });
                    Row(U.IcPower, "Ein/Aus", null, ShowPowerMenu);
                    break;
            }
            guideIdx = Math.Clamp(guideIdx, 0, Math.Max(0, guideRows.Count - 1));
            if (slide)
            {
                var tr = new TranslateTransform(); guideList.RenderTransform = tr;
                U.To(tr, TranslateTransform.XProperty, 0, 300, U.Out, 0, 36);
                U.To(guideList, OpacityProperty, 1, 220, U.Soft, 0, 0);
            }
            UpdateCcFocus();
        }

        /// <summary>Zweite Karte neben dem Guide: alles ansehen, zuletzt gespielt, Gruppen.</summary>
        void ShowGamesFlyout()
        {
            void Go(System.Action a) { CloseCc(); GoHome(); a(); }
            void Lib(string f) => Go(() => { filter = f; gridIdx = 0; OpenLibrary(false); });
            var e = new List<(string, bool, System.Action)> { ("Alle anzeigen", false, () => Lib("all")) };
            foreach (var it in RecentForGuide()) { var g = it; e.Add((g.Name, false, () => { CloseCc(); PlayItem(g); })); }
            if (items.Any(i => i.Favorite)) e.Add(("Favoriten", false, () => Lib("fav")));
            foreach (var c in st.Collections.Where(c => c.Value.Count > 0).OrderBy(c => c.Key).Take(3)) { var k = c.Key; e.Add((k, false, () => Lib("col:" + k))); }
            ShowPopup("Meine Spiele & Apps", e, GuideX + GuideW + 16, GuideY, 0);
        }

        List<Item> RecentForGuide()
        {
            var l = items.Where(i => i.LastPlayed > 0 && !st.Hidden.Contains(i.Id)).OrderByDescending(i => i.LastPlayed).Take(5).ToList();
            if (RunningItem is { } r) { l.Remove(r); l.Insert(0, r); }
            if (SuspendedApp is { } p) { l.Remove(p); l.Insert(0, p); }
            return l.Take(5).ToList();
        }

        void Head(string text)
        {
            if (text == null) { guideList.Children.Add(new Rectangle { Height = 1, Fill = U.White(0.12), Margin = new Thickness(16, 10, 16, 10) }); return; }
            var t = U.Text(text, 18, FontWeights.SemiBold, U.White(0.6));
            t.Margin = new Thickness(18, 14, 0, 6);
            guideList.Children.Add(t);
        }

        GuideRow Row(string icon, string title, string sub, System.Action act, bool more = false)
        {
            var face = new Grid { Width = 48, Height = 48, HorizontalAlignment = HorizontalAlignment.Left };
            if (icon != null) face.Children.Add(U.Icon(icon, 27, Brushes.White));
            var t = U.Text(title, 22, FontWeights.SemiBold); t.TextTrimming = TextTrimming.CharacterEllipsis;
            var texts = new StackPanel { Margin = new Thickness(66, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { t } };
            if (sub != null)
            {
                var s = U.Text(sub, 17, FontWeights.Normal, U.White(0.65)); s.TextTrimming = TextTrimming.CharacterEllipsis;
                texts.Children.Add(s);
            }
            var row = new GuideRow
            {
                Act = act, More = more,
                Box = new Border
                {
                    Height = 66, CornerRadius = R4, BorderThickness = new Thickness(4), BorderBrush = Brushes.Transparent, Background = Brushes.Transparent,
                    Padding = new Thickness(10, 0, 14, 0), Child = new Grid { Children = { face, texts } }, Cursor = Cursors.Hand,
                },
            };
            if (more)   // Pfeil: hier klappt rechts eine zweite Karte auf
            {
                var arrow = U.Icon("!M9 5L16 12L9 19", 22, U.White(0.8)); arrow.HorizontalAlignment = HorizontalAlignment.Right;
                ((Grid)row.Box.Child).Children.Add(arrow);
            }
            int idx = guideRows.Count;
            row.Box.MouseLeftButtonUp += (_, _) => { guideIdx = idx; UpdateCcFocus(); CcInput(Btn.A); };
            guideRows.Add(row);
            guideList.Children.Add(row.Box);
            return row;
        }

        static void SetFace(GuideRow r, UIElement face)
        {
            var g = (Grid)((Grid)r.Box.Child).Children[0];
            g.Children.Clear(); g.Children.Add(face);
        }

        async void Thumb(GuideRow r, Item it)
        {
            var b = new Border { CornerRadius = new CornerRadius(6), Background = it.Tint != null ? U.Hex(it.Tint) : U.Hex("#3A3A3A") };
            if (it.Tint != null || it.Source == Source.App)
            {
                if (it.Source == Source.App && AppIcons.Get(it) is { } ic) b.Child = new Image { Source = ic, Margin = new Thickness(7) };
                else { var l = U.Text(it.Name.Substring(0, 1), 24, FontWeights.Bold); l.HorizontalAlignment = HorizontalAlignment.Center; l.VerticalAlignment = VerticalAlignment.Center; b.Child = l; }
            }
            SetFace(r, b);
            if (it.Tint != null) return;
            var src = await TileArt(it, 360);
            if (src != null) { b.Child = null; b.Background = new ImageBrush(src) { Stretch = Stretch.UniformToFill }; }
        }

        void Face(GuideRow r, Friend f)
        {
            string[] cols = { "#2F6FE4", "#1F8A84", "#C0453F", "#D9822B", "#3E9C4B", "#7A5AC8" };
            var ini = U.Text(f.Name.Substring(0, 1).ToUpperInvariant(), 23, FontWeights.Normal);
            ini.HorizontalAlignment = HorizontalAlignment.Center; ini.VerticalAlignment = VerticalAlignment.Center;
            var pic = new Border { CornerRadius = new CornerRadius(24), Background = U.Hex(cols[f.Name.Sum(ch => ch) % cols.Length]), Child = ini };
            if (f.Avatar != null) { pic.Child = null; LoadStoreImage(pic, f.Avatar, 96); }
            var dot = new Ellipse
            {
                Width = 15, Height = 15, Stroke = U.Hex("#1E1E1E"), StrokeThickness = 3, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                Fill = f.State == "offline" ? U.Hex("#6E6E6E") : U.Hex("#5FD35F"),
            };
            SetFace(r, new Grid { Children = { pic, dot } });
        }

        UIElement Avatar46() => currentProfile != null ? ProfileFace(currentProfile, 48) : IconFace(U.IcUser, 48);

        // ================================================================ Fokus und Eingabe

        void UpdateCcFocus()
        {
            bool blocked = dialogOpen || popupOpen;
            for (int i = 0; i < guideRows.Count; i++)
            {
                bool f = !blocked && i == guideIdx;
                guideRows[i].Box.BorderBrush = f ? U.Focus : Brushes.Transparent;
                guideRows[i].Box.Background = f ? U.Hex("#383838") : Brushes.Transparent;
            }
            UpdateHints();
        }

        void CcInput(Btn b)
        {
            if (b == Btn.B) { CloseCc(); return; }
            if (b == Btn.Start) { audio.Play("select"); ShowPowerMenu(); return; }
            if (b == Btn.Y) { CloseCc(); Delay(450, TakeScreenshot); return; }
            if (b == Btn.X) { CloseCc(); TakeClip(); return; }
            if (b == Btn.Right && guideIdx < guideRows.Count && guideRows[guideIdx].More) { audio.Play("select"); guideRows[guideIdx].Act(); return; }
            if (b is Btn.LB or Btn.RB or Btn.Left or Btn.Right)
            {
                int n = Math.Clamp(guideTab + (b is Btn.LB or Btn.Left ? -1 : 1), 0, GuidePages.Length - 1);
                if (n == guideTab) { audio.Play("edge"); return; }
                guideTab = n; guideIdx = 0; audio.Play("tab"); RenderGuide(true);
            }
            else if (b is Btn.Up or Btn.Down)
            {
                int n = Math.Clamp(guideIdx + (b == Btn.Up ? -1 : 1), 0, Math.Max(0, guideRows.Count - 1));
                if (n == guideIdx) { audio.Play("edge"); return; }
                guideIdx = n; audio.Play("move"); UpdateCcFocus();
            }
            else if (b == Btn.A && guideIdx < guideRows.Count)
            {
                var act = guideRows[guideIdx].Act;
                if (act == null) { audio.Play("edge"); return; }
                audio.Play("select"); act();
            }
        }
    }
}
