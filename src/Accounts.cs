using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace Konsole
{
    /// <summary>
    /// Anmelden, Abmelden und Texteingabe (Name, Passwort) fuer das Profilsystem.
    /// Jedes Profil hat eigene Einstellungen, Favoriten, Verlauf, Trophaeen und Statistiken.
    /// </summary>
    public sealed partial class MainWindow
    {
        // ================================================================ Anmelden / Abmelden

        void Login(ProfileInfo p)
        {
            EndSession();   // Spielzeit gehoert dem bisherigen Profil
            currentProfile = p;
            st = p == null ? AppState.Guest() : AppState.Load(p.StatePath);
            st.Settings ??= new Settings();
            st.LastSessionMin ??= new(); st.Days ??= new(); st.Collections ??= new();
            if (Demo.On) Demo.FillState(st);
            PruneDays();
            limitWarned = limitHit = false;
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (p != null)
            {
                S.Avatar = p.Avatar;
                p.LastUsed = now;
                profiles.Save();
                if (st.Stats.FirstStart == 0) st.Stats.FirstStart = now;
                st.Save();
            }
            else S.Avatar = "grey";

            // alles Persoenliche dieses Profils anwenden
            notifications.Clear();
            EnsureLibrary();
            Library.PreferredSteamAccount = p?.SteamAccountId;   // Spielzeiten aus dem verknuepften Steam-Konto
            items = Library.Scan(cfg, st);
            U.Speed = S.ReduceMotion ? 0.05 : 1;
            ApplyAudioSettings();
            ApplySizeSettings();
            LayoutHome();
            RefreshAvatars();
            TickClock();
            Sel = 0; filter = "all"; sortRecent = false;
            Log.Write(p == null ? "Angemeldet als Gast" : $"Angemeldet: {p.Name}");
            EnterHome();
            launchGuardUntil = clock.Elapsed.TotalSeconds + 0.8;
            if (p == null) Delay(1600, () => ShowToast("Als Gast angemeldet. Änderungen werden nicht gespeichert."));
            else if (p.SteamAccountId != null) Delay(1200, () => SwitchSteamTo(p.SteamAccountId, false));
        }

        /// <summary>Steam auf das verknuepfte Konto umstellen (nur wenn noch ein anderes angemeldet ist).</summary>
        async void SwitchSteamTo(string accountId, bool force)
        {
            var acc = SteamAccounts.List().FirstOrDefault(a => a.AccountId == accountId);
            if (acc == null) { if (force) ShowToast("Dieses Steam-Konto ist auf dem PC nicht mehr gespeichert."); return; }
            if (SteamAccounts.ActiveAccountId() == acc.AccountId) { if (force) ShowToast($"Steam ist schon mit {acc.Label} angemeldet."); return; }
            ShowToast($"Steam wird auf {acc.Label} umgestellt …");
            var msg = await SteamAccounts.SwitchTo(acc);
            if (msg != null) ShowToast(msg);
        }

        /// <summary>Zurueck zur Benutzerauswahl, alles des aktuellen Profils wird vorher gespeichert.</summary>
        void Logout()
        {
            if (screen is Screen.Intro or Screen.PressAny or Screen.Profile) return;
            ResetBrowserForLogout();
            st.Save();
            if (popupOpen) ClosePopup(false);
            if (ccOpen) CloseCc();
            if (dialogOpen) CloseDialog();
            GoHome();
            audio.Play("close");
            U.To(home, OpacityProperty, 0, 400, U.Soft, 0, null, () => { if (screen == Screen.Profile) home.Visibility = Visibility.Collapsed; });
            U.To(topRight, OpacityProperty, 0, 300, U.Soft, 0, null, () => { if (screen == Screen.Profile) topRight.Visibility = Visibility.Collapsed; });
            homeShift.BeginAnimation(TranslateTransform.YProperty, null); homeShift.Y = 0;
            zone = Zone.Row;
            bootWaves = true;
            ApplyTheme();
            BlurBg(0, 500);
            Log.Write("Abgemeldet");
            ShowProfile(true);
        }

        // ================================================================ Texteingabe

        Grid entryLayer; Border entryBox; TextBlock entryTitle, entryField, entryError; TranslateTransform entryShake;
        readonly List<List<(Border b, TextBlock t, string key)>> entryRows = new();
        int entryRow, entryCol; bool entryOpen, entryMasked, entryShift;
        string entryText = "";
        Func<string, bool> entryDone;
        System.Action entryCancel;

        static readonly string[][] EntryLayout =
        {
            new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0" },
            new[] { "q", "w", "e", "r", "t", "z", "u", "i", "o", "p" },
            new[] { "a", "s", "d", "f", "g", "h", "j", "k", "l", "ö" },
            new[] { "y", "x", "c", "v", "b", "n", "m", "ä", "ü", "ß" },
            new[] { "⇧ Groß", "␣ Leerzeichen", "⌫ Löschen", "Fertig" },
        };

        void BuildEntry()
        {
            entryLayer = new Grid { Visibility = Visibility.Collapsed, Background = U.Black(0.55) };
            var panel = new StackPanel();
            entryTitle = U.Text("", 28, FontWeights.SemiBold);
            entryTitle.HorizontalAlignment = HorizontalAlignment.Left; entryTitle.Margin = new Thickness(0, 0, 0, 20);
            panel.Children.Add(entryTitle);
            entryField = U.Text("", 32, FontWeights.Normal);
            entryField.VerticalAlignment = VerticalAlignment.Center;
            panel.Children.Add(new Border
            {
                Height = 70, CornerRadius = R4, Background = U.White(0.1), Padding = new Thickness(32, 0, 32, 0),
                Child = entryField, Margin = new Thickness(0, 0, 0, 8),
            });
            entryError = U.Text("", 20, FontWeights.SemiBold, U.Hex("#FF7676"));
            entryError.HorizontalAlignment = HorizontalAlignment.Center; entryError.Margin = new Thickness(0, 6, 0, 14); entryError.MinHeight = 28;
            panel.Children.Add(entryError);
            foreach (var row in EntryLayout)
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
                    int r = entryRows.Count, c = list.Count;
                    b.MouseLeftButtonUp += (_, _) => { entryRow = r; entryCol = c; EntryPress(); };
                    list.Add((b, t, k));
                    sp.Children.Add(b);
                }
                entryRows.Add(list);
                panel.Children.Add(sp);
            }
            var hint = U.Text("A Taste   ·   X Löschen   ·   Y Leerzeichen   ·   Start Fertig   ·   B Abbrechen", 18, FontWeights.Normal, U.White(0.5));
            hint.HorizontalAlignment = HorizontalAlignment.Center; hint.Margin = new Thickness(0, 18, 0, 0);
            panel.Children.Add(hint);
            entryShake = new TranslateTransform();
            entryBox = new Border
            {
                Width = 900, Padding = new Thickness(34, 30, 34, 26), CornerRadius = R4, Background = CardBg,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 60),
                Effect = new DropShadowEffect { BlurRadius = 70, ShadowDepth = 16, Opacity = 0.6 }, Child = panel, RenderTransform = entryShake,
            };
            entryLayer.Children.Add(entryBox);
            stage.Children.Add(entryLayer);
            PreviewTextInput += (_, e) =>
            {
                // echte Tastatur: getippte Zeichen direkt uebernehmen
                if (!entryOpen) return;
                foreach (var ch in e.Text) if (!char.IsControl(ch) && entryText.Length < 32) entryText += ch;
                e.Handled = true;
                entryError.Text = "";
                UpdateEntry();
            };
        }

        /// <summary>
        /// Zeigt die Texteingabe. done bekommt den Text und gibt true zurueck, wenn die Eingabe geschlossen werden soll
        /// (false = bleibt offen, z. B. bei falschem Passwort).
        /// </summary>
        void OpenEntry(string title, string initial, bool masked, Func<string, bool> done, System.Action cancel = null)
        {
            if (entryLayer == null) BuildEntry();
            entryTitle.Text = title; entryText = initial ?? ""; entryMasked = masked; entryShift = !masked && entryText.Length == 0;
            entryDone = done; entryCancel = cancel;
            entryError.Text = "";
            entryRow = 2; entryCol = 0;
            entryOpen = true;
            FocusSink();
            entryLayer.Visibility = Visibility.Visible;
            U.To(entryLayer, OpacityProperty, 1, 220, U.Soft, 0, 0);
            audio.Play("open");
            UpdateEntry();
        }

        void CloseEntry(bool cancelled)
        {
            if (!entryOpen) return;
            entryOpen = false;
            audio.Play(cancelled ? "back" : "select");
            U.To(entryLayer, OpacityProperty, 0, 200, U.Soft, 0, null, () => { if (!entryOpen) entryLayer.Visibility = Visibility.Collapsed; });
            if (cancelled) entryCancel?.Invoke();
            RefreshFocus();
        }

        void EntryFinish()
        {
            if (entryDone == null || entryDone(entryText)) CloseEntry(false);
        }

        /// <summary>Falsche Eingabe: Fehlermeldung und kurzes Wackeln.</summary>
        void EntryReject(string message)
        {
            entryError.Text = message;
            audio.Play("edge");
            Rumble(0.3, 0.08);
            var a = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(420) };
            foreach (var (x, ms) in new[] { (-22.0, 60), (18.0, 130), (-12.0, 200), (8.0, 270), (-4.0, 340), (0.0, 420) })
                a.KeyFrames.Add(new LinearDoubleKeyFrame(x, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms))));
            entryShake.BeginAnimation(TranslateTransform.XProperty, a);
        }

        void UpdateEntry()
        {
            bool empty = entryText.Length == 0;
            entryField.Text = empty ? (entryMasked ? "Passwort" : "Name") : (entryMasked ? new string('●', entryText.Length) : entryText) + "▏";
            entryField.Foreground = empty ? U.White(0.4) : Brushes.White;
            for (int r = 0; r < entryRows.Count; r++)
                for (int c = 0; c < entryRows[r].Count; c++)
                {
                    bool f = r == entryRow && c == entryCol;
                    var (b, t, key) = entryRows[r][c];
                    if (key.Length == 1) t.Text = entryShift ? key.ToUpperInvariant() : key;
                    bool on = key.StartsWith("⇧") && entryShift;
                    ((SolidColorBrush)b.Background).Color = f ? U.Fill.Color : on ? Color.FromArgb(70, 255, 255, 255) : Color.FromArgb(26, 255, 255, 255);
                    t.Foreground = Brushes.White;
                }
            UpdateHints();
        }

        void EntryPress()
        {
            var key = entryRows[entryRow][entryCol].key;
            audio.Play("move");
            entryError.Text = "";
            if (key.StartsWith("⇧")) entryShift = !entryShift;
            else if (key.StartsWith("␣")) { if (entryText.Length < 32) entryText += " "; }
            else if (key.StartsWith("⌫")) { if (entryText.Length > 0) entryText = entryText[..^1]; }
            else if (key == "Fertig") { EntryFinish(); return; }
            else if (entryText.Length < 32)
            {
                entryText += entryShift ? key.ToUpperInvariant() : key;
                if (!entryMasked) entryShift = false;   // nur den ersten Buchstaben gross
            }
            UpdateEntry();
        }

        void EntryInput(Btn b)
        {
            switch (b)
            {
                case Btn.B: CloseEntry(true); return;
                case Btn.Start: EntryFinish(); return;
                case Btn.A: EntryPress(); return;
                case Btn.X: if (entryText.Length > 0) entryText = entryText[..^1]; audio.Play("back"); entryError.Text = ""; UpdateEntry(); return;
                case Btn.Y: if (entryText.Length < 32) entryText += " "; audio.Play("move"); UpdateEntry(); return;
                case Btn.Left: case Btn.Right:
                    int n = entryCol + (b == Btn.Left ? -1 : 1);
                    if (n < 0 || n >= entryRows[entryRow].Count) { audio.Play("edge"); return; }
                    entryCol = n; audio.Play("move"); UpdateEntry(); return;
                case Btn.Up: case Btn.Down:
                    int r = entryRow + (b == Btn.Up ? -1 : 1);
                    if (r < 0 || r >= entryRows.Count) { audio.Play("edge"); return; }
                    double frac = (entryCol + 0.5) / entryRows[entryRow].Count;
                    entryRow = r; entryCol = Math.Clamp((int)(frac * entryRows[r].Count), 0, Math.Max(0, entryRows[r].Count - 1));
                    audio.Play("move"); UpdateEntry(); return;
            }
        }

        /// <summary>Tastatur waehrend der Texteingabe. true = Taste wurde verarbeitet.</summary>
        bool EntryKey(Key key)
        {
            switch (key)
            {
                case Key.Back: if (entryText.Length > 0) entryText = entryText[..^1]; entryError.Text = ""; UpdateEntry(); return true;
                case Key.Space: if (entryText.Length < 32) entryText += " "; entryError.Text = ""; UpdateEntry(); return true;   // kommt sonst nicht als Text an
                case Key.Enter: EntryFinish(); return true;
                case Key.Escape: CloseEntry(true); return true;
                case Key.Up: EntryInput(Btn.Up); return true;
                case Key.Down: EntryInput(Btn.Down); return true;
                case Key.Left: EntryInput(Btn.Left); return true;
                case Key.Right: EntryInput(Btn.Right); return true;
                default: return false;   // Buchstaben kommen ueber PreviewTextInput
            }
        }

        // ================================================================ Profil-Aktionen

        /// <summary>Neues Profil anlegen. firstSetup = Ersteinrichtung: danach direkt anmelden.</summary>
        void CreateProfileFlow() => CreateProfileFlow(false);

        void CreateProfileFlow(bool firstSetup)
        {
            OpenEntry("Name für das neue Profil", "", false, name =>
            {
                name = name.Trim();
                if (name.Length == 0) { EntryReject("Bitte gib einen Namen ein."); return false; }
                var p = profiles.Create(name);
                if (firstSetup)
                {
                    // ist genau ein Steam-Konto auf dem PC, gehoert es sicher zu diesem ersten Profil
                    var acc = SteamAccounts.List();
                    if (acc.Count == 1) { p.SteamAccountId = acc[0].AccountId; profiles.Save(); }
                    setupStep = 0;
                }
                Delay(250, () =>
                {
                    RebuildProfileTiles(p);
                    System.Action done = firstSetup ? () => Login(p) : null;
                    Confirm("Passcode festlegen?", $"Mit einem Passcode aus vier Controller-Tasten kann nur {p.Name} dieses Profil öffnen. Das geht auch später in den Einstellungen.",
                        "Passcode festlegen", () => SetPasscodeFlow(p, done), "Ohne Passcode", done);
                });
                return true;
            });
        }

    }
}
