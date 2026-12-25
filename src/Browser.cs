using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Konsole
{
    /// <summary>
    /// Eingebauter Browser fuer YouTube, den Steam-Shop, Twitch und eigene Web-Kacheln, komplett in Monolith.
    /// Zwei Steuerarten: Steuerkreuz (Pfeiltasten, fuer die TV-Oberflaeche von YouTube) und Mauszeiger
    /// (linker Stick bewegt den Zeiger, rechter Stick scrollt). Jedes Profil hat eigene Cookies und Anmeldungen.
    /// </summary>
    public partial class MainWindow
    {
        Grid browserLayer, webHost; Border browserBar, browserProgress;
        TextBlock browserTitle, browserUrl; StackPanel browserHints;
        WebView2 web;
        bool browserOpen, browserCursor, browserTv, browserHiddenForEntry;
        bool browserSuspended;          // mit der Home-Taste pausiert: laeuft im Hintergrund weiter, steht vorne im Menue
        Item browserItem;               // die Kachel, zu der die offene Seite gehoert
        ImageSource browserShot;        // letztes Bild der Seite, als Hintergrund im Menue
        ImageSource browserShotBlur;    // dasselbe, weich und abgedunkelt, fuer den Hintergrund
        int browserBarToken;
        Grid pauseLayer; Border pauseCard, pauseDim; Image pauseBack; ScaleTransform pauseScale; TranslateTransform pauseShift;
        System.Windows.Media.Effects.DropShadowEffect pauseShadow;
        // Mitte der ersten Kachel in der Reihe (Buehne 1920x1080), dorthin fliegt die pausierte App
        static readonly Point TileCenter = new(204, 232);
        const double TileScale = 0.125;
        string browserName;

        /// <summary>Die pausierte App (YouTube, Store …), sonst null.</summary>
        Item SuspendedApp => browserSuspended ? browserItem : null;
        CoreWebView2Environment webEnv; string webEnvFolder;
        double scrollAccX, scrollAccY, cursorAccX, cursorAccY;

        // YouTube zeigt seine Fernseh-Oberflaeche (grosse Kacheln, fuer Steuerkreuz gemacht) nur fuer Fernseher
        const string TvUserAgent = "Mozilla/5.0 (SMART-TV; LINUX; Tizen 6.0) AppleWebKit/537.36 (KHTML, like Gecko) 76.0.3809.146/6.0 TV Safari/537.36";

        /// <summary>Dienste mit Kopierschutz (Widevine), den WebView2 nicht kann: die oeffnen weiter extern.</summary>
        static bool NeedsExternalBrowser(string url)
        {
            try
            {
                var h = new Uri(url).Host.ToLowerInvariant();
                return h.EndsWith("netflix.com") || h.EndsWith("primevideo.com") || h.EndsWith("amazon.de") || h.EndsWith("amazon.com")
                    || h.EndsWith("disneyplus.com") || h.EndsWith("spotify.com");
            }
            catch { return true; }
        }

        static bool IsWebUrl(string s) => s != null && (s.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("http://", StringComparison.OrdinalIgnoreCase));

        string WebDataFolder()
        {
            if (currentProfile != null) return Path.Combine(Path.GetDirectoryName(currentProfile.StatePath), "web");
            return Path.Combine(Path.GetTempPath(), AppPaths.Name + "-Gast-Web");   // Gast: wird beim Abmelden geloescht
        }

        /// <summary>Browser-Umgebung des aktuellen Profils (eigene Cookies und Logins), einmal erzeugt.</summary>
        async System.Threading.Tasks.Task<CoreWebView2Environment> WebEnv()
        {
            var folder = WebDataFolder();
            if (webEnv == null || webEnvFolder != folder)
            {
                Directory.CreateDirectory(folder);
                webEnv = await CoreWebView2Environment.CreateAsync(null, folder,
                    new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required") { Language = L.Code == "en" ? "en-US" : "de-DE" });
                webEnvFolder = folder;
            }
            return webEnv;
        }

        void BuildBrowser()
        {
            browserTitle = U.Text("", 26, FontWeights.SemiBold);
            browserTitle.VerticalAlignment = VerticalAlignment.Center;
            browserUrl = U.Text("", 19, FontWeights.Normal, U.White(0.45));
            browserUrl.VerticalAlignment = VerticalAlignment.Center;
            browserUrl.Margin = new Thickness(22, 2, 0, 0);
            browserUrl.TextTrimming = TextTrimming.CharacterEllipsis;
            browserUrl.MaxWidth = 700;
            browserHints = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            browserProgress = new Border
            {
                Height = 3, Width = 0, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
                Background = new SolidColorBrush(Color.FromRgb(0x3D, 0x8B, 0xFF)),
            };
            var barContent = new Grid
            {
                Width = 1920, Height = 72,
                Children =
                {
                    new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(48, 0, 0, 0), Children = { browserTitle, browserUrl } },
                    new Border { Margin = new Thickness(0, 0, 40, 0), Child = browserHints },
                    browserProgress,
                },
            };
            browserBar = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x0B, 0x0E, 0x16)), ClipToBounds = true, Height = 0,
                // Inhalt unten verankert: beim Schrumpfen gleitet die Leiste nach oben weg
                Child = new Viewbox { Stretch = Stretch.Uniform, Child = barContent, VerticalAlignment = VerticalAlignment.Bottom },
            };
            webHost = new Grid { Background = Brushes.Black };
            Grid.SetRow(webHost, 1);
            browserLayer = new Grid
            {
                Background = Brushes.Black, Visibility = Visibility.Collapsed,
                RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition() },
                Children = { browserBar, webHost },
            };
            root.Children.Add(browserLayer);
        }

        /// <summary>Oeffnet eine Webseite im eingebauten Browser. tv = Fernseh-Oberflaeche mit Steuerkreuz.</summary>
        async void OpenBrowser(string url, string name, bool tv, Item item = null)
        {
            if (browserOpen) return;
            if (browserSuspended) CloseBrowser();   // eine App zur Zeit, wie beim Wechseln auf der Konsole
            if (browserLayer == null) BuildBrowser();
            browserOpen = true; browserTv = tv; browserName = name;
            browserItem = item ?? new Item { Id = "web:" + url, Name = name, Source = Source.App, LaunchUri = url, Tint = "#1B2838" };
            browserShot = null;
            browserTitle.Text = name; browserUrl.Text = "";
            SetBrowserCursor(!tv);
            if (ccOpen) CloseCc();
            audio.MusicStyle = "off";   // der Ton kommt jetzt von der Seite
            ShowBrowserBar();
            browserLayer.Visibility = Visibility.Visible;
            browserLayer.Opacity = 0;
            U.To(browserLayer, OpacityProperty, 1, 250, U.Soft);
            SetBrowserLoading(true);

            web = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.Black };
            webHost.Children.Add(web);
            try
            {
                await web.EnsureCoreWebView2Async(await WebEnv());
            }
            catch (Exception e)
            {
                Log.Write("Browser: " + e.Message);
                CloseBrowser();
                ShowToast("Der Browser konnte nicht gestartet werden. Fehlt die WebView2-Runtime von Microsoft?");
                return;
            }
            if (!browserOpen || web?.CoreWebView2 == null) return;   // inzwischen geschlossen

            var cw = web.CoreWebView2;
            if (tv) cw.Settings.UserAgent = TvUserAgent;
            cw.Settings.IsStatusBarEnabled = false;
            cw.Settings.AreDevToolsEnabled = false;
            cw.Settings.IsGeneralAutofillEnabled = true;
            cw.Settings.IsPasswordAutosaveEnabled = false;   // Passwoerter speichert Monolith nirgends
            cw.NewWindowRequested += (_, e) => { e.Handled = true; if (IsWebUrl(e.Uri)) cw.Navigate(e.Uri); };
            cw.NavigationStarting += (_, e) =>
            {
                if (IsWebUrl(e.Uri) || e.Uri.StartsWith("about:") || e.Uri.StartsWith("data:")) { SetBrowserLoading(true); return; }
                e.Cancel = true;
                // steam://, mailto: usw. gehoeren zu anderen Programmen (z. B. "Installieren" im Shop oeffnet Steam)
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.Uri) { UseShellExecute = true }); }
                catch (Exception ex) { Log.Write("Link: " + ex.Message); }
            };
            cw.NavigationCompleted += (_, _) => { SetBrowserLoading(false); UpdateBrowserBar(); };
            cw.SourceChanged += (_, _) => UpdateBrowserBar();
            cw.DocumentTitleChanged += (_, _) => UpdateBrowserBar();
            cw.ContainsFullScreenElementChanged += (_, _) => { if (cw.ContainsFullScreenElement) HideBrowserBar(true); };
            cw.ProcessFailed += (_, e) => { Log.Write("Browser-Prozess: " + e.ProcessFailedKind); if (browserOpen) { CloseBrowser(); ShowToast("Die Seite ist abgestürzt."); } };
            // Strg+W schliesst wie in jedem Browser. Die Seite bekommt alle Tasten, deshalb meldet ein kleines Skript das.
            await cw.AddScriptToExecuteOnDocumentCreatedAsync(
                "window.addEventListener('keydown',function(e){if(e.ctrlKey&&!e.altKey&&(e.key==='w'||e.key==='W')){e.preventDefault();e.stopPropagation();" +
                "window.chrome.webview.postMessage('wincon:close');}" +
                "if(e.altKey&&e.key==='Home'){e.preventDefault();e.stopPropagation();window.chrome.webview.postMessage('wincon:home');}},true);");
            cw.WebMessageReceived += (_, e) =>
            {
                try
                {
                    var m = e.TryGetWebMessageAsString();
                    if (m == "wincon:close") { audio.Play("back"); CloseBrowser(); }
                    else if (m == "wincon:home") SuspendBrowser();   // Alt+Pos1 wie die Home-Taste
                }
                catch { }
            };
            if (!tv) web.ZoomFactor = 1.25;   // normale Seiten sind fuer den Schreibtisch gemacht, vom Sofa aus zu klein
            cw.Navigate(url);
            web.Focus();
            Log.Write($"Browser geöffnet: {name}");
        }

        /// <summary>Leiste oben zeigen und nach 5 Sekunden wieder ausblenden, damit die Seite den ganzen Schirm hat.</summary>
        void ShowBrowserBar()
        {
            int token = ++browserBarToken;
            double h = Math.Round((browserLayer.ActualWidth > 0 ? browserLayer.ActualWidth : ActualWidth) * 72 / 1920);
            U.To(browserBar, HeightProperty, h, 320, U.Soft);
            Delay(5000, () => { if (token == browserBarToken && browserOpen) HideBrowserBar(); });
        }

        /// <summary>Leiste leise und weich nach oben weggleiten lassen.</summary>
        void HideBrowserBar(bool instant = false)
        {
            browserBarToken++;
            if (instant) { browserBar.BeginAnimation(HeightProperty, null); browserBar.Height = 0; }
            else U.To(browserBar, HeightProperty, 0, 450, U.InOut);
        }

        /// <summary>App wirklich beenden (Y). Auch eine pausierte.</summary>
        void CloseBrowser()
        {
            if (!browserOpen && !browserSuspended) return;
            bool wasSuspended = browserSuspended;
            browserOpen = false; browserSuspended = false; browserHiddenForEntry = false;
            browserItem = null; browserShot = browserShotBlur = null;
            if (pauseLayer != null) pauseLayer.Visibility = Visibility.Collapsed;
            pad.StickAsDpad = true;
            try { web?.Dispose(); } catch (Exception e) { Log.Write("Browser schließen: " + e.Message); }
            webHost.Children.Clear();
            web = null;
            browserLayer.Visibility = Visibility.Collapsed;
            if (wasSuspended) { if (screen == Screen.Home && !launchOpen) BuildRow(false, SelItem?.Id); return; }
            ApplyAudioSettings();
            FocusSink();
            if (screen == Screen.Home && !launchOpen) BuildRow(false, SelItem?.Id);
            // nach der Steam-Anmeldung (oder einem Kauf) den Store neu laden, damit "Gekaufte Spiele" stimmt
            if (screen == Screen.Store && storeReloadAfterBrowser) { storeReloadAfterBrowser = false; ownedApps = null; _ = LoadStore(null); }
            RefreshFocus();
        }

        /// <summary>Home-Taste: App pausieren und ins Menue, die App steht dort vorne und laeuft weiter.</summary>
        async void SuspendBrowser()
        {
            var cw = web?.CoreWebView2;
            if (!browserOpen) return;
            if (cw == null) { CloseBrowser(); return; }
            browserOpen = false; browserSuspended = true;   // sofort, damit weitere Tasten ans Menue gehen
            audio.Play("close");
            try
            {
                var ms = new MemoryStream();
                await cw.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Jpeg, ms);
                ms.Position = 0;
                var bmp = new BitmapImage();
                bmp.BeginInit(); bmp.CacheOption = BitmapCacheOption.OnLoad; bmp.StreamSource = ms; bmp.EndInit(); bmp.Freeze();
                browserShot = bmp;
                browserShotBlur = MakeBlurred(bmp);
            }
            catch (Exception e) { Log.Write("Browser-Standbild: " + e.Message); browserShot = browserShotBlur = null; }
            // Video und Ton anhalten wie bei einem pausierten Spiel
            try { _ = cw.ExecuteScriptAsync("document.querySelectorAll('video,audio').forEach(function(m){try{m.pause()}catch(e){}})"); } catch { }
            if (!browserSuspended) return;
            pad.StickAsDpad = true;

            // Pausen-Effekt: das Bild der App rueckt nach hinten (wird kleiner, schwebt vor seiner eigenen
            // weichgezeichneten Fassung) und fliegt dann auf seine Kachel im Menue
            if (PlayPauseOut(browserShot, browserShotBlur))
                Delay(40, () => { if (browserSuspended) browserLayer.Visibility = Visibility.Collapsed; });   // erst wenn die Karte steht
            else browserLayer.Visibility = Visibility.Collapsed;
            ApplyAudioSettings();
            FocusSink();
            // ins Home-Menue, mit der pausierten App vorne im passenden Reiter
            if (ccOpen) CloseCc();
            GoHome();
            zone = Zone.Row;
            Sel = 0;
            BuildRow(true, browserItem.Id);
            RefreshFocus();
            ApplyBackground();
            Log.Write($"Browser pausiert: {browserName}");
        }

        /// <summary>Pausierte App wieder nach vorne holen: die Karte waechst aus ihrer Kachel zurueck auf den ganzen Schirm.</summary>
        void ResumeBrowser()
        {
            if (!browserSuspended || web == null) return;
            if (ccOpen) CloseCc();
            browserSuspended = false; browserOpen = true;
            audio.Play("select");
            audio.MusicStyle = "off";
            pad.StickAsDpad = !browserCursor;
            void Show()
            {
                if (!browserOpen) return;
                browserLayer.Opacity = 1;
                browserLayer.Visibility = Visibility.Visible;
                ShowBrowserBar();
                web?.Focus();
                Delay(80, () => { if (browserOpen) pauseLayer.Visibility = Visibility.Collapsed; });
            }
            if (!PlayPauseIn(browserShot, browserShotBlur, Show)) Show();
        }

        int pauseToken;

        /// <summary>
        /// Rueckzugs-Effekt: Vollbild rueckt nach hinten (schwebende Karte vor der eigenen weichen Fassung),
        /// dann fliegt es auf die erste Kachel. false, wenn es kein Bild gibt.
        /// </summary>
        bool PlayPauseOut(ImageSource sharp, ImageSource blur)
        {
            if (sharp == null || pauseLayer == null && !BuildPauseLayer()) return false;
            int token = ++pauseToken;
            PreparePause(sharp, blur);
            pauseLayer.Opacity = 1;
            pauseDim.Opacity = 0;
            SetPauseCard(1, 0, 0, 1);
            pauseShadow.Opacity = 0;
            AnimatePauseCard(0.6, 0, -30, 1, 520, U.Out);
            U.To(pauseDim, OpacityProperty, 0.5, 520, U.Soft);
            U.To(pauseShadow, System.Windows.Media.Effects.DropShadowEffect.OpacityProperty, 0.7, 520, U.Soft);
            AnimatePauseCard(TileScale, TileCenter.X - 960, TileCenter.Y - 540, 0, 480, U.Soft, 950);
            U.To(pauseLayer, OpacityProperty, 0, 420, U.Soft, 1050, null, () => { if (token == pauseToken) pauseLayer.Visibility = Visibility.Collapsed; });
            return true;
        }

        /// <summary>Umgekehrt: Karte waechst aus der Kachel auf den ganzen Schirm, danach then().</summary>
        bool PlayPauseIn(ImageSource sharp, ImageSource blur, System.Action then)
        {
            if (sharp == null || pauseLayer == null && !BuildPauseLayer()) return false;
            ++pauseToken;
            PreparePause(sharp, blur);
            pauseLayer.Opacity = 1;
            pauseDim.Opacity = 0.5;
            SetPauseCard(TileScale, TileCenter.X - 960, TileCenter.Y - 540, 0);
            AnimatePauseCard(1, 0, 0, 1, 420, U.Out);
            U.To(pauseShadow, System.Windows.Media.Effects.DropShadowEffect.OpacityProperty, 0, 420, U.Soft);
            Delay(430, then);
            return true;
        }

        /// <summary>Pausen-Ebene wieder weg (z. B. nachdem das Spiel vorne ist).</summary>
        void HidePauseLayer() { ++pauseToken; if (pauseLayer != null) pauseLayer.Visibility = Visibility.Collapsed; }

        // ---------------------------------------------------------------- Pausen-Effekt (wie auf der Konsole)

        bool BuildPauseLayer()
        {
            if (stage == null) return false;
            pauseBack = new Image { Stretch = Stretch.UniformToFill };
            pauseDim = new Border { Background = Brushes.Black, Opacity = 0 };
            pauseScale = new ScaleTransform(1, 1); pauseShift = new TranslateTransform();
            // Schatten bewusst klein und auf Tempo gestellt: er liegt auf einer bildschirmgrossen Flaeche
            pauseShadow = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 36, ShadowDepth = 0, Opacity = 0, Color = Colors.Black, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance };
            pauseCard = new Border
            {
                Width = 1920, Height = 1080, CornerRadius = new CornerRadius(36),
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new TransformGroup { Children = { pauseScale, pauseShift } },
                Effect = pauseShadow,
            };
            pauseLayer = new Grid
            {
                Width = 1920, Height = 1080, Visibility = Visibility.Collapsed, IsHitTestVisible = false, ClipToBounds = true,
                Children = { pauseBack, pauseDim, pauseCard },
            };
            Panel.SetZIndex(pauseLayer, 5000);
            stage.Children.Add(pauseLayer);
            return true;
        }

        void PreparePause(ImageSource sharp, ImageSource blur)
        {
            pauseBack.Source = blur ?? sharp;
            pauseCard.Background = new ImageBrush(sharp) { Stretch = Stretch.UniformToFill };
            pauseLayer.BeginAnimation(OpacityProperty, null);
            pauseLayer.Visibility = Visibility.Visible;
        }

        void SetPauseCard(double scale, double x, double y, double opacity)
        {
            foreach (var (o, p, v) in new (System.Windows.Media.Animation.Animatable, DependencyProperty, double)[]
                { (pauseScale, ScaleTransform.ScaleXProperty, scale), (pauseScale, ScaleTransform.ScaleYProperty, scale),
                  (pauseShift, TranslateTransform.XProperty, x), (pauseShift, TranslateTransform.YProperty, y) })
            { o.BeginAnimation(p, null); o.SetValue(p, v); }
            pauseCard.BeginAnimation(OpacityProperty, null); pauseCard.Opacity = opacity;
        }

        void AnimatePauseCard(double scale, double x, double y, double opacity, int ms, System.Windows.Media.Animation.IEasingFunction ease, int delay = 0)
        {
            U.To(pauseScale, ScaleTransform.ScaleXProperty, scale, ms, ease, delay);
            U.To(pauseScale, ScaleTransform.ScaleYProperty, scale, ms, ease, delay);
            U.To(pauseShift, TranslateTransform.XProperty, x, ms, ease, delay);
            U.To(pauseShift, TranslateTransform.YProperty, y, ms, ease, delay);
            U.To(pauseCard, OpacityProperty, opacity, ms, U.Soft, delay);
        }

        /// <summary>Weich gezeichnete, abgedunkelte Fassung des Standbilds (einmal berechnet, kostet danach nichts).</summary>
        static ImageSource MakeBlurred(BitmapSource src)
        {
            try
            {
                // klein rechnen: unscharf sieht man keinen Unterschied, aber es ist ein Vielfaches schneller
                const int W = 480, H = 270;
                var img = new Image
                {
                    Source = src, Stretch = Stretch.UniformToFill, Margin = new Thickness(-30),
                    Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 17, RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance },
                };
                var g = new Grid { Width = W, Height = H, ClipToBounds = true, Background = Brushes.Black,
                    Children = { img, new Border { Background = new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)) } } };
                g.Measure(new Size(W, H)); g.Arrange(new Rect(0, 0, W, H));
                var rtb = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(g); rtb.Freeze();
                return rtb;
            }
            catch (Exception e) { Log.Write("Unschärfe: " + e.Message); return src; }
        }

        /// <summary>Beim Abmelden: Browser zu und (beim Gast) alle Cookies weg.</summary>
        void ResetBrowserForLogout()
        {
            CloseBrowser();
            bool wasGuest = webEnvFolder != null && currentProfile == null;
            var folder = webEnvFolder;
            webEnv = null; webEnvFolder = null;
            if (wasGuest) Delay(3000, () => { try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch (Exception e) { Log.Write("Gast-Browserdaten: " + e.Message); } });
        }

        void SetBrowserCursor(bool on)
        {
            browserCursor = on;
            pad.StickAsDpad = !on;
            scrollAccX = scrollAccY = cursorAccX = cursorAccY = 0;
            if (on && web != null)
            {
                // Zeiger in die Mitte der Seite setzen, damit man ihn sofort sieht
                var p = web.PointToScreen(new Point(web.ActualWidth / 2, web.ActualHeight / 2));
                SetCursorPos((int)p.X, (int)p.Y);
            }
            UpdateBrowserHints();
        }

        void SetBrowserLoading(bool loading)
        {
            if (browserProgress == null) return;
            if (loading)
            {
                browserProgress.BeginAnimation(OpacityProperty, null); browserProgress.Opacity = 1;
                browserProgress.Width = 0;
                U.To(browserProgress, WidthProperty, 1300, 2500, U.Soft);
            }
            else
            {
                U.To(browserProgress, WidthProperty, 1920, 200, U.Soft);
                U.To(browserProgress, OpacityProperty, 0, 300, U.Soft, 200);
            }
        }

        void UpdateBrowserBar()
        {
            var cw = web?.CoreWebView2;
            if (cw == null) return;
            var title = cw.DocumentTitle;
            browserTitle.Text = string.IsNullOrWhiteSpace(title) || title.StartsWith("http") ? browserName : title.Length > 60 ? title.Substring(0, 60) + " …" : title;
            try { browserUrl.Text = new Uri(cw.Source).Host.Replace("www.", ""); } catch { browserUrl.Text = ""; }
        }

        void UpdateBrowserHints()
        {
            browserHints.Children.Clear();
            void H(string key, string label)
            {
                Color c = key switch
                {
                    "A" => Color.FromRgb(0x6F, 0xD0, 0x7A), "B" => Color.FromRgb(0xFF, 0x76, 0x76),
                    "X" => Color.FromRgb(0x5A, 0xA8, 0xFF), "Y" => Color.FromRgb(0xFF, 0xD3, 0x4D),
                    _ => Color.FromArgb(200, 255, 255, 255),
                };
                var t = U.Text(label, 18, FontWeights.Normal, U.White(0.6));
                t.Margin = new Thickness(10, 0, 26, 0); t.VerticalAlignment = VerticalAlignment.Center;
                browserHints.Children.Add(Glyph(key, c)); browserHints.Children.Add(t);
            }
            if (browserCursor)
            {
                H("A", "Klicken"); H("B", "Zurück"); H("R", "Scrollen"); H("X", "Text eingeben"); H("☰", "Steuerkreuz"); H("Y", "Schließen");
            }
            else
            {
                H("A", "Auswählen"); H("B", "Zurück"); H("X", "Text eingeben"); H("☰", "Mauszeiger"); H("Y", "Schließen");
            }
        }

        /// <summary>Controller-Tasten, solange der Browser offen ist.</summary>
        void BrowserInput(Btn b)
        {
            var cw = web?.CoreWebView2;
            if (b == Btn.Guide) { SuspendBrowser(); return; }                    // wie die PS-Taste: pausieren, nicht beenden
            if (b == Btn.Y) { audio.Play("back"); CloseBrowser(); return; }
            if (cw == null) return;
            if (b == Btn.Start)
            {
                audio.Play("move"); SetBrowserCursor(!browserCursor);
                if (!cw.ContainsFullScreenElement) ShowBrowserBar();   // Leiste zeigt kurz den neuen Modus
                return;
            }
            if (b == Btn.X) { BrowserTextEntry(); return; }
            if (b == Btn.LB) { if (cw.CanGoBack) cw.GoBack(); else audio.Play("edge"); return; }
            if (b == Btn.RB) { if (cw.CanGoForward) cw.GoForward(); else audio.Play("edge"); return; }
            if (!IsActive) return;
            web.Focus();
            if (b == Btn.B)
            {
                if (browserTv) { PressKey(0x1B); return; }        // Esc ist auf der TV-Oberflaeche "Zurueck"
                if (cw.ContainsFullScreenElement) { PressKey(0x1B); return; }
                if (cw.CanGoBack) cw.GoBack(); else { audio.Play("back"); CloseBrowser(); }
                return;
            }
            if (b == Btn.A)
            {
                if (browserCursor) Click(); else PressKey(0x0D);
                return;
            }
            ushort vk = b switch { Btn.Up => 0x26, Btn.Down => 0x28, Btn.Left => 0x25, Btn.Right => 0x27, _ => 0 };
            if (vk != 0) PressKey(vk, true);
        }

        /// <summary>Einmal pro Bild: Mauszeiger und Scrollen mit den Sticks.</summary>
        void BrowserFrame(double dt)
        {
            if (!browserOpen || web == null || browserHiddenForEntry || !IsActive) return;
            if (browserCursor)
            {
                double lx = pad.LeftX, ly = pad.LeftY;
                double mag = Math.Sqrt(lx * lx + ly * ly);
                if (mag > 0)
                {
                    // feinfuehlig bei wenig Ausschlag, schnell bei vollem; rechter Trigger gibt Gas
                    double speed = (250 + 1500 * mag * mag) * (1 + 1.5 * pad.RightTrigger) * dt;
                    cursorAccX += lx / mag * speed * mag; cursorAccY += -ly / mag * speed * mag;
                    int mx = (int)cursorAccX, my = (int)cursorAccY;
                    cursorAccX -= mx; cursorAccY -= my;
                    if ((mx != 0 || my != 0) && GetCursorPos(out var p))
                    {
                        var tl = web.PointToScreen(new Point(0, 0));
                        var br = web.PointToScreen(new Point(web.ActualWidth, web.ActualHeight));
                        SetCursorPos((int)Math.Clamp(p.X + mx, tl.X, br.X - 2), (int)Math.Clamp(p.Y + my, tl.Y, br.Y - 2));
                    }
                }
            }
            // rechter Stick scrollt in beiden Modi (auf der TV-Oberflaeche schadet es nicht)
            double rx = pad.RightX, ry = pad.RightY;
            if (rx != 0 || ry != 0)
            {
                scrollAccY += ry * Math.Abs(ry) * 1800 * dt;
                scrollAccX += rx * Math.Abs(rx) * 1800 * dt;
                int dy = (int)scrollAccY, dx = (int)scrollAccX;
                if (dy != 0) { scrollAccY -= dy; mouse_event(0x0800, 0, 0, dy, UIntPtr.Zero); }
                if (dx != 0) { scrollAccX -= dx; mouse_event(0x1000, 0, 0, dx, UIntPtr.Zero); }
            }
        }

        void BrowserTextEntry()
        {
            if (web?.CoreWebView2 == null) return;
            audio.Play("select");
            // die Webansicht liegt immer ueber allem anderen, deshalb fuer die Eingabe kurz ausblenden
            browserHiddenForEntry = true;
            browserLayer.Visibility = Visibility.Collapsed;
            void Back()
            {
                browserHiddenForEntry = false;
                if (!browserOpen) return;
                browserLayer.Visibility = Visibility.Visible;
                web?.Focus();
            }
            OpenEntry("Text für das ausgewählte Feld", "", false, text =>
            {
                Back();
                if (text.Length == 0) return true;
                var js = "(function(t){var e=document.activeElement;if(!e||e===document.body)return false;e.focus();" +
                         "if(!document.execCommand('insertText',false,t)){e.value=(e.value||'')+t;e.dispatchEvent(new Event('input',{bubbles:true}));}" +
                         "var n=((e.name||'')+' '+(e.id||'')+' '+(e.getAttribute('aria-label')||'')+' '+(e.type||'')).toLowerCase();" +
                         "if(/search|such|query|^q /.test(n)&&e.form){e.form.requestSubmit?e.form.requestSubmit():e.form.submit();}" +
                         "return true;})(" + JsonSerializer.Serialize(text) + ")";
                Delay(120, async () =>
                {
                    try
                    {
                        var r = web == null ? "false" : await web.CoreWebView2.ExecuteScriptAsync(js);
                        if (r != "true") ShowToastOverBrowser("Erst ein Textfeld anklicken, dann X drücken.");
                    }
                    catch (Exception e) { Log.Write("Texteingabe: " + e.Message); }
                });
                return true;
            }, Back);
        }

        /// <summary>Hinweise kann man ueber der Webansicht nicht zeigen, deshalb in der Leiste oben.</summary>
        void ShowToastOverBrowser(string text)
        {
            if (!browserOpen) { ShowToast(text); return; }
            browserUrl.Text = text;
            Delay(3500, UpdateBrowserBar);
        }

        // ---------------------------------------------------------------- echte Eingaben an die Webansicht

        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out NativePoint p);
        [DllImport("user32.dll")] static extern void mouse_event(uint flags, int dx, int dy, int data, UIntPtr extra);
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [StructLayout(LayoutKind.Sequential)] struct NativePoint { public int X, Y; }

        static void PressKey(ushort vk, bool extended = false)
        {
            uint ext = extended ? 1u : 0u;
            keybd_event((byte)vk, 0, ext, UIntPtr.Zero);
            keybd_event((byte)vk, 0, ext | 2u, UIntPtr.Zero);
        }

        static void Click()
        {
            mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
            mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
        }
    }
}
