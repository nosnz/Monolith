using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace Konsole
{
    /// <summary>Animierte Hintergruende: Wellen, Licht, eigenes Bild. Alles live gezeichnet.</summary>
    public sealed partial class MainWindow
    {
        public static readonly (string key, string label, Color dark, Color light, Color glow)[] ThemeColors =
        {
            ("green", "Grün", C("#04160A"), C("#107C10"), C("#5FD35F")),
            ("blue", "Blau", C("#03163F"), C("#0D4FB8"), C("#8CC4FF")),
            ("violet", "Violett", C("#1B0846"), C("#5B25B0"), C("#D2B4FF")),
            ("teal", "Türkis", C("#022E36"), C("#0B7F86"), C("#9AF5EC")),
            ("red", "Rot", C("#33040C"), C("#A5112A"), C("#FFA8B0")),
            ("gold", "Gold", C("#2E1E03"), C("#A06A0E"), C("#FFE3A0")),
            ("black", "Schwarz", C("#030407"), C("#1B202C"), C("#A7B0C2")),
        };

        public static readonly (string key, string label, Color a, Color b, Color c)[] Avatars =
        {
            ("photo", "Windows-Kontobild", C("#3D3D3D"), C("#3D3D3D"), C("#3D3D3D")),
            ("blue", "Blau", C("#2F6FDB"), C("#2F6FDB"), C("#2F6FDB")),
            ("teal", "Petrol", C("#1C7C86"), C("#1C7C86"), C("#1C7C86")),
            ("red", "Rot", C("#B83A3A"), C("#B83A3A"), C("#B83A3A")),
            ("orange", "Orange", C("#C9762A"), C("#C9762A"), C("#C9762A")),
            ("green", "Grün", C("#2E8B57"), C("#2E8B57"), C("#2E8B57")),
            ("grey", "Grau", C("#5C6473"), C("#5C6473"), C("#5C6473")),
        };

        static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
        static Color Mix(Color a, Color b, double t) => Color.FromRgb(
            (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
        static Color Alpha(Color c, double a) => Color.FromArgb((byte)(a * 255), c.R, c.G, c.B);

        Grid themeLayer;
        Rectangle themeBase;
        Canvas blobCanvas, waveCanvas;
        Image wallpaper;
        readonly List<Blob> blobs = new();
        string wallpaperLoaded;

        sealed class Blob { public Ellipse E; public double Fx, Fy, Sx, Sy, Speed, Phase, Size; }
        readonly List<(Polygon f, double x, double y, double phase)> facets = new();
        ScaleTransform facetScale;

        Grid BuildTheme()
        {
            themeLayer = new Grid();
            themeBase = new Rectangle();
            blobCanvas = new Canvas();
            waveCanvas = new Canvas();
            wallpaper = new Image { Stretch = Stretch.UniformToFill, Visibility = Visibility.Collapsed };
            themeLayer.Children.Add(themeBase);
            themeLayer.Children.Add(blobCanvas);
            themeLayer.Children.Add(waveCanvas);
            themeLayer.Children.Add(wallpaper);

            var rnd = new Random(7);
            for (int i = 0; i < 4; i++)
            {
                var e = new Ellipse();
                blobCanvas.Children.Add(e);
                blobs.Add(new Blob
                {
                    E = e, Fx = 0.15 + rnd.NextDouble() * 0.7, Fy = 0.15 + rnd.NextDouble() * 0.6,
                    Sx = 0.08 + rnd.NextDouble() * 0.1, Sy = 0.06 + rnd.NextDouble() * 0.08,
                    Speed = 0.03 + rnd.NextDouble() * 0.04, Phase = rnd.NextDouble() * 6.28, Size = 0.7 + rnd.NextDouble() * 0.5,
                });
            }
            // Kristall: ein Netz aus Dreiecken, deren Helligkeit langsam wandert wie Licht auf einem geschliffenen Stein
            const int cx = 9, cy = 6;
            var pt = new Point[cx + 1, cy + 1];
            for (int x = 0; x <= cx; x++)
                for (int y = 0; y <= cy; y++)
                    pt[x, y] = new Point((x + (rnd.NextDouble() - 0.5) * 0.7) / cx * 1.16 - 0.08, (y + (rnd.NextDouble() - 0.5) * 0.7) / cy * 1.2 - 0.1);
            for (int x = 0; x < cx; x++)
                for (int y = 0; y < cy; y++)
                {
                    bool d = rnd.Next(2) == 0;
                    Facet(pt[x, y], pt[x + 1, y], d ? pt[x + 1, y + 1] : pt[x, y + 1]);
                    Facet(pt[x + 1, y + 1], pt[x, y + 1], d ? pt[x, y] : pt[x + 1, y]);
                }
            void Facet(Point a, Point b, Point c)
            {
                var f = new Polygon { Points = { a, b, c }, Opacity = 0 };
                waveCanvas.Children.Add(f);
                facets.Add((f, (a.X + b.X + c.X) / 3, (a.Y + b.Y + c.Y) / 3, rnd.NextDouble() * 6.28));
            }
            facetScale = new ScaleTransform(1920, 1080);
            waveCanvas.RenderTransform = facetScale;
            return themeLayer;
        }

        (string key, string label, Color dark, Color light, Color glow) ThemeColor()
        {
            foreach (var c in ThemeColors) if (c.key == S.Color) return c;
            return ThemeColors[0];
        }

        /// <summary>Farben und Modus anwenden, nach jeder Einstellungsaenderung.</summary>
        void ApplyTheme()
        {
            // beim Start immer blaue Wellen, danach der gewaehlte Hintergrund
            var t = bootWaves ? ThemeColors[0] : ThemeColor();
            string mode = bootWaves ? "light" : S.Background;
            var ac = ThemeColor();
            U.Fill.Color = ac.light; U.Focus.Color = ac.key == "black" ? Color.FromRgb(230, 230, 230) : Mix(ac.light, ac.glow, 0.5);
            bool wavesOn = mode == "waves";
            var bg = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            if (wavesOn)
            {
                bg.GradientStops.Add(new GradientStop(Mix(t.dark, ThemeColors[6].dark, 0.2), 0));
                bg.GradientStops.Add(new GradientStop(t.light, 0.55));
                bg.GradientStops.Add(new GradientStop(Mix(t.light, t.glow, 0.25), 1));
            }
            else
            {
                bg.GradientStops.Add(new GradientStop(Mix(t.dark, t.light, 0.25), 0));
                bg.GradientStops.Add(new GradientStop(t.dark, 0.5));
                bg.GradientStops.Add(new GradientStop(Mix(t.dark, ThemeColors[6].dark, 0.7), 1));
            }
            bg.Freeze();
            themeBase.Fill = bg;

            foreach (var b in blobs)
            {
                var rg = new RadialGradientBrush(Alpha(wavesOn ? t.glow : t.light, wavesOn ? 0.25 : 0.55), Alpha(t.light, 0));
                rg.Freeze();
                b.E.Fill = rg;
            }
            blobCanvas.Opacity = wavesOn ? 0.6 : 1;

            waveCanvas.Visibility = wavesOn ? Visibility.Visible : Visibility.Collapsed;
            var fill = U.Frozen(new SolidColorBrush(t.glow));
            foreach (var w in facets) w.f.Fill = fill;

            bool img = mode == "image" && File.Exists(S.ImagePath);
            if (img && wallpaperLoaded != S.ImagePath)
            {
                try
                {
                    var bi = new BitmapImage();
                    bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.UriSource = new Uri(S.ImagePath); bi.DecodePixelWidth = 2560; bi.EndInit();
                    bi.Freeze();
                    wallpaper.Source = bi; wallpaperLoaded = S.ImagePath;
                }
                catch (Exception e) { Log.Write("Hintergrundbild: " + e.Message); img = false; }
            }
            wallpaper.Visibility = img ? Visibility.Visible : Visibility.Collapsed;
            particleLayer.Visibility = S.Particles ? Visibility.Visible : Visibility.Collapsed;
            ScheduleBackground();
        }

        void AnimateTheme(double t)
        {
            double w = themeLayer.ActualWidth, h = themeLayer.ActualHeight;
            if (w <= 0) return;
            foreach (var b in blobs)
            {
                double size = h * b.Size;
                if (b.E.Width != size) { b.E.Width = size; b.E.Height = size; }   // Groesse nur bei Aenderung setzen, sonst Layout in jedem Bild
                double x = w * (b.Fx + b.Sx * Math.Sin(t * b.Speed + b.Phase)) - size / 2;
                double y = h * (b.Fy + b.Sy * Math.Cos(t * b.Speed * 0.8 + b.Phase)) - size / 2;
                Canvas.SetLeft(b.E, x); Canvas.SetTop(b.E, y);
            }
            if (waveCanvas.Visibility != Visibility.Visible) return;
            if (facetScale.ScaleX != w) facetScale.ScaleX = w;
            if (facetScale.ScaleY != h) facetScale.ScaleY = h;
            foreach (var (f, x, y, phase) in facets)
                f.Opacity = Math.Max(0, 0.10 + 0.10 * Math.Sin(t * 0.35 + x * 5 + y * 3) + 0.06 * Math.Sin(t * 0.22 + phase));
        }

        static ImageSource accountPhoto;
        static bool photoTried;

        /// <summary>Das Profilbild des Windows-Kontos, falls eins gesetzt ist.</summary>
        static ImageSource AccountPhoto()
        {
            if (photoTried) return accountPhoto;
            photoTried = true;
            try
            {
                var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value;
                using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\AccountPicture\Users\{sid}");
                foreach (var n in new[] { "Image448", "Image424", "Image240", "Image208", "Image192" })
                {
                    if (k?.GetValue(n) is not string p || !File.Exists(p)) continue;
                    var bi = new BitmapImage();
                    bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.UriSource = new Uri(p); bi.DecodePixelWidth = 448; bi.EndInit();
                    bi.Freeze();
                    if (!IsDefaultSilhouette(bi)) accountPhoto = bi;
                    break;
                }
            }
            catch (Exception e) { Log.Write("Kontobild: " + e.Message); }
            return accountPhoto;
        }

        /// <summary>
        /// Windows setzt ohne eigenes Bild einen grauen Platzhalter (Kopf-und-Schultern auf hellem Grund).
        /// Der hat praktisch keine Farbe; dann lieber die schlichte Farbflaeche mit Anfangsbuchstaben zeigen.
        /// </summary>
        static bool IsDefaultSilhouette(BitmapSource src)
        {
            try
            {
                var conv = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
                int w = conv.PixelWidth, h = conv.PixelHeight, stride = w * 4;
                var px = new byte[stride * h];
                conv.CopyPixels(px, stride, 0);
                double sat = 0; int n = 0;
                for (int y = 0; y < h; y += 7)
                    for (int x = 0; x < w; x += 7)
                    {
                        int i = y * stride + x * 4;
                        int b = px[i], g = px[i + 1], r = px[i + 2];
                        int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
                        sat += max == 0 ? 0 : (max - min) / (double)max;
                        n++;
                    }
                return n > 0 && sat / n < 0.04;
            }
            catch { return false; }
        }

        bool AvatarIsPhoto => (S.Avatar == "photo" || S.Avatar == "aurora") && AccountPhoto() != null;

        Brush AvatarBrush()
        {
            if (AvatarIsPhoto) return U.Frozen(new ImageBrush(AccountPhoto()) { Stretch = Stretch.UniformToFill });
            var a = Avatars[1];
            foreach (var x in Avatars) if (x.key == S.Avatar && x.key != "photo") a = x;
            return U.Frozen(new SolidColorBrush(a.a));
        }

        void RefreshAvatars()
        {
            foreach (var (fill, letter) in avatarParts)
            {
                fill.Fill = AvatarBrush();
                letter.Text = UserInitial;
                letter.Visibility = AvatarIsPhoto ? Visibility.Collapsed : Visibility.Visible;
            }
        }
    }
}
