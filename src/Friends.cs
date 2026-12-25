using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Konsole
{
    /// <summary>
    /// Freundesliste in Monolith: Steam-Freunde mit Status ("spielt …", online, offline) und Profilbild.
    /// Quelle ist die Freunde-Seite der Steam-Community, mit der Steam-Anmeldung aus dem Monolith-Browser dieses Profils.
    /// Ohne Anmeldung geht es bei oeffentlicher Freundesliste des aktiven Steam-Kontos auch so.
    /// Alle paar Minuten wird nachgesehen; beginnt ein Freund ein Spiel, kommt eine Benachrichtigung.
    /// </summary>
    public sealed partial class MainWindow
    {
        public sealed record Friend(string SteamId, string Name, string Avatar, string State, string Game, string Status);

        Canvas friendsView; StackPanel friendsList, friendPane; TranslateTransform friendsShift; TextBlock friendsCount, friendsEmptyTitle, friendsEmptyText;
        StackPanel friendsEmpty; double friendsOff;
        readonly List<(Border box, Friend f, Border avatar)> friendCards = new();
        readonly List<(Border box, System.Action act)> friendActs = new();
        int friendAct = -1;   // -1 = in der Liste, sonst Aktion rechts
        readonly HashSet<Border> avatarsLoaded = new();
        List<Friend> friends = new();
        Dictionary<string, string> friendStates;   // letzter bekannter Status (fuer "spielt jetzt"-Meldungen)
        int friendIdx;
        bool friendsSignedIn, friendsLoading;
        DispatcherTimer friendTimer;
        const double FrH = 84, FrViewH = H - 210;

        // ---------------------------------------------------------------- Daten

        async Task<List<Friend>> LoadFriends()
        {
            if (Demo.On) { friendsSignedIn = true; await Task.Delay(300); return Demo.Friends(); }
            string steamId = null, cookie = null;
            try
            {
                var env = await WebEnv();
                var ctrl = await env.CreateCoreWebView2ControllerAsync(new WindowInteropHelper(this).Handle);
                ctrl.IsVisible = false;
                var cookies = await ctrl.CoreWebView2.CookieManager.GetCookiesAsync("https://steamcommunity.com");
                ctrl.Close();
                var login = cookies.FirstOrDefault(c => c.Name == "steamLoginSecure");
                if (login != null)
                {
                    var id = WebUtility.UrlDecode(login.Value).Split('|')[0];
                    if (id.All(char.IsDigit) && id.Length >= 16) { steamId = id; cookie = string.Join("; ", cookies.Select(c => $"{c.Name}={c.Value}")); }
                }
            }
            catch (Exception e) { Log.Write("Freunde (Anmeldung): " + e.Message); }
            friendsSignedIn = cookie != null;
            if (steamId == null && SteamAccounts.ActiveAccountId() is string acc && ulong.TryParse(acc, out var a))
                steamId = (a + 76561197960265728UL).ToString();   // oeffentliche Freundesliste des aktiven Steam-Kontos
            if (steamId == null) return null;

            try
            {
                var req = new HttpRequestMessage(HttpMethod.Get, $"https://steamcommunity.com/profiles/{steamId}/friends/?l={(L.Code == "en" ? "english" : "german")}");
                if (cookie != null) req.Headers.Add("Cookie", cookie);
                using var res = await StoreHttp.SendAsync(req);
                if (!res.IsSuccessStatusCode) return null;
                return ParseFriends(await res.Content.ReadAsStringAsync());
            }
            catch (Exception e) { Log.Write("Freunde: " + e.Message); return null; }
        }

        static readonly Regex RxSteamId = new("data-steamid=\"(\\d+)\""), RxImg = new("<img src=\"([^\"]+)\""),
            RxContent = new("friend_block_content\">([\\s\\S]*?)</div>"), RxGame = new("friend_game_link\">([^<]+)<"), RxTags = new("<[^>]+>"), RxSpace = new("\\s+");

        static List<Friend> ParseFriends(string html)
        {
            var list = new List<Friend>();
            var seen = new HashSet<string>();
            foreach (var chunk in html.Split("friend_block_v2 persona ").Skip(1))
            {
                try
                {
                    var state = chunk.Split(' ', '"')[0];   // in-game, online, offline
                    var id = RxSteamId.Match(chunk); var content = RxContent.Match(chunk);
                    if (!id.Success || !content.Success || !seen.Add(id.Groups[1].Value)) continue;
                    var parts = content.Groups[1].Value.Split("<br>", 2);
                    var name = WebUtility.HtmlDecode(RxTags.Replace(parts[0], "")).Trim();
                    var small = parts.Length > 1 ? WebUtility.HtmlDecode(RxSpace.Replace(RxTags.Replace(parts[1], " "), " ")).Trim() : "";
                    var g = RxGame.Match(chunk);
                    var game = g.Success ? WebUtility.HtmlDecode(g.Groups[1].Value).Trim() : null;
                    if (state != "in-game") game = null;
                    var img = RxImg.Match(chunk);
                    list.Add(new Friend(id.Groups[1].Value, name.Length > 0 ? name : "?", img.Success ? img.Groups[1].Value : null, state, game,
                        state == "in-game" ? (game != null ? $"Spielt {game}" : "Im Spiel") : small.Length > 0 ? small : state == "online" ? "Online" : "Offline"));
                }
                catch { }
            }
            int Rank(Friend f) => f.State switch { "in-game" => 0, "online" => 1, _ => 2 };
            return list.OrderBy(Rank).ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>Hintergrund: alle 3 Minuten Status abgleichen, "spielt jetzt" melden.</summary>
        void StartFriendWatch()
        {
            if (friendTimer != null) return;
            friendTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(3) };
            friendTimer.Tick += async (_, _) =>
            {
                if (resting || currentProfile == null || friendsLoading) return;
                var l = await LoadFriends();
                if (l != null) ApplyFriends(l, true);
            };
            friendTimer.Start();
        }

        void ApplyFriends(List<Friend> l, bool notify)
        {
            if (notify && friendStates != null)
                foreach (var f in l.Where(f => f.State == "in-game" && f.Game != null))
                    if (!friendStates.TryGetValue(f.SteamId, out var before) || before != "in-game:" + f.Game)
                        NotifyRich($"{f.Name} spielt jetzt {f.Game}", IsActive && RunningItem == null, f.Avatar, "Freunde findest du im Guide", true);
            friendStates = l.ToDictionary(f => f.SteamId, f => f.State + ":" + f.Game);
            friends = l;
            if (screen == Screen.Friends) RenderFriends();
            else if (screen == Screen.Home) RefreshHomeCards();   // "Freunde spielen das" unter dem Spiel
        }

        // ---------------------------------------------------------------- Ansicht

        /// <summary>Links die Freundesliste in der Leiste, rechts gross der gewaehlte Freund mit seinen Aktionen.</summary>
        void BuildFriends()
        {
            friendsView = NewPage(true);
            var head = U.Text("Freunde", 32, FontWeights.SemiBold);
            U.Place(head, 48, 56);
            friendsView.Children.Add(head);
            friendsCount = U.Text("", 19, FontWeights.Normal, U.White(0.7));
            U.Place(friendsCount, 48, 104);
            friendsView.Children.Add(friendsCount);
            friendsShift = new TranslateTransform();
            friendsList = new StackPanel { Width = RailW - 60, RenderTransform = friendsShift };
            Viewport(friendsView, 30, 156, RailW - 60, FrViewH, friendsList);
            friendPane = new StackPanel { Width = 900 };
            U.Place(friendPane, PageX + 60, 200);
            friendsView.Children.Add(friendPane);

            friendsEmptyTitle = U.Text("", 32, FontWeights.SemiBold);
            friendsEmptyTitle.Margin = new Thickness(0, 28, 0, 0);
            friendsEmptyText = U.Text("", 21, FontWeights.Normal, U.White(0.7));
            friendsEmptyText.Margin = new Thickness(0, 10, 0, 0); friendsEmptyText.TextWrapping = TextWrapping.Wrap;
            var ic = U.Icon(U.IcFriends, 96, Brushes.White); ic.HorizontalAlignment = HorizontalAlignment.Left;
            friendsEmpty = new StackPanel { Width = 900, Children = { ic, friendsEmptyTitle, friendsEmptyText } };
            U.Place(friendsEmpty, PageX + 60, 330);
            friendsView.Children.Add(friendsEmpty);
        }

        void OpenFriends()
        {
            GoHome();
            if (screen != Screen.Home) return;
            if (friendsView == null) BuildFriends();
            friendAct = -1;
            EnterPage(Screen.Friends, friendsView);
            RenderFriends();
            RefreshFriends();
        }

        async void RefreshFriends()
        {
            if (friendsLoading) return;
            friendsLoading = true;
            if (friends.Count == 0) RenderFriends();
            var l = await LoadFriends();
            friendsLoading = false;
            if (l != null) ApplyFriends(l, friendStates != null);
            else if (screen == Screen.Friends) RenderFriends();
            StartFriendWatch();
        }

        void CloseFriends() { if (screen == Screen.Friends) LeavePage(Screen.Friends, friendsView); }

        static Color StateColor(string state) => state switch { "in-game" => Color.FromRgb(95, 211, 95), "online" => Color.FromRgb(95, 211, 95), _ => Color.FromRgb(120, 120, 120) };

        /// <summary>Rundes Profilbild; ohne Bild der Anfangsbuchstabe auf einer Farbe.</summary>
        static Border FriendFace(Friend f, double size)
        {
            string[] cols = { "#2F6FE4", "#1F8A84", "#C0453F", "#D9822B", "#3E9C4B", "#7A5AC8" };
            var b = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = f.Avatar == null ? U.Hex(cols[f.Name.Sum(ch => ch) % cols.Length]) : U.Hex("#3A3A3A") };
            if (f.Avatar == null)
            {
                var ini = U.Text(f.Name.Substring(0, 1).ToUpperInvariant(), size * 0.42, FontWeights.Normal);
                ini.HorizontalAlignment = HorizontalAlignment.Center; ini.VerticalAlignment = VerticalAlignment.Center;
                b.Child = ini;
            }
            return b;
        }

        void RenderFriends()
        {
            if (friendsView == null) return;
            friendsList.Children.Clear(); friendCards.Clear(); avatarsLoaded.Clear();
            int playing = friends.Count(f => f.State == "in-game"), online = friends.Count(f => f.State != "offline");
            friendsCount.Text = friends.Count == 0 ? "" : $"{online} online · {playing} im Spiel";
            friendsEmpty.Visibility = friends.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (friends.Count == 0)
            {
                if (friendsLoading) { friendsEmptyTitle.Text = "Freunde werden geladen …"; friendsEmptyText.Text = ""; }
                else if (!friendsSignedIn) { friendsEmptyTitle.Text = "Bei Steam anmelden"; friendsEmptyText.Text = "Drücke A und melde dich einmal bei Steam an. Danach erscheinen deine Freunde hier."; }
                else { friendsEmptyTitle.Text = "Noch keine Freunde"; friendsEmptyText.Text = "Füge Freunde in Steam hinzu, dann erscheinen sie hier."; }
            }
            for (int i = 0; i < friends.Count; i++)
            {
                var f = friends[i];
                var face = FriendFace(f, 54);
                var dot = new Ellipse { Width = 17, Height = 17, Stroke = RailBg, StrokeThickness = 3, Fill = new SolidColorBrush(StateColor(f.State)), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
                var name = U.Text(f.Name, 21, FontWeights.SemiBold, f.State == "offline" ? U.White(0.65) : Brushes.White); name.TextTrimming = TextTrimming.CharacterEllipsis;
                var status = U.Text(f.Status, 17, FontWeights.Normal, U.White(0.65)); status.TextTrimming = TextTrimming.CharacterEllipsis;
                var g = new Grid
                {
                    Children =
                    {
                        new Grid { Width = 54, Height = 54, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(12, 0, 0, 0), Children = { face, dot } },
                        new StackPanel { Margin = new Thickness(84, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center, Children = { name, status } },
                    },
                };
                var box = new Border { Height = FrH - 4, Margin = new Thickness(0, 0, 0, 4), CornerRadius = R4, BorderThickness = new Thickness(4), Background = Brushes.Transparent, Child = g, Cursor = Cursors.Hand };
                int idx = i;
                box.MouseLeftButtonUp += (_, _) => { friendIdx = idx; friendAct = -1; audio.Play("move"); ShowFriend(); UpdateFriendsFocus(); };
                friendsList.Children.Add(box);
                friendCards.Add((box, f, face));
            }
            friendIdx = Math.Clamp(friendIdx, 0, Math.Max(0, friendCards.Count - 1));
            ShowFriend();
            UpdateFriendsFocus();
        }

        /// <summary>Rechte Seite: gewaehlter Freund und was man mit ihm machen kann.</summary>
        void ShowFriend()
        {
            friendPane.Children.Clear(); friendActs.Clear();
            if (friendIdx >= friendCards.Count) return;
            var f = friendCards[friendIdx].f;
            var face = FriendFace(f, 170);
            if (f.Avatar != null) LoadStoreImage(face, f.Avatar, 340);
            var dot = new Ellipse { Width = 14, Height = 14, Fill = new SolidColorBrush(StateColor(f.State)), Margin = new Thickness(0, 4, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            var name = U.Text(f.Name, 46, FontWeights.SemiBold); name.TextTrimming = TextTrimming.CharacterEllipsis; name.MaxWidth = 680;
            friendPane.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 50),
                Children =
                {
                    face,
                    new StackPanel { Margin = new Thickness(40, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { name, new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0), Children = { dot, U.Text(f.Status, 23, FontWeights.Normal, U.White(0.85)) } } } },
                },
            });
            void Add(string icon, string label, string sub, System.Action act)
            {
                int idx = friendActs.Count;
                var b = FlatTile(640, 96, icon, label, sub, () => { friendAct = idx; UpdateFriendsFocus(); act(); });
                b.HorizontalAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(0, 0, 0, 12);
                friendActs.Add((b, act)); friendPane.Children.Add(b);
            }
            var mine = f.Game == null ? null : items.FirstOrDefault(i => string.Equals(i.Name, f.Game, StringComparison.OrdinalIgnoreCase));
            if (mine != null) Add(U.IcPlay, $"„{mine.Name}“ starten", null, () => { CloseFriends(); Launch(mine); });
            Add(U.IcList, "Nachricht schreiben", "Steam-Chat", () => OpenUri($"steam://friends/message/{f.SteamId}"));
            Add(U.IcUser, "Profil ansehen", null, () => { CloseFriends(); OpenBrowser($"https://steamcommunity.com/profiles/{f.SteamId}", f.Name, false); });
        }

        void UpdateFriendsFocus()
        {
            if (friendsView == null) return;
            bool overlay = ccOpen || dialogOpen || popupOpen;
            for (int i = 0; i < friendCards.Count; i++)
            {
                bool sel = i == friendIdx, f = sel && friendAct < 0 && !overlay;
                friendCards[i].box.BorderBrush = f ? U.Focus : Brushes.Transparent;
                friendCards[i].box.Background = sel ? U.Hex("#333333") : Brushes.Transparent;
            }
            for (int i = 0; i < friendActs.Count; i++) StyleTile(friendActs[i].box, !overlay && i == friendAct);
            if (friendCards.Count > 0) ScrollTo(friendsShift, ref friendsOff, friendIdx * FrH, FrH, FrViewH);
            // Profilbilder nur fuer sichtbare und naechste Zeilen laden (lange Listen bleiben fluessig)
            int first = Math.Max(0, (int)(-friendsOff / FrH));
            for (int i = first; i < Math.Min(friendCards.Count, first + 18); i++)
            {
                var c = friendCards[i];
                if (c.f.Avatar != null && avatarsLoaded.Add(c.avatar)) LoadStoreImage(c.avatar, c.f.Avatar, 152);
            }
            UpdateHints();
        }

        void FriendsInput(Btn b)
        {
            int n = friendCards.Count;
            if (b == Btn.B) { if (friendAct >= 0) { friendAct = -1; audio.Play("back"); UpdateFriendsFocus(); } else CloseFriends(); return; }
            if (b == Btn.X) { audio.Play("select"); RefreshFriends(); return; }
            if (n == 0)
            {
                if (b == Btn.A && !friendsSignedIn && !friendsLoading) { audio.Play("select"); CloseFriends(); OpenBrowser("https://steamcommunity.com/login/home/?goto=%2Fmy%2Ffriends", "Freunde", false); }
                else audio.Play("edge");
                return;
            }
            bool list = friendAct < 0;
            if (b is Btn.Up or Btn.Down)
            {
                int d = b == Btn.Up ? -1 : 1;
                int cur = list ? friendIdx : friendAct, next = Math.Clamp(cur + d, 0, (list ? n : friendActs.Count) - 1);
                if (next == cur) { audio.Play("edge"); return; }
                audio.Play("move");
                if (list) { friendIdx = next; ShowFriend(); } else friendAct = next;
                UpdateFriendsFocus();
            }
            else if (list && (b is Btn.Right or Btn.A)) { friendAct = 0; audio.Play(b == Btn.A ? "select" : "move"); UpdateFriendsFocus(); }
            else if (b == Btn.A) { audio.Play("select"); friendActs[friendAct].act(); }
            else if (b == Btn.Left && !list) { friendAct = -1; audio.Play("move"); UpdateFriendsFocus(); }
            else if (b is Btn.Left or Btn.Right) audio.Play("edge");
        }
    }
}
