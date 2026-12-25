using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Konsole
{
    /// <summary>
    /// Installieren ohne Steams Installationsfenster: Monolith legt im gewaehlten Steam-Ordner eine appmanifest-Datei an
    /// ("dieses Spiel gehoert hierher und braucht ein Update") und startet Steam unsichtbar neu. Steam findet die Datei
    /// beim Start und laedt das Spiel von selbst herunter. So machen es auch andere Steam-Werkzeuge.
    /// Klappt das nicht (laufendes Spiel, Steam reagiert nicht), nimmt Monolith den normalen Weg mit Steams Fenster.
    /// </summary>
    public partial class MainWindow
    {
        const ulong SteamIdBase = 76561197960265728UL;

        async void InstallSilently(string appId, string name, string library)
        {
            if (Library.SteamRoot == null) { ShowToast("Steam ist nicht installiert."); return; }
            if (storeDetailOpen) CloseStoreDetail();
            library ??= Library.SteamLibraryFolders().FirstOrDefault(Directory.Exists);
            // waehrend ein Spiel laeuft, Steam nicht neu starten: dann Steams Fenster
            if (library == null || Running.SteamAppId() != null) { InstallFromSteam(appId, name, library); return; }

            var apps = Path.Combine(library, "steamapps");
            var manifest = Path.Combine(apps, $"appmanifest_{appId}.acf");
            if (Library.SteamLibraryFolders().Any(f => File.Exists(Path.Combine(f, "steamapps", $"appmanifest_{appId}.acf"))))
            {
                // Steam kennt das Spiel schon (z. B. halb installiert): normaler Weg
                InstallFromSteam(appId, name, library); return;
            }
            try
            {
                Directory.CreateDirectory(Path.Combine(apps, "common"));
                // gueltiger Windows-Ordnername: keine verbotenen Zeichen, kein Punkt/Leerzeichen am Ende
                var dir = Regex.Replace(name, @"[<>:""/\\|?*™®\x00-\x1F]", "").Trim().TrimEnd('.', ' ');
                if (dir.Length == 0) dir = appId;
                var vdfName = name.Replace("\\", "").Replace("\"", "");   // VDF kennt Backslash als Escape
                var owner = SteamAccounts.ActiveAccountId() is string acc && ulong.TryParse(acc, out var a) ? (a + SteamIdBase).ToString() : "0";
                File.WriteAllText(manifest,
$@"""AppState""
{{
	""appid""		""{appId}""
	""universe""		""1""
	""name""		""{vdfName}""
	""StateFlags""		""1026""
	""installdir""		""{dir}""
	""LastUpdated""		""0""
	""SizeOnDisk""		""0""
	""buildid""		""0""
	""LastOwner""		""{owner}""
	""BytesToDownload""		""0""
	""BytesDownloaded""		""0""
	""AutoUpdateBehavior""		""0""
	""AllowOtherDownloadsWhileRunning""		""0""
	""ScheduledAutoUpdate""		""0""
}}
");
            }
            catch (Exception e) { Log.Write("Stilles Installieren: " + e.Message); InstallFromSteam(appId, name, library); return; }

            ShowToast($"„{name}“ wird vorbereitet … Steam startet dafür kurz im Hintergrund neu.");
            Log.Write($"Stilles Installieren: {name} ({appId}) nach {library}");
            if (!await SteamAccounts.RestartSilently())
            {
                TryDelete(manifest);
                InstallFromSteam(appId, name, library);
                return;
            }

            // Steam braucht nach dem Start etwas; danach muss es angefangen haben (Bytes zum Herunterladen bekannt)
            for (int i = 0; i < 30; i++)
            {
                await Task.Delay(2000);
                if (DownloadStarted(manifest))
                {
                    ShowToast($"„{name}“ wird heruntergeladen. Fortschritt unter Downloads im Guide.");
                    return;
                }
            }
            // nicht angesprungen: Datei wieder weg und Steams normales Fenster
            Log.Write($"Stilles Installieren nicht angesprungen: {appId}");
            TryDelete(manifest);
            InstallFromSteam(appId, name, library);
        }

        static bool DownloadStarted(string manifest)
        {
            try
            {
                if (!File.Exists(manifest)) return false;
                var s = Vdf.Get(Vdf.Parse(File.ReadAllText(manifest)), "AppState") as System.Collections.Generic.Dictionary<string, object>;
                long L(string k) => long.TryParse(Vdf.Get(s, k) as string, out var v) ? v : 0;
                return L("BytesToDownload") > 0 || L("buildid") > 0;   // Steam hat die Datei uebernommen und ausgefuellt
            }
            catch { return false; }
        }

        static void TryDelete(string f)
        {
            try
            {
                // nur loeschen, wenn Steam noch nichts hineingeschrieben hat
                if (File.Exists(f) && !DownloadStarted(f)) File.Delete(f);
            }
            catch { }
        }
    }
}
