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

namespace Konsole
{
    /// <summary>
    /// Startablauf wie beim Einschalten einer Konsole, als ein durchgehender Ablauf auf dem Wellen-Hintergrund:
    ///   0,0 s  schwarz, Stille
    ///   0,4 s  Start-Klang, Wellen blenden langsam aus dem Schwarz auf
    ///   0,9 s  Logo-Ring wird wie mit einem Lichtstrich gezeichnet, dann leuchtet er auf
    ///   2,0 s  Schriftzug wird scharf
    ///   3,5 s  Logo rueckt nach oben, unten erscheint "Druecke eine beliebige Taste"
    ///   Taste  Lichtwelle aus der Mitte, Benutzerauswahl "Wer spielt?"
    /// </summary>
    public sealed partial class MainWindow
    {
        bool bootWaves;   // waehrend Start und Benutzerauswahl immer der Wellen-Hintergrund
        Viewbox bootView;
        Grid bootLayer;
        Canvas bootGem; Rectangle bootGlint; Ellipse bootFlash;
        DropShadowEffect bootGlow;
        TextBlock bootWord;
        StackPanel bootHint;
        TranslateTransform bootLogoShift, bootWordShift;
        ScaleTransform bootLogoScale, bootFlashScale;
        BlurEffect bootWordBlur;

        // ---------------------------------------------------------------- Aufbau

        void BuildIntro()
        {
            // schwarze Blende ueber allem, die zu Beginn langsam aufgeht
            introLayer = new Grid { Background = Brushes.Black, IsHitTestVisible = false };
            root.Children.Add(introLayer);

            bootLayer = new Grid { Width = W, Height = H, Background = Brushes.Transparent };
            bootLogoShift = new TranslateTransform();
            bootLogoScale = new ScaleTransform(1, 1);
            var logo = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 40),
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new TransformGroup { Children = { bootLogoScale, bootLogoShift } },
            };
            // Edelstein: die Facetten leuchten einzeln auf, danach laeuft ein Glanz darueber
            bootGlow = new DropShadowEffect { Color = Color.FromRgb(60, 220, 100), BlurRadius = 70, ShadowDepth = 0, Opacity = 0 };
            bootGem = U.Gem(230);
            bootGem.Effect = bootGlow;
            foreach (UIElement f in bootGem.Children) f.Opacity = 0;
            var shine = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            shine.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0));
            shine.GradientStops.Add(new GradientStop(Color.FromArgb(190, 255, 255, 255), 0.5));
            shine.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1));
            bootGlint = new Rectangle { Width = 34, Height = 200, Fill = U.Frozen(shine), RenderTransform = new RotateTransform(24) };
            U.Place(bootGlint, -90, -30);
            bootGem.Children.Add(new Canvas { Width = 100, Height = 130, Clip = Geometry.Parse("M28,0 72,0 100,28 100,102 72,130 28,130 0,102 0,28Z"), Children = { bootGlint } });
            logo.Children.Add(bootGem);
            bootWordBlur = new BlurEffect { Radius = 14 };
            bootWordShift = new TranslateTransform(0, 14);
            bootWord = U.Text("Monolith", 76, FontWeights.SemiBold);
            bootWord.HorizontalAlignment = HorizontalAlignment.Center; bootWord.Margin = new Thickness(0, 40, 0, 0);
            bootWord.Opacity = 0; bootWord.Effect = bootWordBlur; bootWord.RenderTransform = bootWordShift;
            logo.Children.Add(bootWord);
            bootLayer.Children.Add(logo);

            // "Druecke eine beliebige Taste"
            var pad = U.Icon(U.IcGamepad, 34, Brushes.White); pad.Margin = new Thickness(0, 0, 16, 0);
            var text = U.Text("Drücke eine beliebige Taste", 28, FontWeights.Normal); text.VerticalAlignment = VerticalAlignment.Center;
            bootHint = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 190), Children = { pad, text }, Opacity = 0,
            };
            bootLayer.Children.Add(bootHint);

            // Lichtwelle beim Tastendruck
            bootFlashScale = new ScaleTransform(0.2, 0.2);
            bootFlash = new Ellipse
            {
                Width = 600, Height = 600, Opacity = 0, IsHitTestVisible = false, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = bootFlashScale,
                Fill = U.Frozen(new RadialGradientBrush(Color.FromArgb(200, 170, 255, 170), Color.FromArgb(0, 40, 170, 40))),
            };
            bootLayer.Children.Add(bootFlash);

            bootView = new Viewbox { Child = bootLayer, Stretch = Stretch.Uniform };
            bootView.MouseLeftButtonUp += (_, _) => { if (screen == Screen.Intro) SkipIntro(); else LeavePressAny(); };
            root.Children.Add(bootView);
        }

        // ---------------------------------------------------------------- Ablauf

        void RunIntro()
        {
            screen = Screen.Intro;
            bootWaves = true;
            ApplyTheme();
            bgBlur.BeginAnimation(BlurEffect.RadiusProperty, null); bgBlur.Radius = 0;
            softRadius = 0; bgSoft.BeginAnimation(OpacityProperty, null); bgSoft.Opacity = 0;
            dim.BeginAnimation(OpacityProperty, null); dim.Opacity = 0.05;

            // Blende geht weich auf, die Wellen kommen aus dem Schwarz
            var ease = U.InOut;
            U.To(introLayer, OpacityProperty, 0, 2600, ease, 400, 1, () => introLayer.Visibility = Visibility.Collapsed);
            Delay(350, () => audio.Play("boot"));

            // Facetten von aussen nach innen, reihum
            for (int i = 0; i < U.GemFacets.Length; i++)
                U.To(bootGem.Children[i], OpacityProperty, 1, 420, U.Soft, 800 + i * 62, 0);
            U.To(bootGlow, DropShadowEffect.OpacityProperty, 0.7, 1000, U.Soft, 1900, 0);
            U.To(bootGlint, Canvas.LeftProperty, 170, 1100, U.InOut, 2050, -90);
            U.To(bootLogoScale, ScaleTransform.ScaleXProperty, 1, 2400, U.Out, 900, 0.94);
            U.To(bootLogoScale, ScaleTransform.ScaleYProperty, 1, 2400, U.Out, 900, 0.94);

            // Schriftzug wird scharf
            U.To(bootWord, OpacityProperty, 1, 1200, U.Soft, 2000, 0);
            U.To(bootWordBlur, BlurEffect.RadiusProperty, 0, 1000, U.Soft, 2000, 14);
            U.To(bootWordShift, TranslateTransform.YProperty, 0, 1300, U.Out, 2000, 14);

            Delay((int)(3500 * U.Speed) + 1, ToPressState);
        }

        /// <summary>Taste waehrend des Intros: sofort zum Endbild springen.</summary>
        void SkipIntro()
        {
            if (screen != Screen.Intro) return;
            introLayer.BeginAnimation(OpacityProperty, null);
            U.To(introLayer, OpacityProperty, 0, 300, U.Soft, 0, null, () => introLayer.Visibility = Visibility.Collapsed);
            for (int i = 0; i < U.GemFacets.Length; i++) { bootGem.Children[i].BeginAnimation(OpacityProperty, null); bootGem.Children[i].Opacity = 1; }
            bootGlow.BeginAnimation(DropShadowEffect.OpacityProperty, null); bootGlow.Opacity = 0.7;
            bootWord.BeginAnimation(OpacityProperty, null); bootWord.Opacity = 1;
            bootWordBlur.BeginAnimation(BlurEffect.RadiusProperty, null); bootWordBlur.Radius = 0;
            bootWordShift.BeginAnimation(TranslateTransform.YProperty, null); bootWordShift.Y = 0;
            bootLogoScale.BeginAnimation(ScaleTransform.ScaleXProperty, null); bootLogoScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            bootLogoScale.ScaleX = bootLogoScale.ScaleY = 1;
            ToPressState();
        }

        void ToPressState()
        {
            if (screen != Screen.Intro) return;
            screen = Screen.PressAny;
            // Logo rueckt nach oben und wird etwas kleiner, unten erscheint der Hinweis
            U.To(bootLogoShift, TranslateTransform.YProperty, -80, 1000, U.Out);
            U.To(bootLogoScale, ScaleTransform.ScaleXProperty, 0.84, 1000, U.Out);
            U.To(bootLogoScale, ScaleTransform.ScaleYProperty, 0.84, 1000, U.Out);
            U.To(bootHint, OpacityProperty, 1, 700, U.Soft, 400, 0, () =>
            {
                if (screen == Screen.PressAny) U.Loop(bootHint, OpacityProperty, 1, 0.35, 1300);
            });
            UpdateHints();
        }

        void LeavePressAny()
        {
            if (screen != Screen.PressAny) return;
            audio.Play("select");   // loest das leichte haptische Antippen aus, kein voller Stoss mehr
            bootHint.BeginAnimation(OpacityProperty, null);
            // Lichtwelle aus der Mitte, dann verschwindet das Logo
            U.To(bootFlash, OpacityProperty, 0, 900, U.Soft, 0, 0.7);
            U.To(bootFlashScale, ScaleTransform.ScaleXProperty, 5, 900, U.Out, 0, 0.2);
            U.To(bootFlashScale, ScaleTransform.ScaleYProperty, 5, 900, U.Out, 0, 0.2);
            U.To(bootLogoScale, ScaleTransform.ScaleXProperty, 1.15, 700, U.Soft);
            U.To(bootLogoScale, ScaleTransform.ScaleYProperty, 1.15, 700, U.Soft);
            U.To(bootView, OpacityProperty, 0, 450, U.Soft, 0, null, () => bootView.Visibility = Visibility.Collapsed);
            Delay(150, () => ShowProfile(true));
        }

        // ---------------------------------------------------------------- Benutzerauswahl

        // Kacheln: alle Profile, dann "Gast" und "Neues Profil"
        readonly List<(Border root, ScaleTransform scale, TextBlock label, System.Action act)> profTiles = new();
        StackPanel profRow;
        int profIdx;

        void BuildProfile()
        {
            profileLayer = new Grid { Visibility = Visibility.Collapsed, RenderTransformOrigin = new Point(0.5, 0.5) };
            profileLayer.RenderTransform = new ScaleTransform(1, 1);

            profHeading = U.Text("Wer spielt?", 54, FontWeights.SemiBold);
            profHeading.HorizontalAlignment = HorizontalAlignment.Left; profHeading.VerticalAlignment = VerticalAlignment.Top; profHeading.Margin = new Thickness(HX + 90, 252, 0, 0);
            var gem = U.Gem(76); gem.HorizontalAlignment = HorizontalAlignment.Left; gem.VerticalAlignment = VerticalAlignment.Top;
            profileLayer.Children.Add(new Border { Child = gem, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(HX, 250, 0, 0) });
            profileLayer.Children.Add(profHeading);
            profSub = U.Text("", 24, FontWeights.Normal, U.White(0.6));
            profSub.HorizontalAlignment = HorizontalAlignment.Left; profSub.VerticalAlignment = VerticalAlignment.Top; profSub.Margin = new Thickness(HX + 92, 324, 0, 0);
            profileLayer.Children.Add(profSub);

            profRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(HX, 400, 0, 0) };
            profileLayer.Children.Add(profRow);

            var hint = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(HX, 0, 0, 100) };
            hint.Children.Add(Glyph("A", Color.FromRgb(0x6F, 0xD0, 0x7A)));
            var ht = U.Text("Auswählen", 22, FontWeights.Normal, U.White(0.7)); ht.Margin = new Thickness(10, 0, 0, 0); ht.VerticalAlignment = VerticalAlignment.Center;
            hint.Children.Add(ht);
            profileLayer.Children.Add(hint);
            stage.Children.Add(profileLayer);
        }

        static Color AvatarColor(string key)
        {
            foreach (var a in Avatars) if (a.key == key && key != "photo") return a.a;
            return Avatars[1].a;
        }

        /// <summary>Rundes Profilbild fuer die Auswahl (Farbe mit Anfangsbuchstabe oder Windows-Kontobild, Schloss bei Passwort).</summary>
        UIElement ProfileFace(ProfileInfo p, double size)
        {
            var g = new Grid { Width = size, Height = size };
            bool photo = p.Avatar == "photo" && AccountPhoto() != null;
            g.Children.Add(new Ellipse { Fill = photo ? new ImageBrush(AccountPhoto()) { Stretch = Stretch.UniformToFill } : new SolidColorBrush(AvatarColor(p.Avatar)) });
            if (!photo)
            {
                var t = U.Text(p.Initial, size * 0.42, FontWeights.Normal);
                t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center;
                g.Children.Add(t);
            }
            if (p.HasPassword)
                g.Children.Add(new Border
                {
                    Width = size * 0.26, Height = size * 0.26, CornerRadius = new CornerRadius(size * 0.13), Background = U.Hex("#202020"),
                    BorderBrush = Brushes.White, BorderThickness = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                    Child = U.Icon(U.IcLock, size * 0.12, Brushes.White),
                });
            return g;
        }

        static UIElement IconFace(string icon, double size) => new Grid
        {
            Width = size, Height = size,
            Children = { new Ellipse { Fill = U.White(0.1), Stroke = U.White(0.25), StrokeThickness = 2 }, U.Icon(icon, size * 0.3, U.White(0.85)) },
        };

        /// <summary>Kacheln neu aufbauen. focus = Profil, das danach gewaehlt sein soll.</summary>
        void RebuildProfileTiles(ProfileInfo focus = null)
        {
            profRow.Children.Clear(); profTiles.Clear();
            if (profiles.Language == null && setupStep == 0) setupStep = 1;   // neue Installation: erst einrichten
            int count = setupStep > 0 ? 3 : profiles.Profiles.Count + 2;
            double size = count <= 6 ? 150 : 110, cardW = Math.Min(270, (W - 2 * HX) / count - 18);
            profHeading.Text = "Wer spielt?";
            profSub.Text = "";

            void Tile(UIElement face, string label, System.Action act)
            {
                var scale = new ScaleTransform(1, 1);
                var name = U.Text(label, 23, FontWeights.SemiBold);
                name.HorizontalAlignment = HorizontalAlignment.Center; name.Margin = new Thickness(10, 28, 10, 0);
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                var g = new Border
                {
                    Width = cardW, Height = 320, Margin = new Thickness(0, 0, 18, 0), Cursor = Cursors.Hand, CornerRadius = R4, BorderThickness = new Thickness(4), Background = TileBg,
                    Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { face, name } }, RenderTransform = scale,
                };
                int idx = profTiles.Count;
                g.MouseLeftButtonUp += (_, _) => { profIdx = idx; UpdateProfileFocus(); ProfileInput(Btn.A); };
                profTiles.Add((g, scale, name, act));
                profRow.Children.Add(g);
            }

            if (setupStep > 0)
            {
                BuildSetupTiles(Tile, size);
                profIdx = 0;
                UpdateProfileFocus();
                return;
            }

            // zuletzt benutztes Profil zuerst
            foreach (var p in profiles.Profiles.OrderByDescending(x => x.LastUsed))
            {
                var prof = p;
                Tile(ProfileFace(prof, size), prof.Name, () => LoginWithPassword(prof));
            }
            Tile(IconFace(U.IcUser, size), "Gast", () => Login(null));
            Tile(IconFace(U.IcPlus, size), "Neues Profil", CreateProfileFlow);

            profIdx = 0;
            if (focus != null)
            {
                int i = profiles.Profiles.OrderByDescending(x => x.LastUsed).ToList().IndexOf(focus);
                if (i >= 0) profIdx = i;
            }
            UpdateProfileFocus();
        }

        void ShowProfile(bool animate)
        {
            screen = Screen.Profile;
            bootWaves = true;
            RebuildProfileTiles();
            profileLayer.Visibility = Visibility.Visible;
            U.To(dim, OpacityProperty, 0.15, 600, U.Soft);
            U.To(profileLayer, OpacityProperty, 1, animate ? 550 : 1, U.Soft, animate ? 80 : 0, 0);
            var tr = new TranslateTransform(0, 40);
            profileLayer.RenderTransform = new TransformGroup { Children = { new ScaleTransform(1, 1), tr } };
            U.To(tr, TranslateTransform.YProperty, 0, 800, U.Out, animate ? 80 : 0);
            UpdateHints();
        }

        void UpdateProfileFocus()
        {
            for (int i = 0; i < profTiles.Count; i++)
            {
                StyleTile(profTiles[i].root, i == profIdx && !dialogOpen && !entryOpen);
            }
        }

        void ProfileInput(Btn b)
        {
            if (b is Btn.Left or Btn.Right)
            {
                int n = Math.Clamp(profIdx + (b == Btn.Left ? -1 : 1), 0, Math.Max(0, profTiles.Count - 1));
                if (n == profIdx) { audio.Play("edge"); return; }
                profIdx = n; audio.Play("move"); UpdateProfileFocus();
            }
            else if (b is Btn.Up or Btn.Down) audio.Play("edge");
            else if (b is Btn.A or Btn.Start) { audio.Play("select"); profTiles[profIdx].act(); }
        }
    }
}
