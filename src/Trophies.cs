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
    /// Eigene Trophaeen (aus Spielzeit, Sammlung und Nutzung berechnet), Profilseite mit Trophaeen-Stufe
    /// und Statistiken, und das Benachrichtigungscenter.
    /// </summary>
    public sealed partial class MainWindow
    {
        readonly List<(DateTime time, string text)> notifications = new();

        sealed record Trophy(string Id, string Name, string Desc, int Tier, Func<bool> Done);
        static readonly string[] TierNames = { "15 P", "30 P", "90 P", "300 P" };
        static readonly int[] TierPoints = { 15, 30, 90, 300 };

        List<Trophy> trophies;

        List<Trophy> Trophies()
        {
            if (trophies != null) return trophies;
            IEnumerable<Item> Games() => items.Where(i => i.Source != Source.App);
            int MaxPlay() => Games().Select(i => i.Playtime).DefaultIfEmpty(0).Max();
            int Total() => Games().Sum(i => i.Playtime);
            long now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            trophies = new List<Trophy>
            {
                new("welcome", "Willkommen", "Starte Monolith zum ersten Mal.", 0, () => true),
                new("first", "Los geht's", "Starte ein Spiel über Monolith.", 0, () => st.Stats.Launches >= 1),
                new("collect10", "Sammler", "Habe 10 Spiele installiert.", 0, () => Games().Count() >= 10),
                new("regular", "Stammspieler", "Spiele ein Spiel insgesamt 10 Stunden.", 0, () => MaxPlay() >= 600),
                new("fav3", "Herzstücke", "Markiere 3 Spiele als Favorit.", 0, () => items.Count(i => i.Favorite) >= 3),
                new("shot1", "Schnappschuss", "Mache deinen ersten Screenshot.", 0, () => st.Stats.Screenshots >= 1),
                new("night", "Nachteule", "Starte ein Spiel zwischen Mitternacht und 4 Uhr.", 0, () => st.Stats.NightOwl),
                new("habit", "Gewohnheitstier", "Starte 25 Spiele über Monolith.", 0, () => st.Stats.Launches >= 25),
                new("collect25", "Archivar", "Habe 25 Spiele installiert.", 1, () => Games().Count() >= 25),
                new("devoted", "Hingabe", "Spiele ein Spiel insgesamt 100 Stunden.", 1, () => MaxPlay() >= 6000),
                new("marathon", "Marathon", "Komme auf 500 Stunden Gesamtspielzeit.", 1, () => Total() >= 30000),
                new("album", "Fotoalbum", "Mache 10 Screenshots.", 1, () => st.Stats.Screenshots >= 10),
                new("variety", "Abwechslung", "Spiele 8 verschiedene Spiele innerhalb von 30 Tagen.", 1,
                    () => Games().Count(i => i.LastPlayed > now() - 30 * 86400) >= 8),
                new("legend", "Legende", "Spiele ein Spiel insgesamt 500 Stunden.", 2, () => MaxPlay() >= 30000),
                new("lifetime", "Lebenswerk", "Komme auf 2000 Stunden Gesamtspielzeit.", 2, () => Total() >= 120000),
                new("collect50", "Großsammler", "Habe 50 Spiele installiert.", 2, () => Games().Count() >= 50),
            };
            trophies.Add(new("platinum", "Monolith-Meister", "Schalte alle anderen Erfolge frei.", 3,
                () => trophies.Where(t => t.Id != "platinum").All(t => st.Stats.Trophies.ContainsKey(t.Id))));
            return trophies;
        }

        int TrophyPoints() => Trophies().Where(t => st.Stats.Trophies.ContainsKey(t.Id)).Sum(t => TierPoints[t.Tier]);
        int TrophyLevel() => 1 + TrophyPoints() / 60;

        void CheckTrophies()
        {
            var fresh = new List<Trophy>();
            for (int pass = 0; pass < 2; pass++)   // zweiter Durchgang fuer Platin
                foreach (var t in Trophies())
                    if (!st.Stats.Trophies.ContainsKey(t.Id) && t.Done())
                    {
                        st.Stats.Trophies[t.Id] = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                        fresh.Add(t);
                    }
            if (fresh.Count == 0) return;
            st.Save();
            var best = fresh.OrderByDescending(t => t.Tier).First();
            string more = fresh.Count > 1 ? $" (+{fresh.Count - 1} weitere)" : "";
            foreach (var t in fresh.Where(x => x != best)) notifications.Insert(0, (DateTime.Now, $"Erfolg ({TierNames[t.Tier]}): {t.Name}"));
            Notify($"Erfolg freigeschaltet ({TierNames[best.Tier]}): {best.Name}{more}", IsActive, "trophy");
            TriggerPulse();
        }

        void ShowNotifications()
        {
            var entries = notifications.Take(9)
                .Select(n => ($"{n.time:HH:mm}   {n.text}", false, (System.Action)(() => { }))).ToList();
            if (entries.Count == 0) entries.Add(("Keine neuen Benachrichtigungen", false, () => { }));
            ShowPopup("Benachrichtigungen", entries, W - G - 760, 170, 0);
        }

        // ================================================================ Profilseite

        Canvas profileView, profBody; TranslateTransform profShift; double profOff;
        StackPanel profTabs, profHead; Rectangle profBar;
        readonly List<(Border box, double y, double h)> profRows = new();
        int profTab, profFocus;
        static readonly string[] ProfTabNames = { "Übersicht", "Erfolge", "Spiele" };
        const double ProfW = 1320, ProfX = (W - ProfW) / 2, ProfY = 390, ProfViewH = H - ProfY - 90;

        /// <summary>Profil: farbiger Kopf ueber die ganze Breite, darunter Reiter und breite Zeilen mit duenner Fortschrittslinie.</summary>
        void BuildProfileView()
        {
            profileView = NewPage(false);
            profBar = new Rectangle { Width = W + 4000, Height = 2260, Fill = U.Fill };
            U.Place(profBar, -2000, -2000);
            profileView.Children.Add(profBar);
            profHead = new StackPanel { Orientation = Orientation.Horizontal };
            U.Place(profHead, ProfX, 66);
            profileView.Children.Add(profHead);
            profTabs = new StackPanel { Orientation = Orientation.Horizontal, Width = ProfW };
            U.Place(profTabs, ProfX, 286);
            profileView.Children.Add(profTabs);
            for (int i = 0; i < ProfTabNames.Length; i++)
            {
                int idx = i;
                var b = new Border { Padding = new Thickness(4, 6, 4, 10), Margin = new Thickness(0, 0, 44, 0), BorderThickness = new Thickness(0, 0, 0, 5), BorderBrush = Brushes.Transparent, Background = Brushes.Transparent, Cursor = Cursors.Hand, Child = U.Text(ProfTabNames[i], 25, FontWeights.SemiBold) };
                b.MouseLeftButtonUp += (_, _) => { profTab = idx; audio.Play("tab"); RenderProfileView(); };
                profTabs.Children.Add(b);
            }
            profShift = new TranslateTransform();
            profBody = new Canvas { RenderTransform = profShift };
            Viewport(profileView, ProfX, ProfY, ProfW, ProfViewH, profBody);
        }

        void RenderProfileView()
        {
            // Kopf
            profHead.Children.Clear();
            profHead.Children.Add(currentProfile != null ? ProfileFace(currentProfile, 140) : IconFace(U.IcUser, 140));
            int pts = TrophyPoints(), lvl = TrophyLevel(), got = Trophies().Count(t => st.Stats.Trophies.ContainsKey(t.Id));
            var name = U.Text(UserName, 46, FontWeights.SemiBold);
            var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            void Fact(string icon, string text)
            {
                var ic = U.Icon(icon, 24, Brushes.White); ic.Margin = new Thickness(0, 0, 10, 0);
                var t = U.Text(text, 22, FontWeights.SemiBold); t.Margin = new Thickness(0, 0, 36, 0);
                line.Children.Add(ic); line.Children.Add(t);
            }
            Fact(U.IcTrophy, $"{pts} Punkte"); Fact(U.IcStar, $"Stufe {lvl}"); Fact(U.IcGamepad, $"{items.Count(i => i.Source != Source.App)} Spiele");
            profHead.Children.Add(new StackPanel { Margin = new Thickness(36, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { name, line } });
            for (int i = 0; i < profTabs.Children.Count; i++)
            {
                var b = (Border)profTabs.Children[i];
                b.BorderBrush = i == profTab ? U.Focus : Brushes.Transparent;
                b.Opacity = i == profTab ? 1 : 0.65;
            }

            profBody.Children.Clear(); profRows.Clear(); profFocus = 0; profOff = 0;
            profShift.BeginAnimation(TranslateTransform.YProperty, null); profShift.Y = 0;
            double y = 0;
            Border Line(UIElement face, string title, string sub, string right, string right2, double part)
            {
                var g = new Grid();
                g.Children.Add(new Border { Width = 84, Height = 84, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(14, 0, 0, 5), Child = face });
                var t1 = U.Text(title, 23, FontWeights.SemiBold); t1.TextTrimming = TextTrimming.CharacterEllipsis;
                var t2 = U.Text(sub, 18, FontWeights.Normal, U.White(0.7)); t2.TextTrimming = TextTrimming.CharacterEllipsis;
                g.Children.Add(new StackPanel { Margin = new Thickness(122, 0, 330, 6), VerticalAlignment = VerticalAlignment.Center, Children = { t1, t2 } });
                var r1 = U.Text(right, 25, FontWeights.SemiBold); r1.HorizontalAlignment = HorizontalAlignment.Right;
                var r2 = U.Text(right2, 17, FontWeights.Normal, U.White(0.7)); r2.HorizontalAlignment = HorizontalAlignment.Right;
                g.Children.Add(new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 28, 6), VerticalAlignment = VerticalAlignment.Center, Children = { r1, r2 } });
                if (part > 0) g.Children.Add(new Rectangle { Height = 5, Width = Math.Max(4, (ProfW - 8) * Math.Min(1, part)), Fill = U.Focus, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom });
                var b = new Border { Width = ProfW, Height = 116, CornerRadius = R4, BorderThickness = new Thickness(4), Background = TileBg, Child = g };
                U.Place(b, 0, y); profBody.Children.Add(b); profRows.Add((b, y, 116)); y += 128;
                return b;
            }
            var games = items.Where(i => i.Source != Source.App).ToList();
            if (profTab == 1)
            {
                foreach (var t in Trophies().OrderByDescending(x => st.Stats.Trophies.ContainsKey(x.Id)).ThenBy(x => x.Tier))
                {
                    bool has = st.Stats.Trophies.TryGetValue(t.Id, out var when);
                    var face = new Border { CornerRadius = R4, Background = has ? U.Fill : U.Hex("#3A3A3A"), Child = U.Icon(has ? U.IcTrophy : U.IcLock, 40, has ? Brushes.White : U.White(0.5)) };
                    var b = Line(face, t.Name, t.Desc, TierNames[t.Tier], has ? DateTimeOffset.FromUnixTimeSeconds(when).LocalDateTime.ToString(Fmt("d. MMM yyyy", "MMM d, yyyy"), De) : "Gesperrt", has ? 1 : 0);
                    if (!has) ((Grid)b.Child).Opacity = 0.7;
                }
            }
            else if (profTab == 2)
            {
                var top = games.Where(i => i.Playtime > 0).OrderByDescending(i => i.Playtime).Take(30).ToList();
                int max = top.Count > 0 ? top[0].Playtime : 1;
                foreach (var it in top)
                {
                    var img = new Border { CornerRadius = R4, Background = U.FallbackBrush(it.Name) };
                    LoadArt(img, it, 200); img.Opacity = 1;
                    Line(img, it.Name, it.LastPlayed > 0 ? $"Zuletzt gespielt {Ago(it.LastPlayed)}" : it.SourceLabel, Playtime(it.Playtime), "gespielt", it.Playtime / (double)max);
                }
                if (top.Count == 0) profBody.Children.Add(U.Text("Noch keine Spielzeit erfasst.", 22, FontWeights.Normal, U.White(0.7)));
            }
            else RenderProfileOverview(games, got);
            UpdateProfileViewFocus();
        }

        /// <summary>Uebersicht: links Kacheln mit Zahlen, rechts die Woche als Balken.</summary>
        void RenderProfileOverview(List<Item> games, int got)
        {
            var week = MinutesLastDays(7);
            int weekSum = week.Values.Sum();
            var bestId = weekSum > 0 ? week.OrderByDescending(kv => kv.Value).First().Key : null;
            var best = items.FirstOrDefault(i => i.Id == bestId);
            var facts = new List<(string icon, string label, string value)>
            {
                (U.IcTrophy, "Erfolge", $"{got} / {Trophies().Count}"), (U.IcHistory, "Gesamtspielzeit", Playtime(games.Sum(i => i.Playtime))),
                (U.IcPlay, "Über Monolith gestartet", st.Stats.Launches.ToString()), (U.IcCamera, "Screenshots", st.Stats.Screenshots.ToString()),
                (U.IcHeart, "Favoriten", items.Count(i => i.Favorite).ToString()), (U.IcCalendar, "Dabei seit", st.Stats.FirstStart > 0 ? DateTimeOffset.FromUnixTimeSeconds(st.Stats.FirstStart).LocalDateTime.ToString(Fmt("d. MMMM yyyy", "MMMM d, yyyy"), De) : "–"),
                (U.IcStar, "Spiel der Woche", best?.Name ?? "–"),
            };
            const double tw = 410, th = 118;
            for (int i = 0; i < facts.Count; i++)
            {
                var b = FlatTile(tw, th, facts[i].icon, facts[i].value, facts[i].label, null);
                b.Cursor = null;
                U.Place(b, i % 2 * (tw + 16), i / 2 * (th + 16));
                profBody.Children.Add(b);
            }
            var bars = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 20) };
            int Day(int d) => MinutesOn(DateTime.Now.AddDays(-d).ToString("yyyy-MM-dd"));
            int peak = Math.Max(1, Enumerable.Range(0, 7).Max(Day));
            for (int d = 6; d >= 0; d--)
            {
                int m = Day(d);
                var bar = new Border { Width = 36, Height = Math.Max(4, 300.0 * m / peak), CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Bottom, Background = m > 0 ? U.Focus : U.Hex("#4A4A4A") };
                var lbl = U.Text(DateTime.Now.AddDays(-d).ToString("ddd", De).TrimEnd('.'), 16, FontWeights.Normal, U.White(d == 0 ? 1 : 0.65));
                lbl.HorizontalAlignment = HorizontalAlignment.Center; lbl.Margin = new Thickness(0, 8, 0, 0);
                bars.Children.Add(new StackPanel { Width = 56, Children = { new Grid { Height = 300, Children = { bar } }, lbl } });
            }
            var title = U.Text("Diese Woche gespielt", 18, FontWeights.Normal, U.White(0.7));
            var sum = U.Text(weekSum > 0 ? Duration(weekSum) : "–", 32, FontWeights.SemiBold);
            var card = new Border
            {
                Width = ProfW - 2 * (tw + 16), Height = 4 * (th + 16) - 16, CornerRadius = R4, Background = TileBg,
                Child = new Grid { Children = { new StackPanel { Margin = new Thickness(28, 22, 28, 0), Children = { title, sum } }, bars } },
            };
            U.Place(card, 2 * (tw + 16), 0);
            profBody.Children.Add(card);
        }

        void UpdateProfileViewFocus()
        {
            bool overlay = ccOpen || popupOpen || dialogOpen;
            for (int i = 0; i < profRows.Count; i++) StyleTile(profRows[i].box, !overlay && i == profFocus);
            if (profRows.Count > 0) ScrollTo(profShift, ref profOff, profRows[profFocus].y, profRows[profFocus].h, ProfViewH);
            UpdateHints();
        }

        void OpenProfileView()
        {
            GoHome();
            if (screen != Screen.Home) return;
            CheckTrophies();
            EnterPage(Screen.ProfileView, profileView);
            RenderProfileView();
        }

        void CloseProfileView()
        {
            if (screen != Screen.ProfileView) return;
            zone = Zone.Row;
            LeavePage(Screen.ProfileView, profileView);
        }

        void ProfileViewInput(Btn b)
        {
            if (b == Btn.B) { CloseProfileView(); return; }
            if (b is Btn.LB or Btn.RB or Btn.Left or Btn.Right)
            {
                int n = Math.Clamp(profTab + (b is Btn.LB or Btn.Left ? -1 : 1), 0, ProfTabNames.Length - 1);
                if (n == profTab) { audio.Play("edge"); return; }
                profTab = n; audio.Play("tab"); RenderProfileView();
            }
            else if (b is Btn.Up or Btn.Down)
            {
                int n = Math.Clamp(profFocus + (b == Btn.Up ? -1 : 1), 0, Math.Max(0, profRows.Count - 1));
                if (n == profFocus) { audio.Play("edge"); return; }
                profFocus = n; audio.Play("move"); UpdateProfileViewFocus();
            }
        }
    }
}
