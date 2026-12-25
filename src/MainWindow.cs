using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Konsole
{
    public sealed partial class MainWindow : Window
    {
        // Entwurfsflaeche 1920x1080, wird per Viewbox auf jeden Bildschirm skaliert.
        const double W = 1920, H = 1080, G = 88;
        const double Gap = 24, LabelW = 400, ColGap = 30, RowGap = 26, GridTop = 130;
        // Groessen haengen von der Einstellung "Symbolgroesse" ab
        double T = 150, Big = 232, Cell = 188, CellH = 250;
        int Cols = 8;
        Settings S => st.Settings;
        StackPanel actionsPanel;
        ScaleTransform homeScale, moreScale; TranslateTransform homeShift;
        Ellipse avatarRing; StackPanel battery, batteryFill; int shownBattery = -2;

        static CultureInfo De => CultureInfo.CurrentCulture;   // folgt der eingestellten Sprache (siehe Lang.cs)
        /// <summary>Datumsformat passend zur Sprache.</summary>
        static string Fmt(string de, string en) => L.Code == "en" ? en : de;

        readonly Config cfg;
        AppState st;                       // Daten des angemeldeten Profils (Gast: wird nicht gespeichert)
        ProfileStore profiles;
        ProfileInfo currentProfile;        // null = Gast
        readonly Audio audio = new();
        readonly Gamepad pad = new();
        readonly Stopwatch clock = Stopwatch.StartNew();
        List<Item> items = new();

        enum Screen { Intro, PressAny, Profile, Home, Library, Settings, Gallery, ProfileView, Store, Friends }
        enum Zone { Top, Row, Cards, Groups, Actions, Detail }
        Screen screen = Screen.Intro;
        Zone zone = Zone.Row;
        int Sel, topIdx = 1, actIdx;
        bool padMode, ccOpen, dialogOpen, launchOpen, launchedAway;

        // ---------------------------------------------------------- Ebenen
        Grid root, stage;
        Border sink;
        Grid bgHost;
        Image bgA, bgB;
        bool bgAFront = true;
        ScaleTransform kenScale, zoomScale;
        BlurEffect bgBlur;
        Rectangle dim;
        Canvas particleLayer;
        readonly List<Particle> particles = new();
        Grid introLayer, profileLayer, ccLayer, dialogLayer, launchLayer;
        Canvas home, library;
        StackPanel hints;
        TextBlock clockText;
        Border toast, toastIcon; TextBlock toastText, toastHint; TranslateTransform toastShift;
        DispatcherTimer toastTimer, bgTimer, launchTimer;

        // Startseite
        readonly Border[] topIcons = new Border[5];
        readonly List<(Ellipse fill, TextBlock letter)> avatarParts = new();
        StackPanel topRight;
        Canvas rowCanvas;
        readonly List<RowTile> rowTiles = new();
        TextBlock heroTitle, heroMeta;
        int infoToken, bgToken;

        // Bibliothek
        TextBlock libCount;
        StackPanel chipPanel;
        readonly List<(RailItem b, string key, string label)> chips = new(); TextBlock libTitle;
        Border searchBox; TextBox search; TextBlock searchHint;
        Canvas gridPanel; TranslateTransform gridShift;
        readonly List<LibTile> libTiles = new();
        string filter = "all"; bool sortRecent;
        bool libHead; int headIdx, gridIdx;

        // Guide, Dialog, Start
        TextBlock dlgTitle, dlgText; StackPanel dlgButtons;
        readonly List<(Border b, TextBlock t, Action act)> dlgBtns = new();
        int dlgIdx;
        Image launchLogo; TextBlock launchTitle;
        Item launchedItem;

        sealed class RowTile { public Grid Root; public Border Ring, Name; public Item Item; public bool IsLibrary; public ScaleTransform Scale; public TranslateTransform Shift; }
        sealed class LibTile { public Grid Root; public Border Ring; public ScaleTransform Scale; public Border Name; public Item Item; }
        sealed class Particle { public Ellipse E; public double X, Y, Vx, Vy, A, Tw; }

        public MainWindow()
        {
            cfg = Config.Load();
            try { if (Display.Current() is { } mode && mode.Hz > 60) U.Fps = Math.Min(144, mode.Hz); } catch { }
            // Grafik-Stufe ins Protokoll: 2 = Grafikkarte, 0 = Software (dann ist alles langsam, z. B. ueber Remotedesktop)
            Log.Write($"Grafik: Stufe {RenderCapability.Tier >> 16}, {U.Fps} Hz");
            // Bis zur Anmeldung gelten Standardwerte, danach die Einstellungen des gewaehlten Profils
            profiles = Demo.On ? Demo.Profiles() : ProfileStore.Load();
            L.Set(profiles.Language ?? "de");   // vor dem Aufbau der Oberflaeche
            U.TextScale = profiles.TextSize switch { "large" => 1.12, "xl" => 1.25, _ => 1 };
            U.HighContrast = profiles.HighContrast;
            st = AppState.Guest();
            ApplyAudioSettings();
            ApplySizeSettings();
            U.Speed = S.ReduceMotion ? 0.05 : 1;

            Title = "Monolith";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            if (Offscreen)
            {
                // Fotomodus: weit ausserhalb des Bildschirms, ohne Fokus und ohne Taskleiste
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = -30000; Top = -30000; Width = 1920; Height = 1080; ShowActivated = false; ShowInTaskbar = false;
            }
            else WindowState = WindowState.Maximized;
            Background = Brushes.Black;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);

            BuildLayers();
            Content = root;

            // Bibliothek erst im Hintergrund einlesen, damit das Fenster sofort schwarz erscheint (wie eine Konsole)

            Loaded += (_, _) => { if (Environment.GetCommandLineArgs().Contains("--timing")) Log.Write($"Timing: Fenster geladen {Program.SinceProcessStart:0} ms"); Start(); };
            // Startbild erst schliessen, wenn das Fenster wirklich gezeichnet ist (kein Aufblitzen des Desktops)
            ContentRendered += (_, _) => Program.CloseSplash();
            PreviewKeyDown += OnKey;
            MouseMove += (_, _) => SetPadMode(false);
            Activated += (_, _) =>
            {
                audio.SetPaused(false);
                ResumeRendering();
                if (launchOpen && launchedAway) Delay(350, HideLaunch);
            };
            Deactivated += (_, _) =>
            {
                audio.SetPaused(true);
                StopTrailer();
                if (launchOpen) launchedAway = true;
                // laeuft ein Spiel o. ae. im Vordergrund: nichts mehr zeichnen, nur noch den Controller abfragen
                Delay(1500, () => { if (!IsActive && !Offscreen) PauseRendering(); });
            };
            Closing += (_, _) => audio.Dispose();
            pad.Pressed += b => { SetPadMode(true); OnBtn(b); };
            pad.Capture += () => { if (resting) ExitRest(); else TakeScreenshot(); };
            pad.Clip += TakeClip;
            pad.PressedInBackground += SteamDialogButton;   // Steams Installationsfenster mit dem Controller bedienen
            pad.GuideInBackground += () =>
            {
                // wie die PS-Taste: Home-Menue ueber das Spiel holen, das Spiel rueckt nach hinten
                if (!S.HomeInGame) return;
                HomeFromGame();
            };
            audio.Played += Haptic;
            // Zwischenspeicher in der echten Bildschirmaufloesung, damit es auf 4K / mit Skalierung scharf bleibt
            SizeChanged += (_, _) => UpdateCacheScale();
            DpiChanged += (_, _) => UpdateCacheScale();
            // eigener Takt statt CompositionTarget.Rendering: WPF muss so nicht bei jedem Bildschirmbild neu zeichnen
            frameTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
            frameTimer.Tick += OnFrame;
            frameTimer.Start();
        }

        // ================================================================ Aufbau

        void BuildLayers()
        {
            root = new Grid();

            // Hintergrund: Standardverlauf, darueber zwei Bilder zum Ueberblenden
            bgHost = new Grid { RenderTransformOrigin = new Point(0.5, 0.4) };
            bgA = new Image { Stretch = Stretch.UniformToFill, Opacity = 0, VerticalAlignment = VerticalAlignment.Top };
            bgB = new Image { Stretch = Stretch.UniformToFill, Opacity = 0, VerticalAlignment = VerticalAlignment.Top };
            bgHost.Children.Add(BuildTheme());
            bgHost.Children.Add(bgA); bgHost.Children.Add(bgB);
            kenScale = new ScaleTransform(1, 1); zoomScale = new ScaleTransform(1, 1);
            var tg = new TransformGroup(); tg.Children.Add(kenScale); tg.Children.Add(zoomScale);
            bgHost.RenderTransform = tg;
            bgBlur = new BlurEffect { Radius = 0, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance };
            bgHost.Effect = bgBlur;
            // als fertiges Bild zwischenspeichern: der langsame Zoom skaliert dann nur noch auf der Grafikkarte
            bgHost.CacheMode = new BitmapCache { RenderAtScale = 1, SnapsToDevicePixels = false };
            bgHost.ClipToBounds = true;   // breite Titelbilder ragen sonst ueber den Rand und verschieben den Zwischenspeicher
            root.Children.Add(bgHost);
            BuildSoftLayer();
            root.Children.Add(new Grid { ClipToBounds = true, IsHitTestVisible = false, Children = { bgSoft } });

            // Abdunkelung wie auf der Konsole: oben, unten und links dunkler
            var vShade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            vShade.GradientStops.Add(new GradientStop(Color.FromArgb(185, 6, 6, 6), 0));
            vShade.GradientStops.Add(new GradientStop(Color.FromArgb(25, 6, 6, 6), 0.24));
            vShade.GradientStops.Add(new GradientStop(Color.FromArgb(0, 6, 6, 6), 0.42));
            vShade.GradientStops.Add(new GradientStop(Color.FromArgb(150, 6, 6, 6), 0.7));
            vShade.GradientStops.Add(new GradientStop(Color.FromArgb(245, 6, 6, 6), 1));
            var hShade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            hShade.GradientStops.Add(new GradientStop(Color.FromArgb(200, 6, 6, 6), 0));
            hShade.GradientStops.Add(new GradientStop(Color.FromArgb(90, 6, 6, 6), 0.38));
            hShade.GradientStops.Add(new GradientStop(Color.FromArgb(0, 6, 6, 6), 0.66));
            root.Children.Add(new Rectangle { Fill = U.Frozen(vShade) });
            root.Children.Add(new Rectangle { Fill = U.Frozen(hShade) });
            // Akzentfarbe aus dem Spielbild: weicher farbiger Schein von unten links, wechselt mit dem Spiel
            accentStop = new GradientStop(Color.FromArgb(0, 0, 0, 0), 0);
            var glow = new RadialGradientBrush { Center = new Point(0.15, 1.05), GradientOrigin = new Point(0.15, 1.05), RadiusX = 0.85, RadiusY = 0.95 };
            glow.GradientStops.Add(accentStop);
            glow.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 1));
            root.Children.Add(new Rectangle { Fill = glow, IsHitTestVisible = false });
            dim = new Rectangle { Fill = U.Black(1), Opacity = 0, IsHitTestVisible = false };
            root.Children.Add(dim);

            particleLayer = new Canvas { IsHitTestVisible = false, Opacity = 0.75 };
            root.Children.Add(particleLayer);

            sink = new Border { Focusable = true, FocusVisualStyle = null, Width = 0, Height = 0 };
            root.Children.Add(sink);
            stage = new Grid { Width = W, Height = H, ClipToBounds = false };
            root.Children.Add(new Viewbox { Stretch = Stretch.Uniform, Child = stage });

            BuildHome();
            BuildLibrary();
            BuildSettings();
            BuildGallery();
            BuildProfileView();
            BuildTopRight();
            BuildProfile();
            BuildCc();
            BuildDialog();
            BuildLaunch();
            BuildToast();
            hints = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, G, 30),
            };
            stage.Children.Add(hints);

            BuildIntro();
            BuildSaver();
        }

        Border Circle(double size, string icon, double iconSize, out SolidColorBrush bg, out SolidColorBrush fg, out ScaleTransform scale)
        {
            bg = new SolidColorBrush(Color.FromArgb(0, 255, 255, 255));
            fg = new SolidColorBrush(Color.FromArgb(160, 255, 255, 255));
            scale = new ScaleTransform(1, 1);
            return new Border
            {
                Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = bg,
                Child = U.Icon(icon, iconSize, fg), RenderTransform = scale, RenderTransformOrigin = new Point(0.5, 0.5),
                Cursor = Cursors.Hand,
            };
        }

        Grid Avatar(double size, double font)
        {
            var g = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
            var fill = new Ellipse { Fill = AvatarBrush() };
            g.Children.Add(fill);
            var t = U.Text(UserInitial, font, FontWeights.Normal);   // wird beim Anmelden aktualisiert
            t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center;
            t.Visibility = AvatarIsPhoto ? Visibility.Collapsed : Visibility.Visible;
            g.Children.Add(t);
            avatarParts.Add((fill, t));
            return g;
        }

        string UserName => currentProfile?.Name ?? "Gast";
        string UserInitial => string.IsNullOrWhiteSpace(UserName) ? "?" : UserName.Trim().Substring(0, 1).ToUpper(De);

        void ApplyAudioSettings()
        {
            audio.SfxVolume = S.SfxVolume / 100.0;
            audio.MusicVolume = S.MusicVolume / 100.0;
            audio.MusicStyle = S.Music;
        }

        void BuildDialog()
        {
            dialogLayer = new Grid { Visibility = Visibility.Collapsed, Background = U.Black(0.6) };
            var panel = new StackPanel();
            dlgTitle = U.Text("", 32, FontWeights.SemiBold);
            dlgText = U.Text("", 22, FontWeights.Normal, U.White(0.65));
            dlgText.TextWrapping = TextWrapping.Wrap; dlgText.Margin = new Thickness(0, 14, 0, 40); dlgText.LineHeight = 32;
            dlgButtons = new StackPanel { Orientation = Orientation.Horizontal };
            panel.Children.Add(dlgTitle); panel.Children.Add(dlgText); panel.Children.Add(dlgButtons);
            var box = new Border
            {
                Width = 860, Padding = new Thickness(44, 38, 44, 40), CornerRadius = R4,
                Background = CardBg, Child = panel,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Effect = new DropShadowEffect { BlurRadius = 80, ShadowDepth = 20, Opacity = 0.6 },
                RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 1),
            };
            dialogLayer.Children.Add(box);
            stage.Children.Add(dialogLayer);
        }

        void BuildLaunch()
        {
            launchLayer = new Grid { Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            var center = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            launchLogo = new Image { MaxWidth = 820, MaxHeight = 300, Stretch = Stretch.Uniform, Effect = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 6, Opacity = 0.6 } };
            launchTitle = U.Text("", 66, FontWeights.Normal);
            launchTitle.Effect = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 4, Opacity = 0.6 };
            center.Children.Add(launchLogo); center.Children.Add(launchTitle);
            launchLayer.Children.Add(center);

            var spin = new StackPanel
            {
                // mittig unten, damit es nicht mit den Tastenhinweisen (unten rechts) zusammenstoesst
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 150),
            };
            var arc = new Path
            {
                Data = Geometry.Parse("M 15,2 A 13,13 0 1 1 2,15"), Stroke = Brushes.White, StrokeThickness = 3,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Width = 32, Height = 32,
                RenderTransformOrigin = new Point(0.5, 0.5),
            };
            var rot = new RotateTransform();
            arc.RenderTransform = rot;
            rot.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(900)) { RepeatBehavior = RepeatBehavior.Forever });
            spin.Children.Add(arc);
            var t = U.Text("Wird gestartet", 22, FontWeights.Normal, U.White(0.7));
            t.Margin = new Thickness(16, 0, 0, 0); t.VerticalAlignment = VerticalAlignment.Center;
            spin.Children.Add(t);
            launchLayer.Children.Add(spin);
            stage.Children.Add(launchLayer);
        }

        void BuildToast()
        {
            toastText = U.Text("", 21, FontWeights.Normal);
            toastText.TextWrapping = TextWrapping.Wrap; toastText.VerticalAlignment = VerticalAlignment.Center; toastText.MaxWidth = 760;
            toastHint = U.Text("", 16, FontWeights.Normal, U.White(0.55));
            toastHint.Margin = new Thickness(0, 4, 0, 0); toastHint.Visibility = Visibility.Collapsed;
            var icon = toastIcon = new Border
            {
                Width = 56, Height = 56, CornerRadius = new CornerRadius(28), Margin = new Thickness(0, 0, 18, 0),
                Background = U.Fill, Child = U.Icon(U.IcBell, 22, Brushes.White),
            };
            toastShift = new TranslateTransform(0, 40);
            toast = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 96),
                Padding = new Thickness(9, 9, 34, 9), CornerRadius = new CornerRadius(38), Opacity = 0, IsHitTestVisible = false,
                Background = new SolidColorBrush(Color.FromArgb(240, 34, 34, 34)), RenderTransform = toastShift,
                Effect = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 10, Opacity = 0.5 },
                Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { toastText, toastHint } } } },
            };
            stage.Children.Add(toast);
            toastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2800) };
            toastTimer.Tick += (_, _) =>
            {
                toastTimer.Stop();
                U.To(toast, OpacityProperty, 0, 300, U.Soft);
                U.To(toastShift, TranslateTransform.YProperty, 40, 400);
            };
        }

        Border Glyph(string text, Color bg)
        {
            var t = U.Text(text, 15, FontWeights.Bold, U.Hex("#05070D"));
            t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center;
            return new Border
            {
                MinWidth = 30, Height = 28, Padding = new Thickness(8, 0, 8, 0), CornerRadius = new CornerRadius(14),
                Background = U.Frozen(new SolidColorBrush(bg)), Child = t, VerticalAlignment = VerticalAlignment.Center,
            };
        }

        // ================================================================ Ablauf

        void Start()
        {
            FocusSink();
            if (Demo.Walk) RunWalk();
            else if (Demo.On)
            {
                Delay(2500, () => { if (screen == Screen.Profile) Login(profiles.Profiles[0]); });
                if (Demo.ShotsDir != null) Delay(3500, RunDemoShots);
            }
            for (int i = 0; i < 46; i++) AddParticle(true);
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            t.Tick += (_, _) => TickClock();
            t.Start();
            TickClock();
            StartKenBurns();
            audio.Start();

            bgTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(170) };
            bgTimer.Tick += (_, _) => { bgTimer.Stop(); ApplyBackground(); };

            scanTask = System.Threading.Tasks.Task.Run(() => Library.Scan(cfg, st));
            ApplyTheme();
            StartDownloadWatch();
            StartControllerWatch();
            if (Environment.GetCommandLineArgs().Contains("--vibtest")) Delay(1500, RunVibrationTest);
            if (profiles.Intro || Demo.Walk) RunIntro();
            else { introLayer.Visibility = Visibility.Collapsed; bootView.Visibility = Visibility.Collapsed; bootWaves = true; ApplyTheme(); ShowProfile(false); }
        }

        void EnterHome()
        {
            if (screen != Screen.Profile) return;
            screen = Screen.Home;
            audio.Play("login");
            Delay(4000, RefreshFriends);   // Freunde im Hintergrund laden (Aktivitaeten, "spielt jetzt"-Meldungen)
            // ab jetzt wieder der gewaehlte Hintergrund statt der Start-Wellen
            bootWaves = false;
            ApplyTheme();
            var sc = (ScaleTransform)((TransformGroup)profileLayer.RenderTransform).Children[0];
            U.To(sc, ScaleTransform.ScaleXProperty, 1.1, 700, U.Soft);
            U.To(sc, ScaleTransform.ScaleYProperty, 1.1, 700, U.Soft);
            U.To(profileLayer, OpacityProperty, 0, 600, U.Soft, 0, null, () => profileLayer.Visibility = Visibility.Collapsed);

            home.Visibility = Visibility.Visible;
            pageOff = 0;
            topRight.Visibility = Visibility.Visible;
            var hs = homeScale;
            U.To(hs, ScaleTransform.ScaleXProperty, 1, 1100, U.Out, 300, 1.05);
            U.To(hs, ScaleTransform.ScaleYProperty, 1, 1100, U.Out, 300, 1.05);
            U.To(home, OpacityProperty, 1, 900, U.Soft, 300, 0);
            U.To(topRight, OpacityProperty, 1, 900, U.Soft, 500, 0);
            BlurBg(0, 1200, 200);
            U.To(dim, OpacityProperty, 0, 1200, U.Soft, 200);
            zone = Zone.Row;
            EnsureLibrary();
            BuildRow(false);
            Delay(2500, CheckTrophies);
        }

        // ================================================================ Startseite

        /// <summary>Inhalt einer Kachel ohne Cover: das echte Programm-Symbol, sonst der Name.</summary>
        static UIElement FallbackContent(Item it, bool withName)
        {
            var icon = it.Source == Source.App ? AppIcons.Get(it) : null;
            if (icon == null) return U.FallbackLabel(it.Name);
            var img = new Image
            {
                Source = icon, Stretch = Stretch.Uniform, Margin = new Thickness(withName ? 34 : 40),
                Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Opacity = 0.45 },
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            return new Viewbox { Child = new Grid { Width = 156, Height = 156, Children = { img } } };
        }

        static readonly Item StoreItem = new()
        {
            Id = "special:store", Name = "Store", Source = Source.App, LaunchUri = "https://store.steampowered.com/", Tint = "#1B2838",
        };

        /// <summary>Kachel in einer festen Farbe mit Symbol bzw. Namen (Store, Galerie, Streaming-Apps).</summary>
        static Border TintTile(Item it, double radius)
        {
            var c = (Color)ColorConverter.ConvertFromString(it.Tint);
            var bg = U.Frozen(new LinearGradientBrush(Color.FromRgb((byte)Math.Min(255, c.R + 40), (byte)Math.Min(255, c.G + 40), (byte)Math.Min(255, c.B + 40)), c, 60));
            UIElement content;
            if (it.Id == "special:store") content = new Viewbox { Margin = new Thickness(34), Child = U.Icon(U.IcBag, 24, Brushes.White) };
            else if (it.Id == "media:gallery") content = new Viewbox { Margin = new Thickness(34), Child = U.Icon(U.IcImage, 24, Brushes.White) };
            else
            {
                var t = U.Text(it.Name, 30, FontWeights.Bold);
                t.TextAlignment = TextAlignment.Center;
                content = new Viewbox { Margin = new Thickness(16), Child = t, StretchDirection = StretchDirection.DownOnly, VerticalAlignment = VerticalAlignment.Center };
            }
            return new Border { CornerRadius = new CornerRadius(radius), Background = bg, Child = content };
        }

        async void LoadArt(Border target, Item it, int decode)
        {
            var src = await TileArt(it, decode);
            if (src == null) return;
            target.Background = new ImageBrush(src) { Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Center };
            U.To(target, OpacityProperty, 1, 450, U.Soft);
        }

        static readonly Dictionary<string, Task<ImageSource>> tileArt = new();

        /// <summary>
        /// Quadratisches Spielsymbol wie auf einer Konsole: Titelbild als Hintergrund, darueber das Logo.
        /// Fehlt eins davon, das Steam-Cover. So wird kein Schriftzug abgeschnitten.
        /// </summary>
        Task<ImageSource> TileArt(Item it, int decode)
        {
            if (!tileArt.TryGetValue(it.Id, out var t)) tileArt[it.Id] = t = BuildTileArt(it, decode);
            return t;
        }

        async Task<ImageSource> BuildTileArt(Item it, int decode)
        {
            if (it.Source != Source.App)   // auch Epic/GOG/Xbox/...: Bilder ueber den Steam-Store, wenn es das Spiel dort gibt
            {
                // gross nur kurz laden, nach dem Zusammensetzen bleibt nur die kleine Kachel im Speicher
                var hero = await Art.GetOnce(it, "hero", S.HighResArt ? 1920 : 1400) as BitmapSource;
                var logo = await Art.GetOnce(it, "logo", 640) as BitmapSource;
                if (hero != null && logo != null)
                {
                    try { return ComposeTile(hero, logo, S.HighResArt ? 660 : 440); }
                    catch (Exception e) { Log.Write($"Kachel {it.Id}: {e.Message}"); }
                }
            }
            return await Art.Get(it, "capsule", Math.Max(decode, 400));
        }

        static ImageSource ComposeTile(BitmapSource hero, BitmapSource logo, double S)
        {
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                // Titelbild quadratisch zuschneiden (Mitte)
                double hw = hero.PixelWidth, hh = hero.PixelHeight;
                double scale = Math.Max(S / hw, S / hh);
                double w = hw * scale, h = hh * scale;
                dc.DrawImage(hero, new Rect((S - w) / 2, (S - h) / 2, w, h));
                // dezent abdunkeln, damit das Logo lesbar ist
                var shade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
                shade.GradientStops.Add(new GradientStop(Color.FromArgb(40, 0, 0, 0), 0));
                shade.GradientStops.Add(new GradientStop(Color.FromArgb(150, 0, 0, 0), 1));
                shade.Freeze();
                dc.DrawRectangle(shade, null, new Rect(0, 0, S, S));
                // Logo mittig, mit Rand
                double maxW = S * 0.78, maxH = S * 0.42;
                double lw = logo.PixelWidth, lh = logo.PixelHeight;
                double ls = Math.Min(maxW / lw, maxH / lh);
                double dw = lw * ls, dh = lh * ls;
                dc.DrawImage(logo, new Rect((S - dw) / 2, S * 0.56 - dh / 2, dw, dh));
            }
            var rtb = new RenderTargetBitmap((int)S, (int)S, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }

        static string Size(long bytes) => bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.#} GB" : $"{bytes / (double)(1L << 20):0} MB";

        static void ColorTo(SolidColorBrush b, Color c, double ms) =>
            b.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(c, TimeSpan.FromMilliseconds(ms)) { EasingFunction = U.Soft });

        // ---------------------------------------------------------------- laufendes Spiel

        string runningId;
        bool IsRunning(Item it) => it != null && (it.Source == Source.Steam && it.AppId == runningId || it == SuspendedApp);
        Item RunningItem => runningId == null ? null : items.FirstOrDefault(i => i.Source == Source.Steam && i.AppId == runningId);

        void CheckRunning()
        {
            var id = Running.SteamAppId();
            if (id == runningId) return;
            var ended = runningId;
            runningId = id;
            if (id == null) { gameShot = gameShotBlur = null; gameShotId = null; }   // Spiel zu: Standbild weg
            // Spiel beendet, das ueber die Konsole lief: wie eine Konsole automatisch zurueck ins Menue
            if (id == null && ended != null && S.ReturnAfterGame && !IsActive && launchedItem?.AppId == ended)
            {
                Log.Write($"Spiel {ended} beendet, zurück zu Monolith");
                Delay(1200, BringToFront);
            }
            if (screen == Screen.Home && !launchOpen) BuildRow(false, SelItem?.Id);
        }

        /// <summary>Konsole sichtbar machen und in den Vordergrund holen.</summary>
        public void BringToFront()
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Maximized;
            Show();
            Running.ForceForeground(new System.Windows.Interop.WindowInteropHelper(this).Handle);
            Activate();
        }

        void ResumeGame(Item it)
        {
            if (it != null && it == SuspendedApp) { ResumeBrowser(); return; }
            ResumeGameAnimated(it);
        }

        // ================================================================ Hintergrund

        void ScheduleBackground() { bgTimer?.Stop(); bgTimer?.Start(); }

        Item BackgroundItem()
        {
            if (screen == Screen.Library) return null;
            if (launchOpen) return launchedItem;
            return SelItem;
        }

        GradientStop accentStop;

        void SetAccent(Color? c)
        {
            var to = c is Color v ? Color.FromArgb(120, v.R, v.G, v.B) : Color.FromArgb(0, 0, 0, 0);
            accentStop.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(to, TimeSpan.FromMilliseconds(1100)) { EasingFunction = U.Soft });
        }

        async void ApplyBackground()
        {
            int token = ++bgToken;
            var bi = BackgroundItem();
            ScheduleTrailer(screen == Screen.Home && !launchOpen ? bi : null);
            var it = !bootWaves && (S.Background == "hero" || launchOpen || bi == SuspendedApp || HasGameShot(bi)) ? bi : null;
            // pausierte App bzw. laufendes Spiel: das letzte Bild steht weich hinter dem Menue, wie auf der Konsole
            ImageSource src = it != null && it == SuspendedApp && browserShot != null ? browserShotBlur ?? browserShot
                            : HasGameShot(it) ? gameShotBlur ?? gameShot
                            : it != null && it.Source != Source.App ? (S.HighResArt ? await Art.Get(it, "hero2x", 3840) : null) ?? await Art.Get(it, "hero", 1920) : null;
            if (token != bgToken) return;
            SetAccent(src != null && S.AccentFromArt ? U.DominantColor(src) : null);
            var front = bgAFront ? bgA : bgB;
            var back = bgAFront ? bgB : bgA;
            if (src != null && front.Source == src)
            {
                // gleiches Bild, aber evtl. ausgeblendet (z. B. nach "Wellen"): sofort wieder einblenden
                U.To(front, OpacityProperty, 1, 700, U.Soft);
                return;
            }
            if (src == null)
            {
                U.To(bgA, OpacityProperty, 0, 900, U.Soft);
                U.To(bgB, OpacityProperty, 0, 900, U.Soft);
                UpdateSoftAfterBackground(null);
                return;
            }
            back.Source = src;
            Panel.SetZIndex(back, 2); Panel.SetZIndex(front, 1);
            U.To(back, OpacityProperty, 1, 900, U.Soft, 0, 0);
            U.To(front, OpacityProperty, 0, 1200, U.Soft);
            bgAFront = !bgAFront;
            UpdateSoftAfterBackground(src);
        }

        // ================================================================ Bibliothek

        void OpenLibrary(bool focusSearch)
        {
            if (screen != Screen.Home) return;
            EnterPage(Screen.Library, library);
            RenderChips();
            libHead = false;   // Fokus bleibt auf dem zuletzt gewaehlten Spiel (wie auf der Konsole)
            RenderGrid();
            EnsureVisible(gridIdx / Math.Max(1, Cols));
            if (focusSearch) { libHead = true; headIdx = chips.Count; Keyboard.Focus(search); }
            UpdateLibFocus();
        }

        void CloseLibrary()
        {
            if (screen != Screen.Library) return;
            FocusSink();
            LeavePage(Screen.Library, library);
        }

        void RenderGrid()
        {
            gridPanel.Children.Clear(); libTiles.Clear();
            var q = search.Text.Trim();
            IEnumerable<Item> list = items.Where(i =>
                (filter == "all" ? true : filter == "fav" ? i.Favorite :
                 filter.StartsWith("col:") ? st.Collections.TryGetValue(filter[4..], out var col) && col.Contains(i.Id) :
                 filter.StartsWith("src:") ? i.Source.ToString() == filter[4..] :
                 filter == "steam" ? i.Source == Source.Steam : filter == "epic" ? i.Source == Source.Epic :
                 filter == "gog" ? i.Source == Source.Gog : i.Source == Source.App)
                && !i.Media
                && (q.Length == 0 || i.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)));
            if (sortRecent) list = list.OrderByDescending(i => i.LastPlayed).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase);
            var arr = list.ToList();
            libCount.Text = arr.Count == 1 ? "1 Titel" : $"{arr.Count} Titel";
            libTitle.Text = q.Length > 0 ? "Suche" : chips.FirstOrDefault(c => c.key == filter).label ?? "Alle";
            for (int i = 0; i < arr.Count; i++) libTiles.Add(MakeLibTile(arr[i], i));
            if (arr.Count == 0)
            {
                var e = U.Text(q.Length > 0 ? $"Nichts gefunden für „{q}“." : "Hier ist noch nichts.", 24, FontWeights.Normal, U.White(0.6));
                U.Place(e, 0, 20);
                gridPanel.Children.Add(e);
            }
            gridIdx = Math.Clamp(gridIdx, 0, Math.Max(0, libTiles.Count - 1));
            gridShift.BeginAnimation(TranslateTransform.YProperty, null);
            gridShift.Y = 0;
        }

        // ================================================================ Dialog

        void Confirm(string title, string text, string ok, Action onOk, string cancel = "Abbrechen", Action onCancel = null)
        {
            if (ccOpen) CloseCc();
            dialogOpen = true;
            dlgTitle.Text = title; dlgText.Text = text;
            dlgButtons.Children.Clear(); dlgBtns.Clear();
            void Add(string label, Action act)
            {
                var t = U.Text(label, 22, FontWeights.SemiBold);
                t.HorizontalAlignment = HorizontalAlignment.Center;
                var b = new Border
                {
                    MinWidth = 250, Height = 62, CornerRadius = R4, Margin = new Thickness(0, 0, 16, 0), Padding = new Thickness(24, 0, 24, 2), Child = t,
                    Background = TileBg, BorderThickness = new Thickness(4), BorderBrush = Brushes.Transparent, Cursor = Cursors.Hand,
                };
                t.VerticalAlignment = VerticalAlignment.Center;
                int idx = dlgBtns.Count;
                b.MouseLeftButtonUp += (_, _) => { dlgIdx = idx; DialogInput(Btn.A); };
                dlgBtns.Add((b, t, act));
                dlgButtons.Children.Add(b);
            }
            Add(ok, () => { CloseDialog(); onOk(); });
            Add(cancel, () => { CloseDialog(); onCancel?.Invoke(); });
            dlgIdx = 1;
            dialogLayer.Visibility = Visibility.Visible;
            U.To(dialogLayer, OpacityProperty, 1, 250, U.Soft, 0, 0);
            var box = (Border)dialogLayer.Children[0];
            var sc = (ScaleTransform)box.RenderTransform;
            U.To(sc, ScaleTransform.ScaleXProperty, 1, 240, U.Out, 0, 0.97);
            U.To(sc, ScaleTransform.ScaleYProperty, 1, 240, U.Out, 0, 0.97);
            UpdateDialogFocus();
            RefreshFocus();
        }

        void CloseDialog()
        {
            dialogOpen = false;
            U.To(dialogLayer, OpacityProperty, 0, 220, U.Soft, 0, null, () => { if (!dialogOpen) dialogLayer.Visibility = Visibility.Collapsed; });
            RefreshFocus();
        }

        void UpdateDialogFocus()
        {
            for (int i = 0; i < dlgBtns.Count; i++)
            {
                bool f = i == dlgIdx;
                StyleTile(dlgBtns[i].b, f);
            }
            UpdateHints();
        }

        void DialogInput(Btn b)
        {
            if (b == Btn.B) { audio.Play("back"); CloseDialog(); return; }
            if (b is Btn.Up or Btn.Down or Btn.Left or Btn.Right)
            {
                int n = Math.Clamp(dlgIdx + (b is Btn.Up or Btn.Left ? -1 : 1), 0, Math.Max(0, dlgBtns.Count - 1));
                if (n == dlgIdx) audio.Play("edge"); else { dlgIdx = n; audio.Play("move"); UpdateDialogFocus(); }
            }
            else if (b == Btn.A) { audio.Play("select"); dlgBtns[dlgIdx].act(); }
        }

        // ================================================================ Spiele starten, Favoriten

        double launchGuardUntil;   // direkt nach der Anmeldung startet ein nachgezogener Tastendruck kein Spiel

        void Launch(Item it)
        {
            if (Demo.On) { ShowToast("Demo mode: games don't start here."); return; }
            if (it == null || launchOpen) return;
            if (clock.Elapsed.TotalSeconds < launchGuardUntil) return;
            if (it == SuspendedApp) { ResumeBrowser(); return; }
            if (it == StoreItem) { OpenStore(); return; }   // eigener Store-Bildschirm wie auf der Konsole
            // wie auf der Konsole: nur ein Spiel zur Zeit
            var other = RunningItem;
            if (it.Source != Source.App && other != null && other != it)
            {
                Confirm("Spiel wechseln", $"„{other.Name}“ läuft noch. Nicht gespeicherter Fortschritt geht verloren. „{other.Name}“ schließen und „{it.Name}“ starten?",
                    "Schließen und starten", () => SwitchGame(other, it));
                return;
            }
            if (it.LaunchUri == "konsole:gallery") { audio.Play("select"); OpenGallery(); return; }
            if (IsWebUrl(it.LaunchUri) && !NeedsExternalBrowser(it.LaunchUri))
            {
                // Webseiten oeffnen im eingebauten Browser, ohne externes Fenster
                audio.Play("select");
                it.LastPlayed = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                st.LastPlayed[it.Id] = it.LastPlayed; st.Save();
                OpenBrowser(it.LaunchUri, it.Name, it.Id == "media:youtube", it);
                return;
            }
            try { Library.Launch(it); }
            catch (Exception e)
            {
                Log.Write($"Start {it.Id}: {e.Message}");
                audio.Play("edge");
                ShowToast($"„{it.Name}“ konnte nicht gestartet werden.");
                return;
            }
            it.LastPlayed = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            st.LastPlayed[it.Id] = it.LastPlayed;
            if (it.Source != Source.App)
            {
                st.Stats.Launches++;
                if (DateTime.Now.Hour < 4) st.Stats.NightOwl = true;
            }
            st.Save();
            if (S.TriggerHaptics && pad.HasWgi && S.Vibration) TriggerWave(true); else Rumble(0.7, 0.35);
            Notify($"„{it.Name}“ wird gestartet", false);
            Delay(1500, CheckTrophies);

            launchOpen = true; launchedAway = false; launchedItem = it;
            audio.Play("launch");
            launchTitle.Text = it.Name; launchTitle.Visibility = Visibility.Visible;
            launchLogo.Source = null; launchLogo.Visibility = Visibility.Collapsed;
            LoadLaunchLogo(it);
            launchLayer.Visibility = Visibility.Visible;
            U.To(launchLayer, OpacityProperty, 1, 900, U.Soft, 250, 0);
            var cur = screen == Screen.Library ? (UIElement)library : home;
            U.To(cur, OpacityProperty, 0, 500, U.Soft);
            U.To(topRight, OpacityProperty, 0, 500, U.Soft);
            U.To(zoomScale, ScaleTransform.ScaleXProperty, 1.16, 1800, U.Out);
            U.To(zoomScale, ScaleTransform.ScaleYProperty, 1.16, 1800, U.Out);
            BlurBg(0, 600);
            U.To(dim, OpacityProperty, 0.1, 600, U.Soft);
            if (it.Source == Source.Steam)
            {
                // Titelbild sofort zeigen, auch in der Bibliothek
                bgToken++;
                _ = ShowHeroNow(it);
            }
            launchTimer?.Stop();
            launchTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(14) };
            launchTimer.Tick += (_, _) => HideLaunch();
            launchTimer.Start();
            UpdateHints();
        }

        async System.Threading.Tasks.Task ShowHeroNow(Item it)
        {
            var src = await Art.Get(it, "hero", 1920);
            if (src == null) return;
            var front = bgAFront ? bgA : bgB;
            if (front.Source == src) return;
            var back = bgAFront ? bgB : bgA;
            back.Source = src;
            Panel.SetZIndex(back, 2); Panel.SetZIndex(front, 1);
            U.To(back, OpacityProperty, 1, 700, U.Soft, 0, 0);
            U.To(front, OpacityProperty, 0, 900, U.Soft);
            bgAFront = !bgAFront;
        }

        async void LoadLaunchLogo(Item it)
        {
            var src = await Art.Get(it, "logo", 0);
            if (src == null || launchedItem != it) return;
            launchLogo.Source = src; launchLogo.Visibility = Visibility.Visible; launchTitle.Visibility = Visibility.Collapsed;
        }

        void HideLaunch()
        {
            if (!launchOpen) return;
            launchOpen = false;
            launchTimer?.Stop();
            U.To(launchLayer, OpacityProperty, 0, 500, U.Soft, 0, null, () => { if (!launchOpen) launchLayer.Visibility = Visibility.Collapsed; });
            U.To(zoomScale, ScaleTransform.ScaleXProperty, 1, 900, U.Out);
            U.To(zoomScale, ScaleTransform.ScaleYProperty, 1, 900, U.Out);
            U.To(topRight, OpacityProperty, 1, 600, U.Soft);
            if (screen == Screen.Library)
            {
                U.To(library, OpacityProperty, 1, 600, U.Soft);
                BlurBg(42, 700);
                U.To(dim, OpacityProperty, 0.35, 700, U.Soft);
                RenderGrid(); UpdateLibFocus();
            }
            else
            {
                U.To(home, OpacityProperty, 1, 600, U.Soft);
                U.To(dim, OpacityProperty, 0, 700, U.Soft);
                zone = Zone.Row;
                BuildRow(true, launchedItem?.Id);
            }
        }

        void ToggleFavorite(Item it)
        {
            if (it == null) return;
            it.Favorite = !it.Favorite;
            if (it.Favorite) st.Favorites.Add(it.Id); else st.Favorites.Remove(it.Id);
            st.Save();
            audio.Play("select");
            ShowToast(it.Favorite ? $"„{it.Name}“ zu Favoriten hinzugefügt" : $"„{it.Name}“ aus Favoriten entfernt");
            if (screen == Screen.Library)
            {
                int keep = gridIdx;
                RenderChips(); RenderGrid(); gridIdx = Math.Min(keep, libTiles.Count - 1);
                foreach (var t in libTiles) { t.Root.BeginAnimation(OpacityProperty, null); t.Root.Opacity = 1; }
                UpdateLibFocus();
            }
            else { UpdateInfo(); UpdateHomeFocus(); }
        }

        void Rescan()
        {
            ShowToast("Suche nach Spielen …");
            EnsureLibrary();
            items = Library.Scan(cfg, st);
            tileArt.Clear();
            ShowToast($"{items.Count(i => i.Source != Source.App)} Spiele gefunden");
            if (screen == Screen.Library) { RenderChips(); RenderGrid(); UpdateLibFocus(); }
            else BuildRow(true, SelItem?.Id);
        }

        void ShowToast(string text) => Notify(text, true);

        /// <summary>Benachrichtigung: landet immer im Benachrichtigungscenter, wird bei Bedarf oben rechts eingeblendet.</summary>
        /// <summary>Benachrichtigung mit Bild (Profilbild, Spielbild) und einer kleinen Zeile darunter, was man tun kann.</summary>
        void NotifyRich(string text, bool show, string imageUrl, string hint, bool round)
        {
            Notify(text, show);
            if (!show || !S.Notifications) return;
            if (imageUrl != null)
            {
                toastIcon.Child = null;
                toastIcon.Width = round ? 56 : 100;
                toastIcon.CornerRadius = new CornerRadius(28);
                toastIcon.Background = U.Shimmer;
                LoadStoreImage(toastIcon, imageUrl, 180);
            }
            toastHint.Text = hint ?? "";
            toastHint.Visibility = hint == null ? Visibility.Collapsed : Visibility.Visible;
        }

        void Notify(string text, bool show, string sound = "toast")
        {
            notifications.Insert(0, (DateTime.Now, text));
            if (notifications.Count > 30) notifications.RemoveAt(30);
            if (!show || !S.Notifications) return;
            toastText.Text = text;
            toastIcon.Width = 56;
            toastHint.Visibility = Visibility.Collapsed;
            // Symbol passend zum Inhalt statt immer gleich
            var icon = sound == "trophy" ? U.IcTrophy : text.StartsWith("Screenshot") ? U.IcCamera
                : text.Contains("Controller") || text.StartsWith("Vibrationstest") ? U.IcGamepad : U.IcBell;
            toastIcon.Background = U.Fill;
            toastIcon.Child = U.Icon(icon, 26, Brushes.White);
            toastIcon.CornerRadius = new CornerRadius(28);
            audio.Play(sound);
            U.To(toast, OpacityProperty, 1, 300, U.Soft);
            U.To(toastShift, TranslateTransform.YProperty, 0, 550, U.Out);
            toastTimer.Stop(); toastTimer.Start();
        }

        // ================================================================ Eingabe

        void OnBtn(Btn b)
        {
            lastInput = clock.Elapsed.TotalSeconds;
            lastDir = b;
            if (resting) { ExitRest(); return; }   // jede Taste weckt aus dem Ruhemodus
            if (saverOn) { HideSaver(); return; }
            if (screen == Screen.Intro) { SkipIntro(); return; }
            if (screen == Screen.PressAny) { LeavePressAny(); return; }
            if (passOpen) { PasscodeInput(b); return; }   // jede Taste kann Teil des Passcodes sein
            if (browserOpen && !entryOpen) { BrowserInput(b); return; }
            if (b == Btn.Guide && screen != Screen.Profile)
            {
                // Guide-Taste wie die PS-Taste: Guide auf/zu
                if (launchOpen) HideLaunch();
                if (dialogOpen || popupOpen || oskOpen) return;
                if (ccOpen) CloseCc(); else OpenCc();
                return;
            }
            if (launchOpen) { if (b == Btn.B) { audio.Play("back"); HideLaunch(); } return; }
            if (entryOpen) { EntryInput(b); return; }
            if (dialogOpen) { DialogInput(b); return; }
            if (oskOpen) { OskInput(b); return; }
            if (viewerOpen) { ViewerInput(b); return; }
            if (popupOpen) { PopupInput(b); return; }
            if (ccOpen) { CcInput(b); return; }
            if (screen == Screen.Profile) { ProfileInput(b); return; }
            if (b == Btn.Start) { if (!TileMenu()) OpenCc(); return; }
            if (screen == Screen.Home) HomeInput(b);
            else if (screen == Screen.Library) LibInput(b);
            else if (screen == Screen.Settings) SettingsInput(b);
            else if (screen == Screen.Gallery) GalleryInput(b);
            else if (screen == Screen.Friends) FriendsInput(b);
            else if (screen == Screen.ProfileView) ProfileViewInput(b);
            else if (screen == Screen.Store) StoreInput(b);
        }

        void RefreshFocus()
        {
            if (screen == Screen.Home) UpdateHomeFocus();
            else if (screen == Screen.Library) UpdateLibFocus();
            else if (screen == Screen.Settings) UpdateSettingsFocus();
            else if (screen == Screen.Gallery) UpdateGalleryFocus();
            else if (screen == Screen.Friends) UpdateFriendsFocus();
            else if (screen == Screen.Store) UpdateStoreFocus();
            else if (screen == Screen.ProfileView) UpdateProfileViewFocus();
            if (ccOpen) UpdateCcFocus();
            UpdateHints();
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            if (resting) { e.Handled = true; ExitRest(); return; }
            if (browserOpen && !entryOpen)
            {
                // Tastatur gehoert der Webseite, der Controller wird extra behandelt. Strg+W schliesst.
                if (e.Key == Key.W && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; audio.Play("back"); CloseBrowser(); }
                else if (e.Key == Key.System && e.SystemKey == Key.Home) { e.Handled = true; SuspendBrowser(); }   // Alt+Pos1 = Home-Taste
                else web?.Focus();
                return;
            }
            SetPadMode(false);
            lastInput = clock.Elapsed.TotalSeconds;
            if (saverOn) { e.Handled = true; HideSaver(); return; }
            if (screen is Screen.PressAny or Screen.Intro && !(e.Key == Key.System && e.SystemKey == Key.F4)) { e.Handled = true; if (screen == Screen.Intro) SkipIntro(); else LeavePressAny(); return; }
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.F4 && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) return;   // Alt+F4 schliesst
            if (passOpen) { if (PasscodeKey(key)) e.Handled = true; return; }
            if (entryOpen) { if (EntryKey(key)) e.Handled = true; return; }
            if (key == Key.F12) { e.Handled = true; TakeScreenshot(); return; }
            if (key == Key.Home && Keyboard.Modifiers == ModifierKeys.None && !search.IsKeyboardFocused) { e.Handled = true; OnBtn(Btn.Guide); return; }
            bool inSearch = search.IsKeyboardFocused;
            if (inSearch)
            {
                if (key is Key.Escape or Key.Down or Key.Enter or Key.Up)
                {
                    e.Handled = true;
                    FocusSink();
                    if (key == Key.Escape && search.Text.Length > 0) { search.Text = ""; audio.Play("back"); return; }
                    if (key == Key.Up) { libHead = true; headIdx = chips.Count; UpdateLibFocus(); return; }
                    if (libTiles.Count > 0) { libHead = false; gridIdx = 0; audio.Play("move"); }
                    else if (key == Key.Escape) { CloseLibrary(); return; }
                    UpdateLibFocus();
                }
                else if (key == Key.Left && search.CaretIndex == 0)
                {
                    e.Handled = true; FocusSink();
                    libHead = true; headIdx = chips.Count - 1; audio.Play("move"); UpdateLibFocus();
                }
                return;
            }
            Btn? b = key switch
            {
                Key.Up => Btn.Up, Key.Down => Btn.Down, Key.Left => Btn.Left, Key.Right => Btn.Right,
                Key.Enter or Key.Space => Btn.A,
                Key.Escape or Key.Back => Btn.B,
                Key.F => Btn.Y,
                Key.Q or Key.PageUp => Btn.LB,
                Key.E or Key.PageDown => Btn.RB,
                Key.M or Key.Tab or Key.Apps => Btn.Start,
                _ => null,
            };
            if (b.HasValue) { e.Handled = true; OnBtn(b.Value); return; }

            // Lostippen oeffnet die Suche in der Bibliothek
            bool letter = (key >= Key.A && key <= Key.Z) || (key >= Key.D0 && key <= Key.D9);
            if (letter && !ccOpen && !dialogOpen && !launchOpen && Keyboard.Modifiers == ModifierKeys.None)
            {
                if (screen == Screen.Home) OpenLibrary(true);
                if (screen == Screen.Library) { libHead = true; headIdx = chips.Count; Keyboard.Focus(search); UpdateLibFocus(); }
                else if (screen == Screen.Store && !entryOpen) { StoreInput(Btn.X); e.Handled = false; }   // Lostippen sucht im Store
            }
        }

        void SetPadMode(bool on)
        {
            if (padMode == on) return;
            padMode = on;
            Cursor = on ? Cursors.None : null;
            UpdateHints();
        }

        void UpdateHints()
        {
            if (hints == null) return;
            hints.Children.Clear();
            UpdateTopRight();
            void H(string padKey, string kbKey, string label)
            {
                Color c = padKey switch
                {
                    "A" => Color.FromRgb(0x6F, 0xD0, 0x7A), "B" => Color.FromRgb(0xFF, 0x76, 0x76),
                    "X" => Color.FromRgb(0x5A, 0xA8, 0xFF), "Y" => Color.FromRgb(0xFF, 0xD3, 0x4D),
                    _ => Color.FromArgb(200, 255, 255, 255),
                };
                var g = Glyph(padKey, c);   // immer Controller-Tasten zeigen
                var t = U.Text(label, 18, FontWeights.Normal, U.White(0.55));
                t.Margin = new Thickness(10, 0, 30, 0); t.VerticalAlignment = VerticalAlignment.Center;
                hints.Children.Add(g); hints.Children.Add(t);
            }
            if (passOpen) { H("☰", "Esc", "Abbrechen"); return; }
            if (screen is Screen.Intro or Screen.Profile or Screen.PressAny) return;
            if (launchOpen) { H("B", "Esc", "Zurück"); return; }
            if (dialogOpen) { H("A", "Enter", "Auswählen"); H("B", "Esc", "Abbrechen"); return; }
            if (entryOpen) { H("A", "Enter", "Taste"); H("X", "⌫", "Löschen"); H("☰", "Enter", "Fertig"); H("B", "Esc", "Abbrechen"); return; }
            if (oskOpen) { H("A", "Enter", "Taste"); H("X", "⌫", "Löschen"); H("Y", "␣", "Leerzeichen"); H("B", "Esc", "Fertig"); return; }
            if (viewerOpen) { if (ViewerOnClip) H("A", "Enter", videoPaused ? "Abspielen" : "Pause"); H("◀ ▶", "◀ ▶", "Blättern"); H("Y", "F", "Löschen"); H("B", "Esc", "Zurück"); return; }
            if (screen == Screen.Home && !HubOpen && (popupOpen || ccOpen)) return;   // wuerde sonst auf den Karten liegen
            if (popupOpen) { H("A", "Enter", "Auswählen"); H("B", "Esc", "Zurück"); return; }
            if (ccOpen) { H("A", "Enter", "Auswählen"); H("B", "Esc", "Schließen"); return; }
            if (screen == Screen.Gallery)
            {
                if (shots.Count > 0) { H("A", "Enter", "Ansehen"); H("Y", "F", "Löschen"); }
                H("B", "Esc", "Zurück"); H("View", "F12", "Screenshot");
                return;
            }
            if (screen == Screen.Friends) { if (friendCards.Count > 0) H("A", "Enter", "Optionen"); else if (!friendsSignedIn && !friendsLoading) H("A", "Enter", "Anmelden"); H("X", "R", "Neu laden"); H("B", "Esc", "Zurück"); return; }
            if (screen == Screen.ProfileView) { H("LB / RB", "Q", "Reiter"); H("B", "Esc", "Zurück"); return; }
            if (screen == Screen.Store && storeDetailOpen) { H("A", "Enter", "Auswählen"); H("B", "Esc", "Zurück"); return; }
            if (screen == Screen.Store) { H("A", "Enter", "Ansehen"); H("X", "Tippen", "Suchen"); H("Y", "F", "Wunschliste"); H("B", "Esc", "Zurück"); return; }
            if (screen == Screen.Settings)
            {
                H("A", "Enter", "Auswählen"); H("B", "Esc", "Zurück");
                return;
            }
            if (screen == Screen.Home)
            {
                // Startseite bleibt wie das Vorbild ohne Tastenleiste, nur der Spielhub zeigt sie
                if (!HubOpen) return;
                H("A", "Enter", "Auswählen"); H("Y", "F", "Favorit"); H("B", "Esc", "Zurück");
                return;
            }
            if (!libHead) { H("A", "Enter", "Spielen"); H("☰", "M", "Optionen"); H("Y", "F", "Favorit"); }
            else H("A", "Enter", "Auswählen");
            H("X", "Tippen", "Suchen"); H("B", "Esc", "Zurück");
        }

        // ================================================================ Bild fuer Bild

        double lastFrame;
        readonly Random rnd = new();

        void OnFrame(object sender, EventArgs e)
        {
            double now = clock.Elapsed.TotalSeconds;
            double dt = Math.Min(0.1, now - lastFrame);
            lastFrame = now;
            if (!Offscreen) pad.Poll(now, IsActive);   // Fotomodus: Controller gehoert dem Spiel
            if (!IsActive && !Offscreen) { lastInput = now; return; }
            if (browserOpen) { lastInput = now; BrowserFrame(dt); return; }   // kein Bildschirmschoner beim Videoschauen
            if (resting) { lastInput = now; return; }                         // Ruhemodus: nichts zeichnen, PC nicht schlafen legen
            IdleTick(now);
            // Unschaerfe nur berechnen, wenn sie wirklich sichtbar ist (sonst kostet sie bei jedem Bild Leistung)
            bool needBlur = bgBlur.Radius > 0.5;
            if (needBlur != (bgHost.Effect != null))
            {
                bgHost.Effect = needBlur ? bgBlur : null;
                // unter starker Unschaerfe sieht man den Zoom nicht, er wuerde aber jedes Bild neu weichzeichnen
                if (needBlur) StopKenBurns(); else StartKenBurns();
            }
            // animierter Hintergrund nur, wenn er nicht komplett vom Titelbild verdeckt ist
            if ((bootWaves || !(S.Background == "hero" && (bgA.Opacity > 0.99 || bgB.Opacity > 0.99))) && ++themeFrame % 3 == 0) AnimateTheme(now);   // langsame Wellen: 20 Bilder pro Sekunde reichen
            if (!S.Particles) return;
            double w = ActualWidth, h = ActualHeight;
            foreach (var p in particles)
            {
                p.X += p.Vx * dt; p.Y += p.Vy * dt; p.Tw += dt * 0.7;
                if (p.Y < -20) { p.Y = h + 20; p.X = rnd.NextDouble() * w; }
                if (p.X < -20) p.X = w + 20; else if (p.X > w + 20) p.X = -20;
                Canvas.SetLeft(p.E, p.X); Canvas.SetTop(p.E, p.Y);
                p.E.Opacity = p.A * (0.55 + 0.45 * Math.Sin(p.Tw));
            }
        }

        System.Threading.Tasks.Task<List<Item>> scanTask;

        /// <summary>Wartet (falls noetig) auf das Einlesen der Bibliothek, das beim Start im Hintergrund laeuft.</summary>
        void EnsureLibrary()
        {
            if (scanTask == null) return;
            try { items = scanTask.Result; }
            catch (Exception e) { Log.Write("Bibliothek: " + e.Message); items = new List<Item>(); }
            scanTask = null;
        }

        int themeFrame;
        DispatcherTimer frameTimer;
        bool renderingOn = true;
        DispatcherTimer backgroundPoll;

        // Nur einzelne Teile zwischenspeichern, nie ganze Seiten: Inhalte ausserhalb des Bildschirms
        // (Kacheln links vom gewaehlten Spiel, die Spielinfo unten) verschieben sonst den Zwischenspeicher.
        double cacheScale = 1;
        BitmapCache Cached() => new BitmapCache { RenderAtScale = cacheScale };

        void UpdateCacheScale()
        {
            if (ActualWidth <= 0) return;
            var dpi = VisualTreeHelper.GetDpi(this);
            double stageScale = Math.Min(ActualWidth / W, ActualHeight / H) * dpi.DpiScaleX;
            cacheScale = Math.Max(1, stageScale);
            foreach (var e in new UIElement[] { heroTitle })
                if (e.CacheMode is BitmapCache c) c.RenderAtScale = cacheScale;
            if (bgHost.CacheMode is BitmapCache bc) bc.RenderAtScale = Math.Max(1, dpi.DpiScaleX);
        }

        bool kenRunning;

        void StartKenBurns()
        {
            if (S.ReduceMotion || bgHost.Effect != null) { StopKenBurns(); return; }
            if (kenRunning) return;
            kenRunning = true;
            // vom aktuellen Wert aus weiter, damit es beim Fortsetzen nicht springt
            double from = kenScale.ScaleX, to = from > 1.04 ? 1.0 : 1.08;
            // sehr langsame Bewegung (wenige Pixel pro Sekunde): 12 Bilder pro Sekunde reichen und sparen viel Leistung
            U.Loop(kenScale, ScaleTransform.ScaleXProperty, from, to, 38000, 12);
            U.Loop(kenScale, ScaleTransform.ScaleYProperty, from, to, 38000, 12);
        }

        void StopKenBurns()
        {
            if (!kenRunning) return;
            kenRunning = false;
            double cur = kenScale.ScaleX;
            kenScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            kenScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            kenScale.ScaleX = kenScale.ScaleY = cur;   // an der Stelle stehen bleiben
        }

        void PauseRendering()
        {
            if (!renderingOn) return;
            renderingOn = false;
            frameTimer.Stop();
            StopKenBurns();
            if (backgroundPoll == null)
            {
                backgroundPoll = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(33) };
                backgroundPoll.Tick += (_, _) => pad.Poll(clock.Elapsed.TotalSeconds, false);
            }
            backgroundPoll.Start();
        }

        void ResumeRendering()
        {
            if (renderingOn) return;
            renderingOn = true;
            backgroundPoll?.Stop();
            lastFrame = clock.Elapsed.TotalSeconds;
            frameTimer.Start();
            StartKenBurns();
        }

        void AddParticle(bool anywhere)
        {
            double size = 2 + rnd.NextDouble() * rnd.NextDouble() * 7;
            var brush = new RadialGradientBrush(Color.FromArgb(255, 200, 225, 255), Color.FromArgb(0, 150, 190, 255));
            brush.Freeze();
            var el = new Ellipse { Width = size * 2.4, Height = size * 2.4, Fill = brush };
            double w = Math.Max(800, ActualWidth), h = Math.Max(600, ActualHeight);
            var p = new Particle
            {
                E = el, X = rnd.NextDouble() * w, Y = anywhere ? rnd.NextDouble() * h : h + 20,
                Vx = (rnd.NextDouble() - 0.5) * 6, Vy = -(5 + rnd.NextDouble() * 16) * (size / 4 + 0.5),
                A = 0.15 + rnd.NextDouble() * 0.45, Tw = rnd.NextDouble() * 6.28,
            };
            particles.Add(p);
            particleLayer.Children.Add(el);
        }

        void TickClock()
        {
            var n = DateTime.Now;
            var fmt = S.Clock24 ? n.ToString("HH:mm", De) : n.ToString("h:mm tt", CultureInfo.InvariantCulture);
            clockText.Text = fmt;
            ccClock.Text = fmt;
            ccDate.Text = n.ToString(Fmt("dddd, d. MMMM", "dddd, MMMM d"), De);
            if (saverClock != null) { saverClock.Text = fmt; saverDate.Text = ccDate.Text; }
            UpdateBattery();
            CheckRunning();
            TrackPlaytime();
            HomeTick();
        }

        void UpdateBattery()
        {
            int lvl = pad.BatteryLevel;
            if (lvl == shownBattery) return;
            if (lvl == 0 && shownBattery > 0) ShowToast("Der Akku des Controllers ist fast leer");
            shownBattery = lvl;
            battery.Visibility = lvl < 0 ? Visibility.Collapsed : Visibility.Visible;
            batteryFill.Children.Clear();
            ((FrameworkElement)batteryFill.Parent).Visibility = lvl == 5 ? Visibility.Collapsed : Visibility.Visible;
            int bars = lvl >= 3 ? 3 : Math.Max(lvl, 0);
            for (int i = 0; i < 3; i++)
                batteryFill.Children.Add(new Rectangle
                {
                    Width = 7, Height = 8, Margin = new Thickness(0, 0, 1, 0),
                    Fill = i < bars ? (lvl == 0 ? U.Hex("#FF6B6B") : Brushes.White) : Brushes.Transparent,
                });
        }

        /// <summary>Leichtes haptisches Feedback passend zum Menueklang, nur wenn mit dem Controller bedient wird.</summary>
        void Haptic(string sound)
        {
            if (!S.Vibration || !S.HapticNav || !padMode) return;
            double f = S.VibrationStrength switch { "weak" => 0.6, "strong" => 1.3, _ => 1.0 };
            double now = clock.Elapsed.TotalSeconds;
            if (S.TriggerHaptics && pad.HasWgi)
            {
                // Richtung spueren: links = linker Trigger, rechts = rechter Trigger
                switch (sound)
                {
                    case "move":
                        double l = lastDir == Btn.Left ? 0.35 : lastDir == Btn.Right ? 0 : 0.18;
                        double r = lastDir == Btn.Right ? 0.35 : lastDir == Btn.Left ? 0 : 0.18;
                        pad.TriggerTick(now, l * f, r * f, 0.035); return;
                    case "tab": pad.TriggerTick(now, (lastDir == Btn.LB ? 0.5 : 0.1) * f, (lastDir == Btn.RB ? 0.5 : 0.1) * f, 0.05); return;
                    case "select": pad.TriggerTick(now, 0.32 * f, 0.32 * f, 0.04); return;
                    case "back": case "close": pad.TriggerTick(now, 0.3 * f, 0.3 * f, 0.035); return;
                    case "open": pad.TriggerTick(now, 0.35 * f, 0.35 * f, 0.06); return;
                }
            }
            switch (sound)
            {
                case "move": pad.Tick(now, 0.22 * f, 0.03); break;
                case "tab": pad.Tick(now, 0.3 * f, 0.045); break;
                case "select": case "open": pad.Tick(now, 0.3 * f, 0.045); break;
                case "back": case "close": pad.Tick(now, 0.3 * f, 0.04); break;
                case "edge": pad.Rumble(now, 0.35 * f, 0.07); break;
            }
        }

        Btn lastDir;

        /// <summary>Welle von links nach rechts durch die Trigger (Spielstart).</summary>
        void TriggerWave(bool withGrips = false)
        {
            if (!S.Vibration || !S.TriggerHaptics || !pad.HasWgi) return;
            double f = S.VibrationStrength switch { "weak" => 0.6, "strong" => 1.0, _ => 0.85 };
            double[] lt = { 0.2, 0.5, 0.8, 0.5, 0.2, 0.0, 0.0 };
            double[] rt = { 0.0, 0.0, 0.2, 0.5, 0.8, 0.5, 0.2 };
            for (int i = 0; i < lt.Length; i++)
            {
                int k = i;
                Delay(1 + k * 55, () => pad.Vibrate(clock.Elapsed.TotalSeconds, 0, 0, lt[k] * f, rt[k] * f, 0.08));
            }
            if (withGrips) Delay(lt.Length * 55 + 20, () => pad.Vibrate(clock.Elapsed.TotalSeconds, 0.7 * f, 0.4 * f, 0, 0, 0.3));
        }

        /// <summary>Abwechselnd links und rechts pulsieren (Trophaee).</summary>
        void TriggerPulse()
        {
            if (!S.Vibration || !S.TriggerHaptics || !pad.HasWgi) { Rumble(0.6, 0.25); return; }
            for (int i = 0; i < 6; i++)
            {
                int k = i;
                Delay(1 + k * 110, () => pad.Vibrate(clock.Elapsed.TotalSeconds, 0.15, 0.15, k % 2 == 0 ? 0.7 : 0, k % 2 == 1 ? 0.7 : 0, 0.07));
            }
        }

        /// <summary>Alle vier Motoren nacheinander einzeln, mit Anzeige, welcher gerade laeuft.</summary>
        void RunVibrationTest()
        {
            var steps = new (string name, double l, double r, double lt, double rt)[]
            {
                ("1 von 4: linker Griff", 1, 0, 0, 0),
                ("2 von 4: rechter Griff", 0, 1, 0, 0),
                ("3 von 4: linker Trigger", 0, 0, 1, 0),
                ("4 von 4: rechter Trigger", 0, 0, 0, 1),
            };
            Log.Write($"Vibrationstest: Windows.Gaming.Input {(pad.HasWgi ? "verfügbar" : "NICHT verfügbar, nur XInput")}");
            for (int i = 0; i < steps.Length; i++)
            {
                var s = steps[i];
                Delay(i * 2800 + 1, () =>
                {
                    Notify("Vibrationstest " + s.name, true, "move");
                    Log.Write("Vibrationstest " + s.name);
                    pad.Vibrate(clock.Elapsed.TotalSeconds, s.l, s.r, s.lt, s.rt, 1.6);
                });
            }
            Delay(steps.Length * 2800, () => Notify("Vibrationstest fertig", true));
        }

        void Rumble(double strength, double seconds)
        {
            if (!S.Vibration) return;
            double f = S.VibrationStrength switch { "weak" => 0.45, "strong" => 1.0, _ => 0.75 };
            pad.Rumble(clock.Elapsed.TotalSeconds, strength * f, seconds);
        }

        // ================================================================ Helfer

        static string Ago(long ts)
        {
            long d = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - ts;
            if (d < 3600) return $"vor {Math.Max(1, d / 60)} Min.";
            if (d < 86400) { long h = d / 3600; return h == 1 ? "vor 1 Stunde" : $"vor {h} Stunden"; }
            long days = d / 86400;
            if (days == 1) return "gestern";
            if (days < 30) return $"vor {days} Tagen";
            if (days < 365) { long m = days / 30; return m == 1 ? "vor 1 Monat" : $"vor {m} Monaten"; }
            long y = days / 365; return y == 1 ? "vor 1 Jahr" : $"vor {y} Jahren";
        }

        static string Playtime(int min) => min >= 60 ? $"{min / 60:N0} Std." : $"{min} Min.";

        /// <summary>Tastaturfokus weg vom Suchfeld, auf ein unsichtbares Element (Window.Focus() wuerde ihn zurueckgeben).</summary>
        void FocusSink() => Keyboard.Focus(sink);

        static void Delay(int ms, Action a)
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            t.Tick += (_, _) => { t.Stop(); a(); };
            t.Start();
        }

        static void Run(string exe, string args)
        {
            try { Process.Start(new ProcessStartInfo(exe, args) { CreateNoWindow = true, UseShellExecute = false }); }
            catch (Exception e) { Log.Write($"{exe} {args}: {e.Message}"); }
        }

        [DllImport("user32.dll")] static extern bool LockWorkStation();
        [DllImport("powrprof.dll")] static extern bool SetSuspendState(bool hibernate, bool force, bool disableWake);
    }
}
