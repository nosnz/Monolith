using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Konsole
{
    /// <summary>Bildschirmschoner mit wandernder Uhr und Energiesparmodus nach Inaktivitaet.</summary>
    public sealed partial class MainWindow
    {
        double lastInput;
        bool saverOn, sleptThisIdle;
        Grid saver; Canvas saverCanvas; StackPanel saverBox; TextBlock saverClock, saverDate;
        Point lastMouse;
        double saverX = 0.3, saverY = 0.4, saverVx = 0.012, saverVy = 0.009;

        void BuildSaver()
        {
            saverClock = U.Text("", 120, FontWeights.UltraLight);
            saverDate = U.Text("", 30, FontWeights.Light, U.White(0.6));
            saverBox = new StackPanel { Children = { saverClock, saverDate } };
            saverCanvas = new Canvas { Width = W, Height = H, Children = { saverBox } };
            saver = new Grid { Background = Brushes.Black, Visibility = Visibility.Collapsed, Children = { new Viewbox { Child = saverCanvas } } };
            root.Children.Add(saver);
            MouseMove += (_, e) =>
            {
                var p = e.GetPosition(this);
                if (Math.Abs(p.X - lastMouse.X) + Math.Abs(p.Y - lastMouse.Y) < 6) return;
                lastMouse = p;
                lastInput = clock.Elapsed.TotalSeconds;
                if (saverOn) HideSaver();
            };
            MouseDown += (_, _) => { lastInput = clock.Elapsed.TotalSeconds; if (saverOn) HideSaver(); };
        }

        void IdleTick(double now)
        {
            if (screen is Screen.Intro || launchOpen) { lastInput = now; return; }
            double idle = now - lastInput;
            if (idle < 2) sleptThisIdle = false;
            if (!saverOn && S.ScreenSaver > 0 && idle > S.ScreenSaver * 60) ShowSaver();
            if (S.AutoSleep > 0 && !sleptThisIdle && idle > S.AutoSleep * 60)
            {
                sleptThisIdle = true;
                Log.Write("Energiesparmodus nach Inaktivität");
                SetSuspendState(false, false, false);
            }
            if (saverOn)
            {
                // Uhr langsam ueber den Bildschirm wandern lassen (gegen Einbrennen)
                saverX += saverVx / 60; saverY += saverVy / 60;
                if (saverX < 0.02 || saverX > 0.62) saverVx = -saverVx;
                if (saverY < 0.05 || saverY > 0.72) saverVy = -saverVy;
                U.Place(saverBox, saverX * W, saverY * H);
            }
        }

        void ShowSaver()
        {
            saverOn = true;
            TickClock();
            saver.Visibility = Visibility.Visible;
            U.To(saver, OpacityProperty, 1, 2500, U.Soft, 0, 0);
            audio.SetPaused(true);
            Cursor = Cursors.None;
        }

        void HideSaver()
        {
            saverOn = false;
            lastInput = clock.Elapsed.TotalSeconds;
            U.To(saver, OpacityProperty, 0, 500, U.Soft, 0, null, () => { if (!saverOn) saver.Visibility = Visibility.Collapsed; });
            audio.SetPaused(!IsActive);
            Cursor = padMode ? Cursors.None : null;
        }
    }
}
