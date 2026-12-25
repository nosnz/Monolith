using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Konsole
{
    /// <summary>Kleine Helfer fuer Animationen, Farben und Elemente.</summary>
    public static class U
    {
        // ---------------------------------------------------------------- Ladeplatzhalter und Einblenden

        /// <summary>Bildwiederholrate fuer Menue-Animationen (vom Bildschirm, 60 bis 144).</summary>
        public static int Fps = 60;

        static Brush shimmer;

        /// <summary>
        /// Platzhalter beim Laden: ein sanfter heller Streifen, der durchlaeuft (wie auf der Konsole).
        /// Eine gemeinsame, einmal animierte Fuellung fuer alle Platzhalter, damit es nichts kostet.
        /// </summary>
        public static Brush Shimmer
        {
            get
            {
                if (shimmer != null) return shimmer;
                var b = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5), MappingMode = BrushMappingMode.RelativeToBoundingBox };
                b.GradientStops.Add(new GradientStop(Color.FromArgb(18, 255, 255, 255), 0));
                b.GradientStops.Add(new GradientStop(Color.FromArgb(40, 255, 255, 255), 0.5));
                b.GradientStops.Add(new GradientStop(Color.FromArgb(18, 255, 255, 255), 1));
                var move = new TranslateTransform();
                b.RelativeTransform = move;
                var a = new DoubleAnimation(-1, 1, TimeSpan.FromMilliseconds(1400)) { RepeatBehavior = RepeatBehavior.Forever, EasingFunction = InOut };
                Timeline.SetDesiredFrameRate(a, 30);   // ruhige Dauer-Animation, spart Leistung
                move.BeginAnimation(TranslateTransform.XProperty, a);
                return shimmer = b;
            }
        }

        /// <summary>Geladenes Bild weich einblenden (statt hart aufploppen).</summary>
        public static void FadeInImage(Border target, ImageSource src, Stretch stretch = Stretch.UniformToFill, double ms = 380)
        {
            var brush = new ImageBrush(src) { Stretch = stretch, Opacity = 0 };
            target.Background = brush;
            brush.BeginAnimation(Brush.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Soft });
        }

        /// <summary>Kraeftigste Grundfarbe eines Bildes (fuer die Akzentfarbe hinter dem Spiel). null, wenn das Bild zu grau ist.</summary>
        public static Color? DominantColor(ImageSource img)
        {
            try
            {
                if (img is not System.Windows.Media.Imaging.BitmapSource bs) return null;
                const int N = 24;
                var dv = new DrawingVisual();
                using (var dc = dv.RenderOpen()) dc.DrawImage(bs, new Rect(0, 0, N, N));
                var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(N, N, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(dv);
                var px = new byte[N * N * 4];
                rtb.CopyPixels(px, N * 4, 0);
                double r = 0, g = 0, b = 0, wsum = 0;
                for (int i = 0; i < px.Length; i += 4)
                {
                    double B = px[i] / 255.0, G = px[i + 1] / 255.0, R = px[i + 2] / 255.0;
                    double max = Math.Max(R, Math.Max(G, B)), min = Math.Min(R, Math.Min(G, B));
                    double sat = max <= 0 ? 0 : (max - min) / max;
                    double w = sat * sat * (0.2 + max);   // bunte, helle Pixel zaehlen mehr als graue
                    r += R * w; g += G * w; b += B * w; wsum += w;
                }
                if (wsum < 1.5) return null;
                r /= wsum; g /= wsum; b /= wsum;
                // auf gleichmaessige Helligkeit bringen, damit es weder grell noch schlammig wirkt
                double m = Math.Max(r, Math.Max(g, b));
                if (m <= 0) return null;
                double k = 0.78 / m;
                return Color.FromRgb((byte)Math.Min(255, r * k * 255), (byte)Math.Min(255, g * k * 255), (byte)Math.Min(255, b * k * 255));
            }
            catch { return null; }
        }

        public static readonly IEasingFunction Out = Freeze(new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 6 });
        public static readonly IEasingFunction Soft = Freeze(new CubicEase { EasingMode = EasingMode.EaseOut });
        public static readonly IEasingFunction InOut = Freeze(new SineEase { EasingMode = EasingMode.EaseInOut });
        public static readonly FontFamily Font = new("Segoe UI Variable Display, Segoe UI");
        /// <summary>Gemeinsame Akzentpinsel: Fokusrahmen (hell) und gefuellte Knoepfe (kraeftig). ApplyTheme setzt die Farbe, alles zieht sofort nach.</summary>
        public static readonly SolidColorBrush Focus = new(Color.FromRgb(0x37, 0xA7, 0x37));
        public static readonly SolidColorBrush Fill = new(Color.FromRgb(0x10, 0x7C, 0x10));
        /// <summary>Faktor fuer alle Animationsdauern ("Bewegung reduzieren" setzt ihn fast auf 0).</summary>
        public static double Speed = 1;

        static IEasingFunction Freeze(EasingFunctionBase e) { e.Freeze(); return e; }

        public static void To(IAnimatable t, DependencyProperty p, double to, double ms,
                              IEasingFunction ease = null, double delay = 0, double? from = null, Action done = null)
        {
            var a = new DoubleAnimation
            {
                To = to,
                Duration = TimeSpan.FromMilliseconds(Math.Max(1, ms * Speed)),
                EasingFunction = ease ?? Out,
                BeginTime = TimeSpan.FromMilliseconds(delay * Speed),
            };
            if (from.HasValue) a.From = from.Value;
            if (done != null) a.Completed += (_, _) => done();
            if (Fps > 60) Timeline.SetDesiredFrameRate(a, Fps);   // 120/144-Hz-Bildschirme: Bewegungen so fluessig wie das Display
            t.BeginAnimation(p, a);
        }

        /// <summary>Endlos hin und her (z. B. Pulsieren, Ken-Burns).</summary>
        public static void Loop(IAnimatable t, DependencyProperty p, double from, double to, double ms, int fps = 30)
        {
            var a = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms))
            {
                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = InOut,
            };
            // langsame Dauer-Animationen brauchen keine 60 Bilder pro Sekunde
            Timeline.SetDesiredFrameRate(a, fps);
            t.BeginAnimation(p, a);
        }

        public static void Place(UIElement e, double x, double y) { Canvas.SetLeft(e, x); Canvas.SetTop(e, y); }

        public static SolidColorBrush White(double a) => Frozen(new SolidColorBrush(Color.FromArgb((byte)(a * 255), 255, 255, 255)));
        public static SolidColorBrush Black(double a) => Frozen(new SolidColorBrush(Color.FromArgb((byte)(a * 255), 0, 0, 0)));
        public static SolidColorBrush Hex(string hex) => Frozen((SolidColorBrush)new BrushConverter().ConvertFromString(hex));
        public static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

        /// <summary>Bedienungshilfen: groessere Schrift (Faktor) und hoher Kontrast (blasse Schrift wird kraeftig).</summary>
        public static double TextScale = 1;
        public static bool HighContrast;

        public static TextBlock Text(string s, double size, FontWeight weight, Brush fg = null)
        {
            if (HighContrast)
            {
                if (fg is SolidColorBrush b && b.Color.R == 255 && b.Color.G == 255 && b.Color.B == 255 && b.Color.A < 230) fg = Brushes.White;
                if (weight == FontWeights.Normal || weight == FontWeights.Light) weight = FontWeights.Medium;
            }
            return new LText   // uebersetzt sich selbst (siehe Lang.cs)
            {
                Text = s, FontSize = size * TextScale, FontWeight = weight, FontFamily = Font,
                Foreground = fg ?? Brushes.White,
            };
        }

        static readonly Typeface IconFace = new(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        static readonly System.Collections.Generic.Dictionary<(string, double), Geometry> glyphs = new();

        /// <summary>Symbol als Form: Zeichen der Symbolschrift, "!Pfad" (Umriss, 24er-Raster) oder ein gefuellter Pfad.</summary>
        public static Path Icon(string data, double size, Brush fill)
        {
            var p = new Path { Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Fill = fill };
            if (data.Length == 1 || data[0] == '!')
            {
                if (!glyphs.TryGetValue((data, size), out var g))
                {
                    if (data.Length == 1)
                    {
                        var ft = new FormattedText(data, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, IconFace, size, Brushes.White, 1);
                        g = ft.BuildGeometry(new Point(0, 0));
                    }
                    else
                    {
                        var pen = new Pen(Brushes.White, 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                        g = Geometry.Parse(data[1..]).GetWidenedPathGeometry(pen).Clone();
                        g.Transform = new ScaleTransform(size / 24, size / 24);
                    }
                    g.Freeze();
                    glyphs[(data, size)] = g;
                }
                p.Data = g; p.Stretch = Stretch.None;
            }
            else { p.Data = Geometry.Parse(data); p.Stretch = Stretch.Uniform; }
            return p;
        }

        // ---------------------------------------------------------------- Logo: geschliffener Edelstein

        /// <summary>Facetten des Steins im Raster 100 x 130 (Treppenschliff): Punkte und Farbe. Dieselben Werte stehen in icon.ps1.</summary>
        public static readonly (string points, string color)[] GemFacets = MakeGem();

        static (string, string)[] MakeGem()
        {
            // drei ineinander liegende Achtecke, dazwischen je acht Facetten; Licht kommt von links oben
            double[][] o =
            {
                new double[] { 28,0, 72,0, 100,28, 100,102, 72,130, 28,130, 0,102, 0,28 },
                new double[] { 33,14, 67,14, 86,33, 86,97, 67,116, 33,116, 14,97, 14,33 },
                new double[] { 39,29, 61,29, 71,39, 71,91, 61,101, 39,101, 29,91, 29,39 },
            };
            string[][] c =
            {
                new[] { "#7BEA8B", "#2FA84A", "#137A2E", "#0A4D1C", "#063A14", "#0C5A22", "#1F9A3E", "#B6F7BE" },
                new[] { "#48CF62", "#1B8A38", "#0E6426", "#0F6E2A", "#17873A", "#1FA045", "#2FBF55", "#6BE381" },
            };
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string P(double x, double y) => x.ToString(inv) + "," + y.ToString(inv);
            var l = new System.Collections.Generic.List<(string, string)>();
            for (int r = 0; r < 2; r++)
                for (int i = 0; i < 8; i++)
                {
                    int j = (i + 1) % 8;
                    l.Add(($"{P(o[r][2 * i], o[r][2 * i + 1])} {P(o[r][2 * j], o[r][2 * j + 1])} {P(o[r + 1][2 * j], o[r + 1][2 * j + 1])} {P(o[r + 1][2 * i], o[r + 1][2 * i + 1])}", c[r][i]));
                }
            // Tafel in der Mitte, von einer hellen Kante geteilt
            l.Add(("39,29 61,29 71,39 71,48 29,82 29,39", "#8CF29B"));
            l.Add(("71,48 71,91 61,101 39,101 29,91 29,82", "#22A446"));
            return l.ToArray();
        }

        /// <summary>Der Edelstein als Zeichnung; jede Facette ist ein eigenes Element, damit der Start sie einzeln aufleuchten lassen kann.</summary>
        public static Canvas Gem(double height)
        {
            var c = new Canvas { Width = 100, Height = 130, LayoutTransform = new ScaleTransform(height / 130, height / 130), HorizontalAlignment = HorizontalAlignment.Center };
            foreach (var (pts, col) in GemFacets)
                c.Children.Add(new Polygon { Points = PointCollection.Parse(pts), Fill = Hex(col), Stroke = Hex(col), StrokeThickness = 0.5, StrokeLineJoin = PenLineJoin.Round });
            return c;
        }

        public static Color Hsl(double h, double s, double l)
        {
            h = ((h % 360) + 360) % 360 / 360.0;
            double q = l < 0.5 ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
            double C(double t)
            {
                if (t < 0) t += 1; if (t > 1) t -= 1;
                if (t < 1 / 6.0) return p + (q - p) * 6 * t;
                if (t < 0.5) return q;
                if (t < 2 / 3.0) return p + (q - p) * (2 / 3.0 - t) * 6;
                return p;
            }
            return Color.FromRgb((byte)(C(h + 1 / 3.0) * 255), (byte)(C(h) * 255), (byte)(C(h - 1 / 3.0) * 255));
        }

        public static int Hue(string s) { int h = 0; foreach (var c in s) h = (h * 31 + c) % 360; return h; }

        /// <summary>Schlichter dunkler Hintergrund fuer Spiele ohne Bild.</summary>
        public static Brush FallbackBrush(string name) =>
            Frozen(new LinearGradientBrush(Color.FromRgb(0x3A, 0x3A, 0x3A), Color.FromRgb(0x24, 0x24, 0x24), 90));

        /// <summary>Spielname unten links auf einer Kachel ohne Bild; skaliert mit der Kachel.</summary>
        public static UIElement FallbackLabel(string name)
        {
            var t = Text(name, 17, FontWeights.SemiBold, White(0.88));
            t.TextWrapping = TextWrapping.Wrap; t.Width = 128; t.MaxHeight = 88; t.TextTrimming = TextTrimming.CharacterEllipsis;
            var box = new Grid { Width = 156, Height = 156 };
            t.VerticalAlignment = VerticalAlignment.Bottom; t.HorizontalAlignment = HorizontalAlignment.Left; t.Margin = new Thickness(14);
            box.Children.Add(t);
            return new Viewbox { Child = box };
        }

        // Symbole: duenne Umrisse aus der Windows-Symbolschrift (Segoe Fluent Icons), wie sie auch die Konsole verwendet
        public const string IcSearch = "\uE721";
        public const string IcPower = "\uE7E8";
        public const string IcStar = "\uE734";
        public const string IcStarFull = "\uE735";
        public const string IcLock = "\uE72E";
        public const string IcDownload = "\uE896";
        public const string IcFolder = "\uE8B7";
        public const string IcMoon = "\uE708";
        public const string IcRestart = "\uE777";
        public const string IcMusic = "\uE8D6";
        public const string IcSound = "\uE767";
        public const string IcRefresh = "\uE72C";
        public const string IcExit = "\uF3B1";
        public const string IcGear = "\uE713";
        public const string IcPalette = "\uE790";
        public const string IcHome = "\uE80F";
        public const string IcUser = "\uE77B";
        public const string IcBag = "\uE719";
        public const string IcImage = "\uE91B";
        public const string IcBell = "\uEA8F";
        public const string IcFriends = "\uE716";
        public const string IcCamera = "\uE722";
        public const string IcGamepad = "\uE7FC";
        public const string IcAccess = "\uE776";
        public const string IcStorage = "\uEDA2";
        public const string IcScreen = "\uE7F4";
        public const string IcPlus = "\uE710";
        public const string IcLibrary = "\uE8F1";
        public const string IcBrush = "\uE771";
        public const string IcGrid = "\uE8A9";
        public const string IcHistory = "\uE81C";
        public const string IcWifi = "\uE701";
        public const string IcInfo = "\uE946";
        public const string IcMore = "\uE712";
        public const string IcPlay = "\uE768";
        public const string IcTag = "\uE8EC";
        public const string IcHeart = "\uEB51";
        public const string IcCart = "\uE7BF";
        public const string IcCalendar = "\uE787";
        public const string IcSort = "\uE8CB";
        public const string IcApps = "\uE74C";
        public const string IcOpen = "\uE8A7";
        public const string IcBolt = "\uE945";
        public const string IcStack = "\uE81E";
        public const string IcList = "\uE8FD";
        /// <summary>Pokal als Umriss (gibt es in der Schrift nicht): "!" davor heisst zeichnen statt fuellen.</summary>
        public const string IcTrophy = "!M7 3H17V10A5 5 0 0 1 7 10ZM7 5H3.5V7A3.5 3.5 0 0 0 7 10.500M17 5H20.5V7A3.5 3.5 0 0 1 17 10.500M12 15V19M8 21H16M9.500 21A2.500 2 0 0 1 14.500 21";
    }
}
