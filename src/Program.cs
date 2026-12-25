using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;

namespace Konsole
{
    /// <summary>Ordnernamen fuer Daten. Mit --dev laeuft eine getrennte Testkopie neben dem normalen Monolith.</summary>
    public static class AppPaths
    {
        public const string Product = "Monolith";
        public static bool Dev;
        public static string DevSuffix = "-Dev";   // --clean: eigener, leerer Testordner (wie eine neue Installation)
        public static string Name => Dev ? Product + DevSuffix : Product;
        public static string Data => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Name);

    }

    public static class Program
    {
        /// <summary>
        /// Schwarzes Vollbild-Startbild: Windows zeigt es sofort, noch bevor WPF fertig geladen ist.
        /// So wird der Bildschirm beim Start direkt schwarz wie bei einer Konsole, statt noch den Desktop zu zeigen.
        /// </summary>
        public static SplashScreen Splash;

        static void ShowSplash()
        {
            try { Splash = new SplashScreen("splash.png"); Splash.Show(false, true); }
            catch (Exception e) { Log.Write("Startbild: " + e.Message); Splash = null; }
        }

        public static void CloseSplash()
        {
            try { Splash?.Close(TimeSpan.Zero); } catch { }
            Splash = null;
        }

        public static double SinceProcessStart => (DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds;

        [STAThread]
        public static void Main(string[] args)
        {
            int mu = Array.IndexOf(args, "--musik");
            if (mu >= 0 && mu + 1 < args.Length) { Audio.RenderFiles(Path.GetFullPath(args[mu + 1]), 120); return; }
            AppPaths.Dev = args.Contains("--dev") || args.Contains("--clean");
            if (args.Contains("--clean")) AppPaths.DevSuffix = "-Clean";
            Audio.Muted = args.Contains("--mute");
            if (args.Contains("--demo"))
            {
                // Demo-Modus: Beispielspieler in eigenem, leerem Ordner (siehe Demo.cs)
                Demo.On = true; AppPaths.Dev = true; AppPaths.DevSuffix = "-Demo"; Audio.Muted = true;
                int i = Array.IndexOf(args, "--shots");
                if (i >= 0 && i + 1 < args.Length) Demo.ShotsDir = Path.GetFullPath(args[i + 1]);
                // Fotomodus in zwei Haelften (--part 1 / --part 2), die gleichzeitig laufen koennen: jede mit eigenem Datenordner
                int k = Array.IndexOf(args, "--part");
                if (k >= 0 && k + 1 < args.Length) { Demo.Part = args[k + 1] == "2" ? 2 : 1; AppPaths.DevSuffix += Demo.Part; }
            }
            Demo.Walk = args.Contains("--walk") && AppPaths.Dev;   // Bedientest, nur mit --demo oder --dev
            if (Demo.Walk) { Audio.Muted = true; if (Demo.On) AppPaths.DevSuffix = "-Demo3"; int w = Array.IndexOf(args, "--walk"); Demo.ShotsDir = Path.GetFullPath(args[w + 1]); }
            if (args.Contains("--timing")) Log.Write($"Timing: Main nach {SinceProcessStart:0} ms");
            Mutex mutex = null;
            EventWaitHandle show = null;
            if (!AppPaths.Dev)
            {
                mutex = new Mutex(true, "Monolith.SingleInstance.b81d4e", out bool first);
                show = new EventWaitHandle(false, EventResetMode.AutoReset, "Monolith.Show.b81d4e");
                // Neustart (z. B. nach Sprachwechsel): warten, bis die alte Instanz beendet ist
                if (!first && args.Contains("--restart"))
                {
                    try { first = mutex.WaitOne(8000); } catch (AbandonedMutexException) { first = true; }
                }
                if (!first)
                {
                    // laeuft schon: das vorhandene Fenster nach vorne holen lassen
                    show.Set();
                    return;
                }
                ShowSplash();
            }
            else
            {
                if (Demo.ShotsDir == null) ShowSplash();
                // Testkopie startet mit einer Kopie der echten Einstellungen, schreibt aber nur in ihren eigenen Ordner
                try
                {
                    Directory.CreateDirectory(AppPaths.Data);
                    var real = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppPaths.Product, "state.json");
                    var dev = Path.Combine(AppPaths.Data, "state.json");
                    if (File.Exists(real) && args.Contains("--fresh-copy")) File.Copy(real, dev, true);
                }
                catch { }
            }

            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            app.DispatcherUnhandledException += (_, e) =>
            {
                Log.Write("Unerwarteter Fehler: " + e.Exception);
                e.Handled = true;
            };
            // Absturzschutz: Fehler ausserhalb der Oberflaeche beenden das Programm. Dann Monolith neu starten
            // (wie eine Konsole, die nach einem Absturz wieder ins Menue kommt), aber nicht in einer Endlosschleife.
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                Log.Write("Absturz: " + e.ExceptionObject);
                try
                {
                    var marker = Path.Combine(AppPaths.Data, "last-crash.txt");
                    bool recent = File.Exists(marker) && (DateTime.Now - File.GetLastWriteTime(marker)).TotalMinutes < 2;
                    File.WriteAllText(marker, DateTime.Now.ToString("O"));
                    if (!recent && e.IsTerminating)
                    {
                        // die neue Instanz wartet mit --restart, bis diese hier weg ist (Mutex wird dabei frei)
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath,
                            "--restart" + (AppPaths.Dev ? (AppPaths.DevSuffix == "-Clean" ? " --clean" : " --dev") : "")) { UseShellExecute = false });
                    }
                }
                catch { }
            };
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) => { Log.Write("Hintergrundfehler: " + e.Exception?.GetBaseException().Message); e.SetObserved(); };
            if (args.Contains("--timing")) Log.Write($"Timing: vor MainWindow {SinceProcessStart:0} ms");
            var window = new MainWindow();
            Demo.Walk = args.Contains("--walk") && AppPaths.Dev;   // Bedientest, nur mit --demo oder --dev
            if (Demo.Walk) { Audio.Muted = true; if (Demo.On) AppPaths.DevSuffix = "-Demo3"; int w = Array.IndexOf(args, "--walk"); Demo.ShotsDir = Path.GetFullPath(args[w + 1]); }
            if (args.Contains("--timing")) Log.Write($"Timing: MainWindow gebaut {SinceProcessStart:0} ms");
            if (show != null)
            {
                var t = new Thread(() =>
                {
                    while (show.WaitOne())
                        window.Dispatcher.BeginInvoke(new Action(window.BringToFront));
                }) { IsBackground = true, Name = "ShowSignal" };
                t.Start();
            }
            app.Run(window);
            mutex?.Dispose();
        }
    }
}
