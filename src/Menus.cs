using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace Konsole
{
    /// <summary>
    /// Auswahlmenue (Popup), das Guide, Startseite und Einstellungen nutzen, dazu Ein/Aus- und Tonmenue.
    /// </summary>
    public sealed partial class MainWindow
    {
        Item LastGame() => items.Where(i => i.Source != Source.App).OrderByDescending(i => i.LastPlayed).FirstOrDefault(i => i.LastPlayed > 0)
                           ?? items.FirstOrDefault(i => i.Source != Source.App);

        void GoHome()
        {
            if (oskOpen) CloseOsk();
            if (screen == Screen.Library) CloseLibrary();
            else if (screen == Screen.Settings) CloseSettings();
            else if (screen == Screen.Gallery) CloseGallery();
            else if (screen == Screen.Friends) CloseFriends();
            else if (screen == Screen.ProfileView) CloseProfileView();
            else if (screen == Screen.Store) CloseStore();
        }

        UIElement CurrentView => screen switch
        {
            Screen.Library => library,
            Screen.Settings => settingsView,
            Screen.Gallery => galleryView,
            Screen.Friends => friendsView,
            Screen.ProfileView => profileView,
            Screen.Store => storeView,
            _ => home,
        };

        void ShowPowerMenu()
        {
            ShowBand("Was möchtest du tun?", new List<(string, string, System.Action)>
            {
                (U.IcMoon, "Ruhemodus", EnterRest),
                (U.IcBolt, "Energie sparen", () => Delay(700, () => SetSuspendState(false, false, false))),
                (U.IcPower, "PC ausschalten", () => Confirm("PC ausschalten", "Den PC jetzt herunterfahren? Nicht gespeicherte Arbeit geht verloren.", "Ausschalten", () => Run("shutdown", "/s /t 0"))),
                (U.IcRestart, "PC neu starten", () => Confirm("Neu starten", "Den PC jetzt neu starten? Nicht gespeicherte Arbeit geht verloren.", "Neu starten", () => Run("shutdown", "/r /t 0"))),
                (U.IcLock, "Bildschirm sperren", () => { CloseCc(); LockWorkStation(); }),
                (U.IcUser, "Benutzer wechseln", Logout),
                (U.IcExit, "Monolith beenden", () => Confirm("Monolith beenden", "Monolith schließen und zum Windows-Desktop wechseln?", "Beenden", Close)),
            });
        }

        // ================================================================ Auswahlmenue (Popup)

        Grid popupLayer; Border popupBox, bandBox; TextBlock bandTitle; StackPanel bandRow; bool bandMode; StackPanel popupList; TextBlock popupTitle;
        readonly List<(Border b, TextBlock t, Path check, System.Action act)> popupRows = new();
        int popupIdx; bool popupOpen;
        System.Action<int> popupSlide;   // erste Zeile ist ein Regler (Links/Rechts), z. B. Lautstaerke

        /// <summary>Ton: Windows-Lautstaerke (Regler), Stumm, Ausgabegeraet und Menuetoene.</summary>
        void ShowAudioMenu(int focus = 0)
        {
            string VolText() { int v = SystemAudio.GetVolume(); return v < 0 ? "Lautstärke" : $"Lautstärke   ◀  {v} %  ▶"; }
            var entries = new List<(string, bool, System.Action)>
            {
                (VolText(), false, () => ShowAudioMenu(0)),
                ("Stumm", SystemAudio.IsMuted(), () => { SystemAudio.SetMuted(!SystemAudio.IsMuted()); ShowAudioMenu(1); }),
            };
            var current = SystemAudio.DefaultOutputId();
            // aktuelles Geraet zuerst, insgesamt hoechstens 9 Zeilen, damit das Fenster auf den Bildschirm passt
            foreach (var d in SystemAudio.Outputs().OrderByDescending(o => o.Id == current).Take(6))
            {
                var dev = d;
                entries.Add((dev.Name, dev.Id == current, () =>
                {
                    if (SystemAudio.SetDefaultOutput(dev.Id)) ShowToast($"Ton kommt jetzt aus: {dev.Name}");
                }));
            }
            entries.Add(("Menütöne", S.SfxVolume > 0, () => { S.SfxVolume = S.SfxVolume > 0 ? 0 : 80; ApplyAudioSettings(); st.Save(); ShowAudioMenu(entries.Count - 1); }));
            ShowPopup("Ton", entries, GuideX + GuideW + 16, GuideY, focus);
            popupSlide = dir =>
            {
                int v = SystemAudio.GetVolume();
                if (v < 0) return;
                int n = Math.Clamp((v + 5 * dir) / 5 * 5, 0, 100);
                if (n == v) { audio.Play("edge"); return; }
                SystemAudio.SetVolume(n);
                audio.Play("move");
                popupRows[0].t.Text = VolText();
            };
        }

        void BuildPopup()
        {
            popupLayer = new Grid { Visibility = Visibility.Collapsed, Background = U.Black(0.35) };
            popupLayer.MouseLeftButtonUp += (s, e) => { if (e.OriginalSource == popupLayer) ClosePopup(true); };
            popupTitle = U.Text("", 25, FontWeights.SemiBold);
            popupTitle.Margin = new Thickness(18, 2, 18, 14); popupTitle.TextTrimming = TextTrimming.CharacterEllipsis;
            popupList = new StackPanel();
            popupBox = new Border
            {
                Width = 560, Padding = new Thickness(12, 20, 12, 12), CornerRadius = new CornerRadius(8), Background = CardBg,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Effect = new DropShadowEffect { BlurRadius = 50, ShadowDepth = 8, Opacity = 0.5 },
                Child = new StackPanel { Children = { popupTitle, popupList } },
                RenderTransform = new TranslateTransform(),
            };
            popupLayer.Children.Add(popupBox);
            // Band quer ueber den ganzen Bildschirm (Ein/Aus)
            bandTitle = U.Text("", 34, FontWeights.SemiBold); bandTitle.HorizontalAlignment = HorizontalAlignment.Left; bandTitle.Margin = new Thickness(0, 0, 0, 26);
            bandRow = new StackPanel { Orientation = Orientation.Horizontal };
            bandBox = new Border
            {
                Background = CardBg, Margin = new Thickness(-2000, 0, -2000, 0), Padding = new Thickness(2000, 48, 2000, 54), VerticalAlignment = VerticalAlignment.Center,
                Child = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Children = { bandTitle, bandRow } }, Visibility = Visibility.Collapsed,
            };
            popupLayer.Children.Add(bandBox);
            stage.Children.Add(popupLayer);
        }

        /// <summary>Breites Band mit Kacheln nebeneinander, wie das Ausschaltmenue der Konsole.</summary>
        void ShowBand(string title, List<(string icon, string label, System.Action act)> entries)
        {
            popupSlide = null; popupRows.Clear(); bandRow.Children.Clear();
            bandTitle.Text = title;
            foreach (var (icon, label, act) in entries)
            {
                var ic = U.Icon(icon, 44, Brushes.White); ic.Margin = new Thickness(0, 34, 0, 0); ic.VerticalAlignment = VerticalAlignment.Top;
                var t = U.Text(label, 20, FontWeights.SemiBold); t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Bottom;
                t.TextWrapping = TextWrapping.Wrap; t.TextAlignment = TextAlignment.Center; t.Margin = new Thickness(8, 0, 8, 20);
                var b = new Border { Width = 212, Height = 172, Margin = new Thickness(0, 0, 14, 0), CornerRadius = R4, BorderThickness = new Thickness(4), Background = TileBg, Child = new Grid { Children = { ic, t } }, Cursor = Cursors.Hand };
                int idx = popupRows.Count;
                b.MouseLeftButtonUp += (_, e) => { e.Handled = true; popupIdx = idx; PopupInput(Btn.A); };
                popupRows.Add((b, t, null, act));
                bandRow.Children.Add(b);
            }
            bandMode = true; popupIdx = 0; popupOpen = true;
            popupBox.Visibility = Visibility.Collapsed; bandBox.Visibility = Visibility.Visible;
            popupLayer.Visibility = Visibility.Visible;
            U.To(popupLayer, OpacityProperty, 1, 200, U.Soft, 0, 0);
            audio.Play("open");
            UpdatePopupFocus();
            RefreshFocus();
        }

        /// <summary>Zeigt eine Auswahlliste. focus = Index, der zuerst gewaehlt ist.</summary>
        void ShowPopup(string title, List<(string label, bool check, System.Action act)> entries, double x, double y, int focus)
        {
            bandMode = false; bandBox.Visibility = Visibility.Collapsed; popupBox.Visibility = Visibility.Visible;
            popupTitle.Text = title;
            popupSlide = null;
            popupList.Children.Clear(); popupRows.Clear();
            foreach (var (label, check, act) in entries)
            {
                var t = U.Text(label, 22, FontWeights.Normal);
                t.VerticalAlignment = VerticalAlignment.Center;
                t.TextTrimming = TextTrimming.CharacterEllipsis; t.Margin = new Thickness(0, 0, 34, 0);   // Platz fuer den Haken
                var ck = U.Icon("M4 12.5 9.5 18 20 6.5", 20, null);
                ck.Stroke = Brushes.White; ck.StrokeThickness = 3; ck.Opacity = check ? 1 : 0;
                ck.HorizontalAlignment = HorizontalAlignment.Right;
                var b = new Border
                {
                    Height = 64, CornerRadius = R4, Padding = new Thickness(16, 0, 18, 0), Margin = new Thickness(0, 0, 0, 2),
                    BorderThickness = new Thickness(4), BorderBrush = Brushes.Transparent, Background = Brushes.Transparent, Child = new Grid { Children = { t, ck } }, Cursor = Cursors.Hand,
                };
                int idx = popupRows.Count;
                b.MouseLeftButtonUp += (_, e) => { e.Handled = true; popupIdx = idx; PopupInput(Btn.A); };
                popupRows.Add((b, t, ck, act));
                popupList.Children.Add(b);
            }
            double h = 70 + entries.Count * 66;
            popupBox.Margin = new Thickness(Math.Clamp(x, 60, W - 60 - 560), Math.Clamp(y, 40, Math.Max(40, H - h - 120)), 0, 0);
            popupIdx = Math.Clamp(focus, 0, Math.Max(0, popupRows.Count - 1));
            popupOpen = true;
            popupLayer.Visibility = Visibility.Visible;
            U.To(popupLayer, OpacityProperty, 1, 200, U.Soft, 0, 0);
            U.To((TranslateTransform)popupBox.RenderTransform, TranslateTransform.XProperty, 0, 240, U.Out, 0, -24);
            audio.Play("open");
            UpdatePopupFocus();
            RefreshFocus();
        }

        void ClosePopup(bool sound)
        {
            if (!popupOpen) return;
            popupOpen = false;
            if (sound) audio.Play("back");
            U.To(popupLayer, OpacityProperty, 0, 180, U.Soft, 0, null, () => { if (!popupOpen) popupLayer.Visibility = Visibility.Collapsed; });
            RefreshFocus();
        }

        void UpdatePopupFocus()
        {
            for (int i = 0; i < popupRows.Count; i++)
            {
                var b = popupRows[i].b;
                bool f = i == popupIdx;
                if (bandMode) StyleTile(b, f);
                else { b.BorderBrush = f ? U.Focus : Brushes.Transparent; b.Background = f ? U.Hex("#383838") : Brushes.Transparent; }
            }
            UpdateHints();
        }

        void PopupInput(Btn b)
        {
            if (b == Btn.B) { ClosePopup(true); return; }
            if (b is Btn.Left or Btn.Right && popupSlide != null && popupIdx == 0) { popupSlide(b == Btn.Right ? 1 : -1); return; }
            if (bandMode && (b is Btn.Up or Btn.Down)) { audio.Play("edge"); return; }
            if (b is Btn.Up or Btn.Down || bandMode && (b is Btn.Left or Btn.Right))
            {
                int n = Math.Clamp(popupIdx + (b is Btn.Up or Btn.Left ? -1 : 1), 0, Math.Max(0, popupRows.Count - 1));
                if (n == popupIdx) audio.Play("edge"); else { popupIdx = n; audio.Play("move"); UpdatePopupFocus(); }
            }
            else if (b == Btn.A)
            {
                audio.Play("select");
                var act = popupRows[popupIdx].act;
                ClosePopup(false);
                act();
            }
        }
    }
}
