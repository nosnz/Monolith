using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace Konsole
{
    /// <summary>
    /// Spiele aus weiteren Launchern: Xbox-App/Game Pass, EA app, Ubisoft Connect und Battle.net.
    /// Liest nur, was diese Programme in Windows eintragen; gestartet wird ueber den jeweiligen Launcher.
    /// </summary>
    public static class Launchers
    {
        // ---------------------------------------------------------------- Xbox / Game Pass

        public static IEnumerable<Item> ScanXbox()
        {
            var list = new List<Item>();
            try
            {
                var pm = new Windows.Management.Deployment.PackageManager();
                foreach (var p in pm.FindPackagesForUser(""))
                {
                    try
                    {
                        if (p.IsFramework || p.IsResourcePackage || p.IsBundle) continue;
                        var dir = p.InstalledPath;
                        // Spiele aus der Xbox-App haben eine MicrosoftGame.config
                        if (dir == null || !File.Exists(Path.Combine(dir, "MicrosoftGame.config"))) continue;
                        var entry = p.GetAppListEntries().FirstOrDefault();
                        if (entry == null) continue;
                        var name = entry.DisplayInfo?.DisplayName ?? p.DisplayName;
                        if (string.IsNullOrWhiteSpace(name)) continue;
                        list.Add(new Item
                        {
                            Id = "xbox:" + p.Id.FamilyName, Name = name, Source = Source.Xbox, InstallDir = dir,
                            LaunchUri = "shell:AppsFolder\\" + entry.AppUserModelId,
                            ImagePath = BiggestLogo(dir),   // Ersatzbild, falls es das Spiel nicht bei Steam gibt
                        });
                    }
                    catch { }
                }
            }
            catch (Exception e) { Log.Write("Xbox-Spiele: " + e.Message); }
            return list;
        }

        /// <summary>Groesstes quadratisches Logo im App-Paket (Square310x310 / Square150x150 in der hoechsten Skalierung).</summary>
        static string BiggestLogo(string dir)
        {
            try
            {
                return Directory.EnumerateFiles(dir, "*.png", SearchOption.AllDirectories)
                    .Where(f => Path.GetFileName(f).Contains("Square", StringComparison.OrdinalIgnoreCase) && Path.GetFileName(f).Contains("Logo", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();
            }
            catch { return null; }
        }

        // ---------------------------------------------------------------- Ubisoft Connect

        public static IEnumerable<Item> ScanUbisoft()
        {
            using var root = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs");
            if (root == null) yield break;
            foreach (var id in root.GetSubKeyNames())
            {
                using var k = root.OpenSubKey(id);
                var dir = (k?.GetValue("InstallDir") as string)?.TrimEnd('/', '\\');
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                yield return new Item
                {
                    Id = "ubi:" + id, Name = Path.GetFileName(dir), Source = Source.Ubisoft, InstallDir = dir,
                    LaunchUri = $"uplay://launch/{id}/0",
                };
            }
        }

        // ---------------------------------------------------------------- EA app und Battle.net (Eintraege unter "Programme")

        public static IEnumerable<Item> ScanUninstall(string publisher, Source source, string prefix, string[] skipNames)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (hive, path) in new[]
            {
                (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
                (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
                (Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
            })
            {
                using var root = hive.OpenSubKey(path);
                if (root == null) continue;
                foreach (var sub in root.GetSubKeyNames())
                {
                    using var k = root.OpenSubKey(sub);
                    if (k == null) continue;
                    var pub = k.GetValue("Publisher") as string;
                    var name = k.GetValue("DisplayName") as string;
                    if (pub == null || name == null || !pub.Contains(publisher, StringComparison.OrdinalIgnoreCase)) continue;
                    if (skipNames.Any(s => name.Contains(s, StringComparison.OrdinalIgnoreCase)) || !seen.Add(name)) continue;
                    // Spiel-exe aus dem Symbol des Eintrags, sonst nicht startbar
                    var icon = (k.GetValue("DisplayIcon") as string)?.Split(',')[0].Trim('"');
                    var dir = (k.GetValue("InstallLocation") as string)?.Trim('"');
                    if (icon == null || !icon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(icon)) continue;
                    if (icon.Contains("unins", StringComparison.OrdinalIgnoreCase)) continue;
                    yield return new Item
                    {
                        Id = prefix + sub, Name = name, Source = source, Exe = icon,
                        Cwd = Path.GetDirectoryName(icon), InstallDir = Directory.Exists(dir) ? dir : Path.GetDirectoryName(icon),
                    };
                }
            }
        }

        public static IEnumerable<Item> ScanEa() =>
            ScanUninstall("Electronic Arts", Source.EA, "ea:", new[] { "EA app", "Origin", "EA Desktop", "Touchup", "Redistributable" });

        public static IEnumerable<Item> ScanBattleNet() =>
            ScanUninstall("Blizzard Entertainment", Source.BattleNet, "bnet:", new[] { "Battle.net", "Agent" });
    }
}
