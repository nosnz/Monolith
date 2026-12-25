using System.Windows.Media;

namespace Konsole
{
    /// <summary>
    /// Home-Taste mitten im Spiel, wie auf der Konsole: Monolith kommt ueber das Spiel, das letzte Spielbild rueckt nach
    /// hinten und steht unscharf hinter dem Menue, das Spiel selbst steht vorne in der Reihe. Monolith greift dabei nie
    /// ins Spiel ein; viele Spiele pausieren von selbst, sobald ein anderes Fenster vorne ist.
    /// </summary>
    public partial class MainWindow
    {
        ImageSource gameShot, gameShotBlur;   // letztes Bild des laufenden Spiels
        string gameShotId;                    // zu welchem Spiel das Bild gehoert

        /// <summary>Hat das laufende Spiel ein Standbild?</summary>
        bool HasGameShot(Item it) => it != null && gameShot != null && it.Id == gameShotId && it == RunningItem;

        void HomeFromGame()
        {
            if (screen is Screen.Intro or Screen.Profile or Screen.PressAny) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            pad.StopAll();   // haengengebliebene Vibration (auch vom Spiel) sofort aus
            // Bild des Spiels holen, bevor Monolith davor erscheint
            var shot = CaptureScreen();
            var run = RunningItem;
            if (launchOpen) HideLaunch();
            if (passOpen) ClosePasscode(true);
            if (entryOpen) CloseEntry(true);
            if (popupOpen) ClosePopup(false);
            if (dialogOpen) CloseDialog();
            if (ccOpen) CloseCc();
            if (browserOpen)
            {
                // Browser war vorne in Monolith: ohne Effekt pausieren, er steht dann im Medienbereich
                browserLayer.Visibility = System.Windows.Visibility.Collapsed;
                browserOpen = false; browserSuspended = true; pad.StickAsDpad = true;
                ApplyAudioSettings();
            }
            gameShot = shot; gameShotBlur = null; gameShotId = shot != null ? run?.Id : null;
            // Zuerst nur die Karte zeigen und animieren, damit der Uebergang sofort und fluessig startet
            bool anim = PlayPauseOut(shot, null);
            BringToFront();
            audio.Play("close");
            long tFront = sw.ElapsedMilliseconds;

            void BuildHome()
            {
                var w = System.Diagnostics.Stopwatch.StartNew();
                GoHome();
                zone = Zone.Row;
                Sel = 0;
                BuildRow(false, run?.Id);
                RefreshFocus();
                if (shot != null && gameShot == shot)
                {
                    gameShotBlur = MakeBlurred(shot);
                    if (pauseBack != null && pauseBack.Source == shot) pauseBack.Source = gameShotBlur;   // Hintergrund der Karte weich machen
                }
                ApplyBackground();
                Log.Write($"Home-Taste im Spiel{(run != null ? ": " + run.Name : "")} (vorne nach {tFront} ms, Menü {w.ElapsedMilliseconds} ms, Bild {(shot == null ? "keins" : $"{shot.PixelWidth}x{shot.PixelHeight}")})");
            }
            // Menue erst aufbauen, waehrend die Karte kurz stillsteht (da faellt ein kurzer Haenger nicht auf)
            if (anim) Delay(560, BuildHome); else BuildHome();
        }

        /// <summary>Laufendes Spiel schliessen und danach das neue starten.</summary>
        async void SwitchGame(Item running, Item next)
        {
            if (dialogOpen) CloseDialog();
            ShowToast($"„{running.Name}“ wird geschlossen …");
            Log.Write($"Spielwechsel: {running.Name} -> {next.Name}");
            bool ok = await Running.QuitGame(running);
            if (!ok) { ShowToast($"„{running.Name}“ ließ sich nicht schließen."); return; }
            // Steam meldet das Ende etwas spaeter; kurz warten, damit der Start nicht abgelehnt wird
            for (int i = 0; i < 20 && Running.SteamAppId() == running.AppId && running.AppId != null; i++) await System.Threading.Tasks.Task.Delay(250);
            CheckRunning();
            gameShot = gameShotBlur = null; gameShotId = null;
            Launch(next);
        }

        /// <summary>Zurueck ins laufende Spiel: Karte waechst auf den ganzen Schirm, dann kommt das Spiel nach vorne.</summary>
        void ResumeGameAnimated(Item it)
        {
            audio.Play("select");
            void Go()
            {
                pad.StopAll();
                if (!Running.BringToFront(it)) { HidePauseLayer(); ShowToast($"„{it.Name}“ läuft gerade, aber das Fenster wurde nicht gefunden."); return; }
                Delay(300, HidePauseLayer);
            }
            if (!HasGameShot(it) || !PlayPauseIn(gameShot, gameShotBlur, Go)) Go();
        }
    }
}
