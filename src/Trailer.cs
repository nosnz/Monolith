using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Konsole
{
    /// <summary>
    /// Trailer als lebendiger Hintergrund: bleibt man auf einem Steam-Spiel stehen, laeuft nach kurzer Zeit dessen
    /// Trailer stumm hinter dem Menue (wie die Theme-Videos der Konsole). Standardmaessig aus, weil es Leistung kostet.
    /// Gesendet wird nur die Spiel-Nummer an den Steam-Store.
    /// </summary>
    public partial class MainWindow
    {
        Image trailer;
        int trailerToken;
        static readonly HttpClient TrailerHttp = new() { Timeout = TimeSpan.FromSeconds(8) };
        static readonly Dictionary<string, string> trailerUrls = new();

        Item trailerItem;   // Spiel, fuer das der Trailer laeuft oder geplant ist

        void ScheduleTrailer(Item it)
        {
            // der Hintergrund wird oft neu angestossen: fuer dasselbe Spiel nichts neu starten
            bool wanted = S.Trailers && it != null && it.Source == Source.Steam && it.AppId != null && screen == Screen.Home && !launchOpen && !HasGameShot(it);
            if (wanted && it == trailerItem) return;
            trailerItem = wanted ? it : null;
            int token = ++trailerToken;
            StopTrailer(true);
            if (!S.Trailers || it == null || it.Source != Source.Steam || it.AppId == null || screen != Screen.Home || launchOpen || HasGameShot(it)) return;
            Delay(2500, async () =>
            {
                if (token != trailerToken || SelItem != it || screen != Screen.Home || !IsActive) return;
                var url = await TrailerUrl(it.AppId);
                if (url == null || token != trailerToken || SelItem != it) return;
                PlayTrailer(url, token);
            });
        }

        static async System.Threading.Tasks.Task<string> TrailerUrl(string appId)
        {
            lock (trailerUrls) if (trailerUrls.TryGetValue(appId, out var u)) return u;
            string url = null;
            try
            {
                var json = await TrailerHttp.GetStringAsync($"https://store.steampowered.com/api/appdetails?appids={appId}&filters=movies");
                using var doc = JsonDocument.Parse(json);
                var data = doc.RootElement.GetProperty(appId);
                if (data.GetProperty("success").GetBoolean() && data.GetProperty("data").TryGetProperty("movies", out var movies) && movies.GetArrayLength() > 0)
                {
                    var m = movies[0];
                    if (m.TryGetProperty("mp4", out var mp4))   // aeltere Store-Daten: direkte MP4
                        url = mp4.TryGetProperty("480", out var low) ? low.GetString() : mp4.TryGetProperty("max", out var max) ? max.GetString() : null;
                    else if (m.TryGetProperty("dash_h264", out var dash))   // heute: nur noch Streams
                        url = await DashToFile(appId, dash.GetString());
                }
            }
            catch (Exception e) { Log.Write($"Trailer {appId}: {e.Message}"); }
            lock (trailerUrls) trailerUrls[appId] = url;
            return url;
        }

        /// <summary>
        /// Steam liefert Trailer als DASH-Stream (MP4-Stuecke). WPF kann das nicht direkt abspielen, deshalb werden die
        /// ersten ~30 Sekunden in 480p geladen und zu einer Datei zusammengesetzt (im Cache, einmal pro Spiel).
        /// </summary>
        static async System.Threading.Tasks.Task<string> DashToFile(string appId, string mpdUrl)
        {
            var dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppPaths.Name, "trailers");
            var file = System.IO.Path.Combine(dir, appId + ".mp4");
            if (System.IO.File.Exists(file) && new System.IO.FileInfo(file).Length > 100_000) return file;
            var mpd = await TrailerHttp.GetStringAsync(mpdUrl);
            // passende Videospur: 854x480, sonst die kleinste
            var reps = System.Text.RegularExpressions.Regex.Matches(mpd, "<Representation id=\"(\\d+)\" mimeType=\"video/mp4\"[^>]*width=\"(\\d+)\"[^>]*>\\s*<SegmentTemplate[^>]*initialization=\"([^\"]+)\"[^>]*media=\"([^\"]+)\"[^>]*startNumber=\"(\\d+)\"");
            if (reps.Count == 0) return null;
            System.Text.RegularExpressions.Match pick = null;
            foreach (System.Text.RegularExpressions.Match r in reps)
                if (pick == null || Math.Abs(int.Parse(r.Groups[2].Value) - 854) < Math.Abs(int.Parse(pick.Groups[2].Value) - 854)) pick = r;
            var id = pick.Groups[1].Value;
            var baseUrl = mpdUrl.Split('?')[0];
            baseUrl = baseUrl.Substring(0, baseUrl.LastIndexOf('/') + 1);
            string U(string t, int n) => baseUrl + t.Replace("$RepresentationID$", id).Replace("$Number%05d$", n.ToString("00000"));
            System.IO.Directory.CreateDirectory(dir);
            var tmp = file + ".tmp";
            await using (var fs = System.IO.File.Create(tmp))
            {
                await fs.WriteAsync(await TrailerHttp.GetByteArrayAsync(U(pick.Groups[3].Value, 0)));
                int start = int.Parse(pick.Groups[5].Value);
                for (int n = start; n < start + 10; n++)   // 10 Stuecke a 3 s
                {
                    try { await fs.WriteAsync(await TrailerHttp.GetByteArrayAsync(U(pick.Groups[4].Value, n))); }
                    catch { break; }   // Trailer ist kuerzer
                }
            }
            System.IO.File.Move(tmp, file, true);
            return file;
        }

        // Der Windows-Player (Media Foundation) kann die Steam-Trailer abspielen, der alte WPF-Player nicht.
        // Er liefert Bilder ueber den "Frame-Server"; die werden in ein WriteableBitmap kopiert (480p, ~24 Bilder/s).
        Windows.Media.Playback.MediaPlayer trailerPlayer;
        Windows.Media.VideoFrame trailerFrame;
        System.Windows.Media.Imaging.WriteableBitmap trailerBitmap;
        byte[] trailerPixels;
        volatile bool trailerBusy;
        DateTime trailerLast;

        Image trailerOut;   // wohin die Bilder gehen: Hintergrund der Startseite oder das Video auf der Store-Spielseite

        void PlayTrailer(string url, int token, Image target = null, bool muted = true)
        {
            if (trailer == null)
            {
                trailer = new Image { Stretch = Stretch.UniformToFill, Opacity = 0, IsHitTestVisible = false };
                bgHost.Children.Add(trailer);
                Panel.SetZIndex(trailer, 10);   // ueber den Titelbildern (die beim Ueberblenden Ebene 1 und 2 bekommen)
            }
            DisposeTrailerPlayer();
            trailerOut = target ?? trailer;
            trailerBitmap = null;   // neues Ziel bekommt ein eigenes Bild
            var p = new Windows.Media.Playback.MediaPlayer { IsMuted = muted, IsLoopingEnabled = true, IsVideoFrameServerEnabled = true, AutoPlay = true };
            p.VideoFrameAvailable += (sender, _) =>
            {
                if (trailerBusy || (DateTime.Now - trailerLast).TotalMilliseconds < 40) return;   // hoechstens ~24 Bilder/s
                trailerBusy = true; trailerLast = DateTime.Now;
                _ = CopyTrailerFrame(sender, token);
            };
            p.MediaFailed += (_, e) => Dispatcher.BeginInvoke(() => { Log.Write("Trailer: " + e.ErrorMessage); StopTrailer(); });
            trailerPlayer = p;
            p.Source = Windows.Media.Core.MediaSource.CreateFromUri(new Uri(url));
        }

        async System.Threading.Tasks.Task CopyTrailerFrame(Windows.Media.Playback.MediaPlayer p, int token)
        {
            try
            {
                int w = (int)p.PlaybackSession.NaturalVideoWidth, h = (int)p.PlaybackSession.NaturalVideoHeight;
                if (w == 0 || h == 0) return;
                if (trailerFrame == null || trailerFrame.Direct3DSurface.Description.Width != w)
                    trailerFrame = Windows.Media.VideoFrame.CreateAsDirect3D11SurfaceBacked(Windows.Graphics.DirectX.DirectXPixelFormat.B8G8R8A8UIntNormalized, w, h);
                p.CopyFrameToVideoSurface(trailerFrame.Direct3DSurface);
                using var sb = await Windows.Graphics.Imaging.SoftwareBitmap.CreateCopyFromSurfaceAsync(trailerFrame.Direct3DSurface, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied);
                var buf = new Windows.Storage.Streams.Buffer((uint)(w * h * 4));
                sb.CopyToBuffer(buf);
                var px = trailerPixels != null && trailerPixels.Length == buf.Length ? trailerPixels : new byte[buf.Length];
                using (var r = Windows.Storage.Streams.DataReader.FromBuffer(buf)) r.ReadBytes(px);
                trailerPixels = px;
                await Dispatcher.InvokeAsync(() =>
                {
                    var outImg = trailerOut;
                    if (token != trailerToken || outImg == null) return;
                    if (trailerBitmap == null || trailerBitmap.PixelWidth != w || trailerBitmap.PixelHeight != h)
                    {
                        trailerBitmap = new System.Windows.Media.Imaging.WriteableBitmap(w, h, 96, 96, PixelFormats.Pbgra32, null);
                        outImg.Source = trailerBitmap;
                    }
                    trailerBitmap.WritePixels(new Int32Rect(0, 0, w, h), px, w * 4, 0);
                    if (outImg.Opacity < 0.01 && !trailerFading) { trailerFading = true; U.To(outImg, OpacityProperty, outImg == trailer ? 0.85 : 1, 800, U.Soft, 0, null, () => trailerFading = false); }
                });
            }
            catch (Exception e) { Log.Write("Trailer-Bild: " + e.Message); }
            finally { trailerBusy = false; }
        }

        bool trailerFading;

        void DisposeTrailerPlayer()
        {
            var p = trailerPlayer;
            trailerPlayer = null;
            if (p == null) return;
            try { p.Pause(); p.Source = null; p.Dispose(); } catch { }
        }

        void StopTrailer() => StopTrailer(false);

        void StopTrailer(bool keepItem)
        {
            if (!keepItem) trailerItem = null;   // von aussen gestoppt: beim naechsten Mal wieder starten
            DisposeTrailerPlayer();
            if (trailer == null) return;
            var t = trailer;
            U.To(t, OpacityProperty, 0, 400, U.Soft);
        }
    }
}
