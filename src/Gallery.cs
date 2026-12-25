using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Konsole
{
    /// <summary>Screenshots (View-Taste, auch waehrend ein Spiel laeuft) und die Medien-Galerie.</summary>
    public sealed partial class MainWindow
    {
        static string ShotDir => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), AppPaths.Name);

        Canvas galleryView, galleryGrid; TranslateTransform galleryShift; TextBlock galleryCount, galleryEmpty; StackPanel galleryEmptyBox;
        readonly List<(Grid root, Border ring, ScaleTransform scale, string file)> shots = new();
        int shotIdx;
        Grid viewer; Image viewerImg; MediaElement viewerVideo; TextBlock viewerName; bool viewerOpen, videoPaused;
        bool ViewerOnClip => viewerOpen && shotIdx < shots.Count && IsClip(shots[shotIdx].file);
        const double ShotW = 415, ShotH = 233, ShotGap = 18;
        const int ShotCols = 4;
        double lastShot;

        /// <summary>Clips der Windows-Aufnahme (Xbox Game Bar) landen hier.</summary>
        static string ClipDir
        {
            get
            {
                if (Demo.On) return System.IO.Path.Combine(AppPaths.Data, "clips");   // keine echten Clips im Demo-Modus
                try
                {
                    using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\GameDVR");
                    if (k?.GetValue("AppCaptureFolder") is string custom && Directory.Exists(custom)) return custom;
                }
                catch { }
                return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Captures");
            }
        }

        static bool IsClip(string f) => f.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase);

        static List<string> GalleryFiles()
        {
            var all = new List<string>();
            try
            {
                if (Directory.Exists(ShotDir))
                    all.AddRange(Directory.EnumerateFiles(ShotDir).Where(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)));
                var clips = ClipDir;
                if (Directory.Exists(clips)) all.AddRange(Directory.EnumerateFiles(clips, "*.mp4"));
            }
            catch { }
            return all.OrderByDescending(File.GetLastWriteTimeUtc).ToList();
        }

        /// <summary>Spielname aus dem Dateinamen: Monolith "Spiel_2026-..." oder Game Bar "Spiel 2026-11-29 14-03-22".</summary>
        static string ShotTitle(string f)
        {
            var name = System.IO.Path.GetFileNameWithoutExtension(f);
            if (!IsClip(f)) return name.Split('_')[0];
            var m = System.Text.RegularExpressions.Regex.Match(name, @"^(.*?)\s+\d{4}[-.]\d{2}[-.]\d{2}");
            return (m.Success ? m.Groups[1].Value : name).Trim();
        }

        // ---------------------------------------------------------------- Aufnahme

        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);

        [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, int rop);
        [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int mode);

        /// <summary>
        /// Bild des ganzen Hauptbildschirms (auch ein Spiel im randlosen Vollbild), sonst null.
        /// maxWidth verkleinert gleich beim Abgreifen (schnell, z. B. fuer den Pausen-Effekt).
        /// </summary>
        static BitmapSource CaptureScreen(int maxWidth = 0)
        {
            int sw = GetSystemMetrics(0), sh = GetSystemMetrics(1);
            int w = sw, h = sh;
            if (maxWidth > 0 && sw > maxWidth) { w = maxWidth; h = (int)Math.Round((double)sh * maxWidth / sw); }
            var sdc = GetDC(IntPtr.Zero);
            var mdc = CreateCompatibleDC(sdc);
            var bmp = CreateCompatibleBitmap(sdc, w, h);
            var old = SelectObject(mdc, bmp);
            try
            {
                if (w == sw) BitBlt(mdc, 0, 0, w, h, sdc, 0, 0, 0x00CC0020 | 0x40000000);
                else { SetStretchBltMode(mdc, 4); StretchBlt(mdc, 0, 0, w, h, sdc, 0, 0, sw, sh, 0x00CC0020 | 0x40000000); }
                SelectObject(mdc, old);
                var src = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            catch (Exception e) { Log.Write("Screenshot: " + e.Message); return null; }
            finally { DeleteObject(bmp); DeleteDC(mdc); ReleaseDC(IntPtr.Zero, sdc); }
        }

        void TakeScreenshot()
        {
            double now = clock.Elapsed.TotalSeconds;
            if (now - lastShot < 1) return;
            lastShot = now;
            var src = CaptureScreen();
            if (src == null) return;

            string game = !IsActive && launchedItem != null ? launchedItem.Name : "Monolith";
            foreach (var c in System.IO.Path.GetInvalidFileNameChars()) game = game.Replace(c, '_');
            var file = System.IO.Path.Combine(ShotDir, $"{game}_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.png");
            audio.Play("capture");
            if (S.Vibration && S.TriggerHaptics && pad.HasWgi && IsActive) pad.Vibrate(now, 0.1, 0, 0, 0.9, 0.06);   // Ausloeser-Klick
            else Rumble(0.4, 0.12);
            Task.Run(() =>
            {
                try
                {
                    Directory.CreateDirectory(ShotDir);
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(src));
                    using var fs = File.Create(file);
                    enc.Save(fs);
                }
                catch (Exception e) { Log.Write("Screenshot speichern: " + e.Message); }
            }).ContinueWith(_ => Dispatcher.Invoke(() =>
            {
                st.Stats.Screenshots++; st.Save();
                Notify($"Screenshot gespeichert: {System.IO.Path.GetFileName(file)}", IsActive, "toast");
                if (screen == Screen.Gallery) RenderGallery();
                CheckTrophies();
            }));
        }

        // ---------------------------------------------------------------- Galerie

        void BuildGallery()
        {
            galleryView = NewPage(false);
            var head = U.Text("Aufnahmen", 36, FontWeights.SemiBold);
            U.Place(head, HX, 60);
            galleryView.Children.Add(head);
            galleryCount = U.Text("", 20, FontWeights.Normal, U.White(0.65));
            U.Place(galleryCount, HX, 118);
            galleryView.Children.Add(galleryCount);

            var vp = new Canvas { Width = W - 2 * HX + 40, Height = H - 150 - 100, ClipToBounds = true };
            U.Place(vp, HX - 20, 160);
            galleryShift = new TranslateTransform();
            galleryGrid = new Canvas { RenderTransform = galleryShift };
            U.Place(galleryGrid, 20, 16);
            vp.Children.Add(galleryGrid);
            galleryView.Children.Add(vp);

            // leerer Zustand: mittig, mit Symbol, wie auf einer Konsole
            galleryEmpty = U.Text("Drücke die View-Taste am Controller, auch mitten im Spiel.", 22, FontWeights.Normal, U.White(0.6));
            galleryEmpty.HorizontalAlignment = HorizontalAlignment.Center; galleryEmpty.Margin = new Thickness(0, 12, 0, 0);
            var emptyTitle = U.Text("Noch keine Screenshots", 34, FontWeights.Normal);
            emptyTitle.HorizontalAlignment = HorizontalAlignment.Center; emptyTitle.Margin = new Thickness(0, 34, 0, 0);
            var camera = new Border
            {
                Width = 140, Height = 140, CornerRadius = new CornerRadius(70), Background = U.White(0.08),
                HorizontalAlignment = HorizontalAlignment.Center, Child = U.Icon(U.IcCamera, 60, U.White(0.75)),
            };
            galleryEmptyBox = new StackPanel { Width = W, Children = { camera, emptyTitle, galleryEmpty } };
            U.Place(galleryEmptyBox, 0, 330);
            galleryView.Children.Add(galleryEmptyBox);

            // Vollbild-Ansicht
            viewerImg = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(G, 70, G, 120) };
            viewerName = U.Text("", 22, FontWeights.Normal, U.White(0.8));
            viewerName.VerticalAlignment = VerticalAlignment.Bottom; viewerName.Margin = new Thickness(G, 0, 0, 40);
            viewerVideo = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close, Stretch = Stretch.Uniform, Margin = new Thickness(G, 70, G, 120), Visibility = Visibility.Collapsed };
            viewerVideo.MediaEnded += (_, _) => { viewerVideo.Position = TimeSpan.Zero; viewerVideo.Pause(); videoPaused = true; UpdateHints(); };
            viewerVideo.MediaFailed += (_, e) => { Log.Write("Clip abspielen: " + e.ErrorException?.Message); ShowToast("Clip kann nicht abgespielt werden."); };
            viewer = new Grid { Visibility = Visibility.Collapsed, Background = U.Black(0.92), Children = { viewerImg, viewerVideo, viewerName } };
            viewer.MouseLeftButtonUp += (_, _) => CloseViewer();
            stage.Children.Add(viewer);
        }

        void OpenGallery()
        {
            GoHome();
            if (screen != Screen.Home) return;
            if (galleryView == null) BuildGallery();
            EnterPage(Screen.Gallery, galleryView);
            RenderGallery();   // Auswahl bleibt, wo sie war
        }

        void CloseGallery()
        {
            if (screen == Screen.Gallery) LeavePage(Screen.Gallery, galleryView);
        }

        void RenderGallery()
        {
            galleryGrid.Children.Clear(); shots.Clear();
            var files = GalleryFiles();
            int clipCount = files.Count(IsClip), shotCount = files.Count - clipCount;
            galleryCount.Text = (shotCount == 1 ? "1 Screenshot" : $"{shotCount} Screenshots") + (clipCount == 0 ? "" : clipCount == 1 ? " · 1 Clip" : $" · {clipCount} Clips");
            galleryEmptyBox.Visibility = files.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            for (int i = 0; i < files.Count; i++)
            {
                var f = files[i];
                var ring = new Border { Margin = new Thickness(-7), BorderThickness = new Thickness(4), BorderBrush = U.Focus, CornerRadius = new CornerRadius(8), Opacity = 0 };
                var img = new Border { CornerRadius = R4, Background = U.White(0.08) };
                var scale = new ScaleTransform(1, 1);
                var date = U.Text(File.GetLastWriteTime(f).ToString(Fmt("d. MMM yyyy, HH:mm", "MMM d, yyyy, HH:mm"), De), 17, FontWeights.Normal, U.White(0.55));
                date.Margin = new Thickness(2, ShotH + 12, 0, 0);
                var title = U.Text(ShotTitle(f), 19, FontWeights.Normal);
                title.Margin = new Thickness(2, ShotH + 34, 0, 0); title.TextTrimming = TextTrimming.CharacterEllipsis; title.Width = ShotW;
                var box = new Grid { Width = ShotW, Height = ShotH, RenderTransform = scale, RenderTransformOrigin = new Point(0.5, 0.5), VerticalAlignment = VerticalAlignment.Top, Children = { ring, img } };
                if (IsClip(f))
                {
                    // Abspiel-Zeichen wie auf der Konsole
                    box.Children.Add(new Border
                    {
                        Width = 64, Height = 64, CornerRadius = new CornerRadius(32), Background = U.Black(0.55),
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                        Child = new TextBlock { Text = "▶", FontSize = 26, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 0, 2) },
                    });
                }
                var g = new Grid { Width = ShotW, Height = ShotH + 64, Cursor = Cursors.Hand, Children = { box, date, title } };
                U.Place(g, (i % ShotCols) * (ShotW + ShotGap), (i / ShotCols) * (ShotH + 64 + ShotGap));
                int idx = i;
                g.MouseLeftButtonUp += (_, _) => { shotIdx = idx; UpdateGalleryFocus(); OpenViewer(); };
                galleryGrid.Children.Add(g);
                shots.Add((g, ring, scale, f));
                LoadThumb(img, f);
            }
            shotIdx = Math.Clamp(shotIdx, 0, Math.Max(0, shots.Count - 1));
            UpdateGalleryFocus();
        }

        static async void LoadThumb(Border target, string file)
        {
            if (IsClip(file)) { LoadClipThumb(target, file); return; }
            var src = await Task.Run(() =>
            {
                try
                {
                    var bi = new BitmapImage();
                    bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.UriSource = new Uri(file); bi.DecodePixelWidth = 440; bi.EndInit();
                    bi.Freeze();
                    return (ImageSource)bi;
                }
                catch { return null; }
            });
            if (src != null) target.Background = new ImageBrush(src) { Stretch = Stretch.UniformToFill };
        }

        /// <summary>Vorschaubild eines Videos von Windows (dasselbe wie im Explorer).</summary>
        static async void LoadClipThumb(Border target, string file)
        {
            try
            {
                var sf = await Windows.Storage.StorageFile.GetFileFromPathAsync(file);
                using var thumb = await sf.GetThumbnailAsync(Windows.Storage.FileProperties.ThumbnailMode.VideosView, 440);
                if (thumb == null) return;
                var ms = new MemoryStream();
                using (var s = thumb.AsStreamForRead()) await s.CopyToAsync(ms);
                ms.Position = 0;
                var bi = new BitmapImage();
                bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.StreamSource = ms; bi.EndInit(); bi.Freeze();
                target.Background = new ImageBrush(bi) { Stretch = Stretch.UniformToFill };
            }
            catch (Exception e) { Log.Write("Clip-Vorschau: " + e.Message); }
        }

        void UpdateGalleryFocus()
        {
            if (galleryView == null) return;
            bool overlay = ccOpen || dialogOpen || popupOpen || viewerOpen;
            for (int i = 0; i < shots.Count; i++)
            {
                bool f = !overlay && i == shotIdx;
                U.To(shots[i].ring, OpacityProperty, f ? 1 : 0, 200, U.Soft);
                U.To(shots[i].scale, ScaleTransform.ScaleXProperty, f ? 1.04 : 1, 350);
                U.To(shots[i].scale, ScaleTransform.ScaleYProperty, f ? 1.04 : 1, 350);
            }
            double rowH = ShotH + 64 + ShotGap, vh = H - 150 - 100 - 30;
            double top = (shotIdx / ShotCols) * rowH, off = galleryShift.Y;
            if (top + off < 0) off = -top;
            else if (top + ShotH + 64 + off > vh) off = vh - top - ShotH - 64;
            U.To(galleryShift, TranslateTransform.YProperty, off, 500);
            UpdateHints();
        }

        void GalleryInput(Btn b)
        {
            int n = shots.Count;
            if (b == Btn.B) { CloseGallery(); return; }
            if (b == Btn.X) { Directory.CreateDirectory(ShotDir); OpenUri(ShotDir); return; }
            if (n == 0) { if (b != Btn.A) audio.Play("edge"); return; }
            int col = shotIdx % ShotCols, next = shotIdx;
            switch (b)
            {
                case Btn.Left: next = col > 0 ? shotIdx - 1 : -1; break;
                case Btn.Right: next = col < ShotCols - 1 && shotIdx + 1 < n ? shotIdx + 1 : -1; break;
                case Btn.Up: next = shotIdx >= ShotCols ? shotIdx - ShotCols : -1; break;
                case Btn.Down: next = shotIdx + ShotCols < n ? shotIdx + ShotCols : (shotIdx / ShotCols < (n - 1) / ShotCols ? n - 1 : -1); break;
                case Btn.A: audio.Play("select"); OpenViewer(); return;
                case Btn.Y: DeleteShot(); return;
                default: return;
            }
            if (next < 0) { audio.Play("edge"); return; }
            shotIdx = next; audio.Play("move"); UpdateGalleryFocus();
        }

        void OpenViewer()
        {
            if (shotIdx >= shots.Count) return;
            viewerOpen = true;
            ShowViewerImage();
            viewer.Visibility = Visibility.Visible;
            U.To(viewer, OpacityProperty, 1, 300, U.Soft, 0, 0);
            UpdateGalleryFocus();
        }

        void ShowViewerImage()
        {
            var f = shots[shotIdx].file;
            StopViewerVideo();
            if (IsClip(f))
            {
                // Clip mit Ton abspielen; Monoliths Musik pausiert solange
                viewerImg.Source = null;
                viewerVideo.Visibility = Visibility.Visible;
                viewerVideo.Source = new Uri(f);
                viewerVideo.Play(); videoPaused = false;
                audio.SetPaused(true);
            }
            else
            {
                try
                {
                    var bi = new BitmapImage();
                    bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.UriSource = new Uri(f); bi.DecodePixelWidth = 2560; bi.EndInit();
                    viewerImg.Source = bi;
                }
                catch { viewerImg.Source = null; }
            }
            viewerName.Text = $"{System.IO.Path.GetFileName(f)}   ·   {shotIdx + 1} von {shots.Count}";
            U.To(viewerImg, OpacityProperty, 1, 300, U.Soft, 0, 0.3);
        }

        void CloseViewer()
        {
            if (!viewerOpen) return;
            viewerOpen = false;
            StopViewerVideo();
            audio.Play("back");
            U.To(viewer, OpacityProperty, 0, 220, U.Soft, 0, null, () => { if (!viewerOpen) viewer.Visibility = Visibility.Collapsed; });
            UpdateGalleryFocus();
        }

        void StopViewerVideo()
        {
            if (viewerVideo == null || viewerVideo.Source == null) return;
            viewerVideo.Stop(); viewerVideo.Source = null; viewerVideo.Visibility = Visibility.Collapsed;
            audio.SetPaused(!IsActive);
        }

        void ViewerInput(Btn b)
        {
            switch (b)
            {
                case Btn.A when ViewerOnClip:
                    if (videoPaused) viewerVideo.Play(); else viewerVideo.Pause();
                    videoPaused = !videoPaused; audio.Play("select"); UpdateHints(); return;
                case Btn.B: case Btn.A: CloseViewer(); return;
                case Btn.Left: case Btn.Right:
                    int n = Math.Clamp(shotIdx + (b == Btn.Left ? -1 : 1), 0, Math.Max(0, shots.Count - 1));
                    if (n == shotIdx) { audio.Play("edge"); return; }
                    shotIdx = n; audio.Play("move"); ShowViewerImage(); return;
                case Btn.Y: DeleteShot(); return;
            }
        }

        void DeleteShot()
        {
            if (shotIdx >= shots.Count) return;
            var f = shots[shotIdx].file;
            // Vollbild-Ansicht zuerst schliessen, damit der Dialog sichtbar ist
            if (viewerOpen) { viewerOpen = false; StopViewerVideo(); viewer.Visibility = Visibility.Collapsed; }
            Confirm(IsClip(f) ? "Clip löschen" : "Screenshot löschen", $"„{System.IO.Path.GetFileName(f)}“ in den Papierkorb verschieben?", "Löschen", () =>
            {
                try
                {
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(f, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                        Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                }
                catch (Exception e) { Log.Write("Löschen: " + e.Message); ShowToast("Konnte nicht gelöscht werden."); }
                RenderGallery();
            });
        }
    }
}
