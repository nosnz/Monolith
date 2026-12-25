using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace Konsole
{
    /// <summary>
    /// Passcode wie auf der Konsole: vier Tasten am Controller (Steuerkreuz, A/B/X/Y, LB/RB, LT/RT).
    /// Nach der vierten Taste wird sofort geprueft. Gespeichert wird nur der Hash der Tastenfolge.
    /// </summary>
    public partial class MainWindow
    {
        const int PassLen = 4;
        Grid passLayer; TextBlock passTitle, passSub, passError; TranslateTransform passShake;
        readonly List<(Border box, Ellipse dot, ScaleTransform scale)> passSlots = new();
        readonly List<string> passInput = new();
        bool passOpen, passBusy;
        Func<string, bool> passDone; System.Action passCancel;

        static readonly HashSet<Btn> PassButtons = new()
        {
            Btn.Up, Btn.Down, Btn.Left, Btn.Right, Btn.A, Btn.B, Btn.X, Btn.Y, Btn.LB, Btn.RB, Btn.LT, Btn.RT,
        };

        void BuildPasscode()
        {
            passLayer = new Grid { Visibility = Visibility.Collapsed, Background = U.Black(0.6) };
            var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };

            passTitle = U.Text("", 34, FontWeights.Normal);
            passTitle.HorizontalAlignment = HorizontalAlignment.Center;
            passSub = U.Text("", 20, FontWeights.Normal, U.White(0.6));
            passSub.HorizontalAlignment = HorizontalAlignment.Center; passSub.Margin = new Thickness(0, 10, 0, 40);
            panel.Children.Add(passTitle); panel.Children.Add(passSub);

            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            passShake = new TranslateTransform();
            row.RenderTransform = passShake;
            for (int i = 0; i < PassLen; i++)
            {
                var dot = new Ellipse { Width = 26, Height = 26, Fill = Brushes.White, Opacity = 0, RenderTransformOrigin = new Point(0.5, 0.5) };
                var sc = new ScaleTransform(0.3, 0.3);
                dot.RenderTransform = sc;
                var box = new Border
                {
                    Width = 96, Height = 96, Margin = new Thickness(14, 0, 14, 0), CornerRadius = R4,
                    BorderThickness = new Thickness(2.5), BorderBrush = U.White(0.25), Background = U.White(0.06),
                    Child = dot,
                };
                passSlots.Add((box, dot, sc));
                row.Children.Add(box);
            }
            panel.Children.Add(row);

            passError = U.Text("", 21, FontWeights.SemiBold, U.Hex("#FF7676"));
            passError.HorizontalAlignment = HorizontalAlignment.Center; passError.Margin = new Thickness(0, 26, 0, 0); passError.MinHeight = 30;
            panel.Children.Add(passError);

            // erlaubte Tasten als Controller-Symbole
            var keys = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 26, 0, 0) };
            void K(string label, Color c) { var g = Glyph(label, c); g.Margin = new Thickness(5, 0, 5, 0); keys.Children.Add(g); }
            var grey = Color.FromArgb(200, 255, 255, 255);
            K("▲", grey); K("▼", grey); K("◀", grey); K("▶", grey);
            K("A", Color.FromRgb(0x6F, 0xD0, 0x7A)); K("B", Color.FromRgb(0xFF, 0x76, 0x76));
            K("X", Color.FromRgb(0x5A, 0xA8, 0xFF)); K("Y", Color.FromRgb(0xFF, 0xD3, 0x4D));
            K("LB", grey); K("RB", grey); K("LT", grey); K("RT", grey);
            panel.Children.Add(keys);
            var info = U.Text("Diese Tasten zählen für den Passcode", 17, FontWeights.Normal, U.White(0.45));
            info.HorizontalAlignment = HorizontalAlignment.Center; info.Margin = new Thickness(0, 12, 0, 0);
            panel.Children.Add(info);

            var box2 = new Border
            {
                Width = 820, Padding = new Thickness(40, 44, 40, 40), CornerRadius = R4,
                Background = CardBg,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Effect = new DropShadowEffect { BlurRadius = 70, ShadowDepth = 16, Opacity = 0.6 }, Child = panel,
            };
            passLayer.Children.Add(box2);
            stage.Children.Add(passLayer);
        }

        /// <summary>
        /// Passcode abfragen. done bekommt die Tastenfolge (z. B. "Up-X-LT-RB") und gibt true zurueck, wenn das
        /// Fenster zugehen soll; bei false wird die Eingabe geleert und es geht von vorne los.
        /// </summary>
        void OpenPasscode(string title, string sub, Func<string, bool> done, System.Action cancel = null)
        {
            if (passLayer == null) BuildPasscode();
            passTitle.Text = title; passSub.Text = sub;
            passDone = done; passCancel = cancel;
            passError.Text = "";
            passInput.Clear(); passBusy = false;
            UpdatePasscode();
            if (!passOpen)
            {
                passOpen = true;
                FocusSink();
                passLayer.Visibility = Visibility.Visible;
                U.To(passLayer, OpacityProperty, 1, 220, U.Soft, 0, 0);
                audio.Play("open");
            }
            UpdateHints();
        }

        void ClosePasscode(bool cancelled)
        {
            if (!passOpen) return;
            passOpen = false;
            audio.Play(cancelled ? "back" : "select");
            U.To(passLayer, OpacityProperty, 0, 200, U.Soft, 0, null, () => { if (!passOpen) passLayer.Visibility = Visibility.Collapsed; });
            if (cancelled) passCancel?.Invoke();
            RefreshFocus();
        }

        void UpdatePasscode()
        {
            for (int i = 0; i < passSlots.Count; i++)
            {
                var (box, dot, sc) = passSlots[i];
                bool filled = i < passInput.Count, current = i == passInput.Count;
                box.BorderBrush = current ? Brushes.White : U.White(filled ? 0.5 : 0.25);
                U.To(dot, OpacityProperty, filled ? 1 : 0, 160, U.Soft);
                U.To(sc, ScaleTransform.ScaleXProperty, filled ? 1 : 0.3, 220, U.Out);
                U.To(sc, ScaleTransform.ScaleYProperty, filled ? 1 : 0.3, 220, U.Out);
            }
        }

        void PasscodeInput(Btn b)
        {
            if (passBusy) return;
            if (b == Btn.Start) { ClosePasscode(true); return; }   // ☰ bricht ab, alle anderen Tasten gehoeren zum Code
            if (!PassButtons.Contains(b)) return;
            passInput.Add(b.ToString());
            passError.Text = "";
            audio.Play("move");
            UpdatePasscode();
            if (passInput.Count < PassLen) return;
            // vierte Taste: kurz stehen lassen, dann pruefen
            passBusy = true;
            var code = string.Join("-", passInput);
            Delay(180, () =>
            {
                if (!passOpen) return;
                passBusy = false;
                if (passDone == null || passDone(code)) { ClosePasscode(false); return; }
                passInput.Clear();
                UpdatePasscode();
            });
        }

        /// <summary>Falscher Passcode: Meldung, Wackeln, leises Antippen.</summary>
        void PasscodeReject(string message)
        {
            passError.Text = message;
            audio.Play("edge");
            Rumble(0.3, 0.08);
            var a = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(420) };
            foreach (var (x, ms) in new[] { (-22.0, 60), (18.0, 130), (-12.0, 200), (8.0, 270), (-4.0, 340), (0.0, 420) })
                a.KeyFrames.Add(new LinearDoubleKeyFrame(x, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms))));
            passShake.BeginAnimation(TranslateTransform.XProperty, a);
        }

        /// <summary>Tastatur als Ersatz: Pfeile, A/B/X/Y, Q/E = LB/RB, 1/3 = LT/RT, Esc bricht ab.</summary>
        bool PasscodeKey(Key key)
        {
            Btn? b = key switch
            {
                Key.Up => Btn.Up, Key.Down => Btn.Down, Key.Left => Btn.Left, Key.Right => Btn.Right,
                Key.A => Btn.A, Key.B => Btn.B, Key.X => Btn.X, Key.Y => Btn.Y,
                Key.Q => Btn.LB, Key.E => Btn.RB, Key.D1 => Btn.LT, Key.D3 => Btn.RT,
                Key.Escape => Btn.Start,
                _ => null,
            };
            if (b == null) return false;
            PasscodeInput(b.Value);
            return true;
        }

        // ---------------------------------------------------------------- Ablaeufe

        void SetPasscodeFlow(ProfileInfo p, System.Action after)
        {
            OpenPasscode($"Passcode für {p.Name}", "Drücke vier Tasten nacheinander.", first =>
            {
                Delay(10, () => OpenPasscode("Passcode bestätigen", "Drücke dieselben vier Tasten noch einmal.", second =>
                {
                    if (second != first)
                    {
                        Delay(10, () => { SetPasscodeFlow(p, after); passError.Text = "Die Passcodes stimmen nicht überein. Noch einmal."; audio.Play("edge"); Rumble(0.3, 0.08); });
                        return false;
                    }
                    profiles.SetPassword(p, second);
                    p.PassKind = "code"; profiles.Save();
                    Delay(250, () => { ShowToast("Passcode gespeichert"); after?.Invoke(); if (screen == Screen.Profile) RebuildProfileTiles(p); });
                    return true;
                }));
                return false;   // Fenster bleibt fuer die Bestaetigung offen
            });
        }

        // Schutz gegen Durchprobieren: nach 5 Fehlversuchen eine Wartezeit, die bei jeder weiteren Sperre waechst
        int passFails, passLocks;
        DateTime passLockedUntil;

        /// <summary>true = gesperrt (Meldung wurde gezeigt). Vor jeder Passcode-Pruefung aufrufen.</summary>
        bool PassLocked(Action<string> reject)
        {
            var left = passLockedUntil - DateTime.Now;
            if (left <= TimeSpan.Zero) return false;
            reject($"Zu viele Versuche. Bitte {Math.Ceiling(left.TotalSeconds):0} Sekunden warten.");
            return true;
        }

        /// <summary>Ergebnis einer Pruefung merken; gibt ok zurueck.</summary>
        bool PassResult(bool ok)
        {
            if (ok) { passFails = 0; passLocks = 0; return true; }
            if (++passFails >= 5)
            {
                passFails = 0;
                passLockedUntil = DateTime.Now.AddSeconds(30 * Math.Min(8, 1 << passLocks++));
            }
            return false;
        }

        void LoginWithPassword(ProfileInfo p)
        {
            if (!p.HasPassword) { Login(p); return; }
            if (p.PassKind == "code")
            {
                OpenPasscode($"Passcode für {p.Name}", "Gib deinen Passcode ein.", code =>
                {
                    if (PassLocked(PasscodeReject)) return false;
                    if (!PassResult(ProfileStore.CheckPassword(p, code))) { PasscodeReject("Falscher Passcode"); return false; }
                    Delay(200, () => Login(p));
                    return true;
                });
                return;
            }
            // aelteres Profil mit Textpasswort
            OpenEntry($"Passwort für {p.Name}", "", true, pw =>
            {
                if (PassLocked(EntryReject)) return false;
                if (!PassResult(ProfileStore.CheckPassword(p, pw))) { EntryReject("Falsches Passwort"); return false; }
                Delay(200, () => Login(p));
                return true;
            });
        }
    }
}
