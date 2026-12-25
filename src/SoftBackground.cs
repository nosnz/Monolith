using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace Konsole
{
    /// <summary>
    /// Weicher Hintergrund hinter Bibliothek, Einstellungen, Galerie usw. ohne Leistungseinbruch:
    /// Statt das ganze Bild in jedem Frame mit einem Shader weichzuzeichnen (bei 4K sehr teuer), wird einmal eine
    /// kleine, bereits unscharfe Kopie des Titelbilds berechnet und nur noch darueber eingeblendet.
    /// Nur wenn kein Titelbild sichtbar ist (animierte Hintergruende), wird wie bisher live weichgezeichnet.
    /// </summary>
    public partial class MainWindow
    {
        Image bgSoft;
        double softRadius;
        readonly Dictionary<(ImageSource, int), BitmapSource> softCache = new();

        void BuildSoftLayer()
        {
            bgSoft = new Image
            {
                Stretch = Stretch.UniformToFill, VerticalAlignment = VerticalAlignment.Top, Opacity = 0, IsHitTestVisible = false,
                RenderTransformOrigin = bgHost.RenderTransformOrigin, RenderTransform = bgHost.RenderTransform,   // gleicher langsamer Zoom
            };
            RenderOptions.SetBitmapScalingMode(bgSoft, BitmapScalingMode.Linear);
        }

        /// <summary>Hintergrund weich (radius &gt; 0) oder wieder scharf (0) machen.</summary>
        void BlurBg(double radius, double ms, double delay = 0)
        {
            softRadius = radius;
            var front = bgAFront ? bgA : bgB;
            var src = radius > 0 && !bootWaves && front.Opacity > 0.5 ? front.Source : null;
            var soft = src != null ? SoftCopy(src, radius) : null;
            if (soft != null)
            {
                bgSoft.Source = soft;
                U.To(bgSoft, OpacityProperty, 1, ms, U.Soft, delay);
                U.To(bgBlur, BlurEffect.RadiusProperty, 0, ms, U.Soft, delay);
            }
            else
            {
                U.To(bgSoft, OpacityProperty, 0, ms, U.Soft, delay);
                U.To(bgBlur, BlurEffect.RadiusProperty, radius, ms, U.Soft, delay);
            }
        }

        /// <summary>Nach einem Bildwechsel im Hintergrund die weiche Kopie nachziehen.</summary>
        void UpdateSoftAfterBackground(ImageSource src)
        {
            if (softRadius <= 0 || bgSoft.Opacity <= 0.01) return;
            var soft = src != null ? SoftCopy(src, softRadius) : null;
            if (soft == null)
            {
                // kein Bild mehr: zurueck zum Live-Weichzeichnen des animierten Hintergrunds
                U.To(bgSoft, OpacityProperty, 0, 500, U.Soft);
                U.To(bgBlur, BlurEffect.RadiusProperty, softRadius, 500, U.Soft);
                return;
            }
            bgSoft.Source = soft;
        }

        BitmapSource SoftCopy(ImageSource src, double radius)
        {
            try
            {
                if (src is not BitmapSource bs || bs.PixelWidth == 0) return null;
                var key = (src, (int)radius);
                if (softCache.TryGetValue(key, out var hit)) return hit;
                const int w = 480;
                int h = Math.Max(1, (int)Math.Round((double)w * bs.PixelHeight / bs.PixelWidth));
                double r = Math.Max(2, radius * w / W);
                double pad = r * 2;
                // Bild etwas groesser zeichnen, damit die Raender beim Weichzeichnen nicht dunkel auslaufen
                var img = new Image { Source = src, Stretch = Stretch.Fill, Width = w + 2 * pad, Height = h + 2 * pad, Effect = new BlurEffect { Radius = r, KernelType = KernelType.Gaussian } };
                var host = new Canvas { Width = w, Height = h, ClipToBounds = true, Children = { img } };
                Canvas.SetLeft(img, -pad); Canvas.SetTop(img, -pad);
                host.Measure(new Size(w, h)); host.Arrange(new Rect(0, 0, w, h));
                var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(host);
                rtb.Freeze();
                if (softCache.Count > 12) softCache.Clear();
                softCache[key] = rtb;
                return rtb;
            }
            catch (Exception e) { Log.Write("Weicher Hintergrund: " + e.Message); return null; }
        }
    }
}
