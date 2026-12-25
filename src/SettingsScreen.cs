using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace Konsole
{
    /// <summary>
    /// Einstellungen: links die Leiste mit sechs Bereichen, rechts je Thema eine Ueberschrift und Kacheln in zwei Spalten.
    /// Schalter wechseln direkt mit A, alles andere oeffnet eine Auswahlliste.
    /// </summary>
    public sealed partial class MainWindow
    {
        Canvas settingsView;
        Canvas optPanel;
        TextBlock optTitle, optHint;
        readonly List<SetCat> cats = new();
        int catIdx, optIdx;
        bool inOptions;
        double optOff;
        readonly List<RailItem> setRail = new();
        readonly List<(SetRow row, int col, double y)> setTiles = new();

        /// <summary>Die Bereiche der Leiste und welche Themen darin stehen.</summary>
        static readonly (string name, string icon, string[] cats)[] SetAreas =
        {
            ("Allgemein", U.IcGear, new[] { "Startbildschirm", "Ton", "Energiesparen" }),
            ("Konto", U.IcUser, new[] { "Benutzer", "Jugendschutz" }),
            ("System", U.IcStorage, new[] { "System", "Speicher", "Systeminformationen" }),
            ("Geräte & Verbindungen", U.IcGamepad, new[] { "Controller", "Bildschirm & Netzwerk" }),
            ("Mitteilungen", U.IcBell, new[] { "Benachrichtigungen" }),
            ("Barrierefreiheit", U.IcAccess, new[] { "Barrierefreiheit" }),
        };

        static readonly Dictionary<string, string> SetIcons = new()
        {
            ["Hintergrund"] = U.IcImage, ["Akzentfarbe"] = U.IcPalette, ["Eigenes Bild"] = U.IcFolder, ["Symbolgröße"] = U.IcGrid, ["Trailer im Hintergrund"] = U.IcPlay,
            ["Hintergrundmusik"] = U.IcMusic, ["Passcode"] = U.IcLock, ["Profil löschen"] = U.IcExit, ["Benutzer wechseln"] = U.IcFriends, ["Sprache"] = U.IcInfo, ["Uhrzeitformat"] = U.IcHistory,
            ["Hintergrundaufnahme"] = U.IcCamera, ["Bibliothek aktualisieren"] = U.IcRefresh, ["Eigene Programme"] = U.IcApps, ["Alles zurücksetzen"] = U.IcRestart, ["Mit Windows starten"] = U.IcPower,
            ["Nach dem Spiel zurück zu Monolith"] = U.IcHome, ["Ausgeblendete wiederherstellen"] = U.IcLibrary, ["Streaming-Apps auf der Startseite"] = U.IcPlay, ["Spielzeit pro Tag"] = U.IcCalendar,
            ["Heute gespielt"] = U.IcHistory, ["Akku"] = U.IcBolt, ["Tastenbelegung"] = U.IcList, ["WLAN"] = U.IcWifi, ["Steam-Konto"] = U.IcTag, ["Schriftgröße"] = U.IcList, ["Hoher Kontrast"] = U.IcPalette,
        };

        sealed class SetCat
        {
            public string Name, Icon, Desc;
            public List<SetRow> Rows = new();
            public Func<List<SetRow>> Dynamic;   // Zeilen, die bei jedem Oeffnen neu berechnet werden
        }

        sealed class SetRow
        {
            public string Label, Hint;
            public Func<string> Value;
            public (string key, string label)[] Options;
            public Func<string> Get;
            public Action<string> Set;
            public System.Action Activate;
            public Border Box, Check; public TextBlock ValueText;
            public bool IsSwitch => Options == OnOff;
        }

        const double OptX = PageX, OptW = PageW, ListY = 150, OptViewH = 744, STileW = (PageW - 20) / 2, STileH = 104;
        TranslateTransform optShift;

        void BuildSettings()
        {
            settingsView = NewPage(true);
            RailProfile(settingsView);
            var rail = new StackPanel();
            U.Place(rail, 30, 170);
            settingsView.Children.Add(rail);
            for (int i = 0; i < SetAreas.Length; i++)
            {
                int idx = i;
                var r = MakeRailItem(SetAreas[i].name, SetAreas[i].icon, SetAreas[i].name, null, () => { catIdx = idx; inOptions = false; optIdx = 0; audio.Play("move"); RenderSettingsOptions(); }, 70);
                r.Box.Margin = new Thickness(0, 0, 0, 4);
                setRail.Add(r); rail.Children.Add(r.Box);
            }
            optTitle = U.Text("", 36, FontWeights.SemiBold);
            U.Place(optTitle, PageX, 60);
            settingsView.Children.Add(optTitle);
            optShift = new TranslateTransform();
            optPanel = new Canvas { RenderTransform = optShift };
            Viewport(settingsView, PageX, ListY, OptW, OptViewH, optPanel);
            optHint = U.Text("", 19, FontWeights.Normal, U.White(0.75));
            optHint.TextWrapping = TextWrapping.Wrap; optHint.Width = OptW; optHint.LineHeight = 28; optHint.MaxHeight = 84;
            U.Place(optHint, PageX, ListY + OptViewH + 24);
            settingsView.Children.Add(optHint);

            // ---------------------------------------------------------- Inhalte
            var look = Cat("Startbildschirm", U.IcPalette, "Hintergrund, Farben und Größe der Spielsymbole.");
            Choice(look, "Hintergrund", "„Titelbild des Spiels“ zeigt das Bild des gewählten Spiels. „Kristall“ und „Licht“ sind animierte Hintergründe.",
                new[] { ("hero", "Titelbild des Spiels"), ("waves", "Kristall"), ("light", "Licht"), ("image", "Eigenes Bild") },
                () => S.Background, v => { S.Background = v; if (v == "image" && !File.Exists(S.ImagePath)) PickWallpaper(); ApplyTheme(); });
            Choice(look, "Akzentfarbe", "Farbe des Fokusrahmens, der Knöpfe und der animierten Hintergründe.",
                ThemeColors.Select(c => (c.key, c.label)).ToArray(), () => S.Color, v => { S.Color = v; ApplyTheme(); });
            ActionRow(look, "Eigenes Bild", "Ein Bild von deinem PC als Hintergrund wählen.",
                () => File.Exists(S.ImagePath) ? System.IO.Path.GetFileName(S.ImagePath) : "Keins gewählt", PickWallpaper);
            Choice(look, "Symbolgröße", "Größe der Spielbilder auf der Startseite und in der Bibliothek.",
                new[] { ("small", "Klein"), ("medium", "Mittel"), ("large", "Groß"), ("xl", "Sehr groß") },
                () => S.IconSize, v => { S.IconSize = v; ApplySizeSettings(); LayoutHome(); BuildRow(false, SelItem?.Id); });
            Choice(look, "Lichtpartikel", "Schwebende Lichtpunkte im Hintergrund.", OnOff, () => S.Particles ? "1" : "0", v => { S.Particles = v == "1"; ApplyTheme(); });
            Choice(look, "Trailer im Hintergrund", "Bleibst du auf einem Steam-Spiel stehen, läuft nach kurzer Zeit sein Trailer stumm im Hintergrund. Braucht Internet und etwas mehr Leistung.", OnOff,
                () => S.Trailers ? "1" : "0", v => { S.Trailers = v == "1"; if (!S.Trailers) StopTrailer(); });
            Choice(look, "Farbe aus dem Spielbild", "Ein weicher Farbschein hinter dem Menü, passend zum gewählten Spiel.", OnOff,
                () => S.AccentFromArt ? "1" : "0", v => { S.AccentFromArt = v == "1"; ScheduleBackground(); });
            Choice(look, "Bilder in 4K-Qualität", "Für 4K-Fernseher: Titelbilder und Spielkacheln in doppelter Auflösung. Braucht mehr Arbeitsspeicher.", OnOff,
                () => S.HighResArt ? "1" : "0", v => { S.HighResArt = v == "1"; tileArt.Clear(); BuildRow(false, SelItem?.Id); ScheduleBackground(); });

            var sound = Cat("Ton", U.IcSound, "Hintergrundmusik und Menütöne.");
            Choice(sound, "Hintergrundmusik", "Tiefe: dunkel und weit, mit ruhigem Puls und fernem Echo. Leuchten: warm und hell. Kristall: gläserne Töne.",
                new[] { ("space", "Tiefe"), ("calm", "Leuchten"), ("waves", "Kristall"), ("off", "Aus") },
                () => S.Music, v => { S.Music = v; if (v != "off") S.LastMusic = v; ApplyAudioSettings(); });
            Choice(sound, "Musiklautstärke", "Lautstärke der Hintergrundmusik.", Percents, () => S.MusicVolume.ToString(),
                v => { S.MusicVolume = int.Parse(v); ApplyAudioSettings(); });
            Choice(sound, "Menütöne", "Lautstärke der Klicks und Klänge beim Bedienen.", Percents, () => S.SfxVolume.ToString(),
                v => { S.SfxVolume = int.Parse(v); ApplyAudioSettings(); });

            var user = Cat("Benutzer", U.IcUser, "Dein Profil: Name, Bild, Passcode, Steam-Konto. Jedes Profil hat eigene Einstellungen, Favoriten und Erfolge.");
            ActionRow(user, "Profilname", "Wie dein Profil in Monolith heißt.", () => UserName, () =>
            {
                if (currentProfile == null) { ShowToast("Gäste haben keinen eigenen Namen."); return; }
                OpenEntry("Neuer Name für dein Profil", currentProfile.Name, false, name =>
                {
                    name = name.Trim();
                    if (name.Length == 0) { EntryReject("Bitte gib einen Namen ein."); return false; }
                    currentProfile.Name = name; profiles.Save(); RefreshAvatars(); UpdateSettingsFocus();
                    return true;
                });
            });
            Choice(user, "Profilbild", "Dein Windows-Kontobild oder eine einfarbige Fläche mit deinem Anfangsbuchstaben.", Avatars.Where(a => a.key != "photo" || AccountPhoto() != null).Select(a => (a.key, a.label)).ToArray(), () => S.Avatar == "photo" && AccountPhoto() == null ? "blue" : S.Avatar,
                v =>
                {
                    S.Avatar = v; RefreshAvatars();
                    if (currentProfile != null) { currentProfile.Avatar = v; profiles.Save(); }
                });
            ActionRow(user, "Passcode", "Optional. Vier Tasten am Controller (Steuerkreuz, A/B/X/Y, LB/RB, LT/RT). Nur wer sie kennt, öffnet dieses Profil.",
                () => currentProfile == null ? "–" : currentProfile.HasPassword ? "Festgelegt" : "Keiner", () =>
                {
                    if (currentProfile == null) { ShowToast("Gäste können keinen Passcode festlegen."); return; }
                    var p = currentProfile;
                    if (!p.HasPassword) { SetPasscodeFlow(p, UpdateSettingsFocus); return; }
                    var entries = new List<(string, bool, System.Action)>
                    {
                        ("Passcode ändern", false, () => SetPasscodeFlow(p, UpdateSettingsFocus)),
                        ("Passcode entfernen", false, () => Confirm("Passcode entfernen", $"Danach kann jeder das Profil {p.Name} öffnen.", "Entfernen",
                            () => { profiles.SetPassword(p, null); ShowToast("Passcode entfernt"); UpdateSettingsFocus(); })),
                    };
                    ShowPopup("Passcode", entries, OptX + OptW - 560, ListY + 56 + 2 * 82 + 80, 0);
                });
            ActionRow(user, "Steam-Konto", "Mit welchem Steam-Konto dieses Profil spielt. Beim Anmelden stellt Monolith Steam darauf um. Passwörter bleiben bei Steam.",
                () =>
                {
                    var id = currentProfile?.SteamAccountId;
                    if (id == null) return "Nicht verknüpft";
                    return SteamAccounts.List().FirstOrDefault(a => a.AccountId == id)?.Label ?? "Nicht mehr vorhanden";
                }, () =>
                {
                    if (currentProfile == null) { ShowToast("Gäste können kein Steam-Konto verknüpfen."); return; }
                    var p = currentProfile;
                    var entries = new List<(string, bool, System.Action)>
                    {
                        ("Nicht verknüpft", p.SteamAccountId == null, () => { p.SteamAccountId = null; profiles.Save(); UpdateSettingsFocus(); }),
                    };
                    foreach (var a in SteamAccounts.List())
                        entries.Add((a.Label, p.SteamAccountId == a.AccountId, () =>
                        {
                            p.SteamAccountId = a.AccountId; profiles.Save();
                            Library.PreferredSteamAccount = a.AccountId;
                            UpdateSettingsFocus();
                            SwitchSteamTo(a.AccountId, true);
                        }));
                    entries.Add(("Weiteres Steam-Konto anmelden …", false, () =>
                        Confirm("Steam-Konto hinzufügen", "Steam wird neu gestartet und zeigt sein Anmeldefenster. Danach kannst du das neue Konto hier auswählen.", "Weiter",
                            async () => ShowToast(await SteamAccounts.AddAccount()))));
                    ShowPopup("Steam-Konto", entries, OptX + OptW - 560, ListY + 56 + 3 * 82 + 80, 0);
                });
            ActionRow(user, "Benutzer wechseln", "Speichert alles und geht zurück zur Auswahl „Wer spielt?“.", () => "", Logout);
            ActionRow(user, "Profil löschen", "Löscht dieses Profil mit seinen Einstellungen, Favoriten und Erfolge (in den Papierkorb). Spiele bleiben installiert.", () => "", () =>
            {
                if (currentProfile == null) { ShowToast("Das Gastprofil kann nicht gelöscht werden."); return; }
                var p = currentProfile;
                Confirm("Profil löschen", $"Das Profil {p.Name} mit allen Einstellungen, Favoriten und Erfolge löschen? Die Daten landen im Papierkorb.", "Löschen", () =>
                {
                    Logout();
                    profiles.Delete(p);
                    currentProfile = null;
                    RebuildProfileTiles();
                    ShowToast($"Profil {p.Name} gelöscht");
                });
            });
            Choice(user, "Startintro", "Intro und „Drücke eine beliebige Taste“ beim Start. Gilt für alle Profile.", OnOff,
                () => profiles.Intro ? "1" : "0", v => { profiles.Intro = v == "1"; profiles.Save(); });

            var sys = Cat("System", U.IcGear, "Uhr, Bibliothek und Zurücksetzen.");
            Choice(sys, "Sprache", "Sprache von Monolith. Gilt für alle Profile. Monolith startet dafür neu.",
                L.Languages.Select(l => (l.code, l.name)).ToArray(), () => L.Code, ChangeLanguage);
            Choice(sys, "Uhrzeitformat", "Anzeige der Uhr oben rechts und im Guide.",
                new[] { ("24", "24 Stunden"), ("12", "12 Stunden") }, () => S.Clock24 ? "24" : "12", v => { S.Clock24 = v == "24"; TickClock(); });
            Choice(sys, "Hintergrundaufnahme", "Windows nimmt im Hintergrund auf, damit View gedrückt halten die letzten 30 Sekunden als Clip speichert. Kostet etwas Leistung.",
                OnOff, () => BackgroundCapture ? "1" : "0", v => BackgroundCapture = v == "1");
            ActionRow(sys, "Bibliothek aktualisieren", "Neu installierte Spiele suchen.", () => $"{items.Count(i => i.Source != Source.App)} Spiele", Rescan);
            ActionRow(sys, "Eigene Programme", "Eigene Programme trägst du in die config.json neben Monolith.exe ein. A öffnet sie im Editor.",
                () => "config.json", () => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("notepad.exe", $"\"{Config.FilePath}\"") { UseShellExecute = true }); } catch { } });
            ActionRow(sys, "Alles zurücksetzen", "Stellt alle Einstellungen auf den Anfang zurück. Favoriten und Verlauf bleiben.", () => "", () =>
                Confirm("Zurücksetzen", "Alle Einstellungen auf den Anfang zurücksetzen?", "Zurücksetzen", () =>
                {
                    st.Settings = new Settings();
                    ApplyAll();
                    st.Save();
                    RenderSettingsOptions();
                }));

            Choice(sys, "Mit Windows starten", "Startet Monolith automatisch nach dem Anmelden bei Windows, wie eine Konsole, die direkt ins Menü bootet.", OnOff,
                () => Autostart.Enabled ? "1" : "0", v =>
                {
                    if (AppPaths.Dev) { ShowToast("Geht nur im normalen Monolith, nicht in der Testkopie."); return; }
                    Autostart.Set(v == "1");
                });
            Choice(sys, "Nach dem Spiel zurück zu Monolith", "Wenn ein über Monolith gestartetes Steam-Spiel beendet wird, kommt Monolith automatisch wieder nach vorne.", OnOff,
                () => S.ReturnAfterGame ? "1" : "0", v => S.ReturnAfterGame = v == "1");
            ActionRow(sys, "Ausgeblendete wiederherstellen", "Holt alle Spiele und Apps zurück, die du auf der Startseite ausgeblendet hast.",
                () => st.Hidden.Count == 0 ? "Keine" : $"{st.Hidden.Count} ausgeblendet",
                () => { st.Hidden.Clear(); st.Save(); BuildRow(false, SelItem?.Id); ShowToast("Alle Einträge sind wieder sichtbar."); UpdateSettingsFocus(); });
            Choice(sys, "Streaming-Apps auf der Startseite", "YouTube, Netflix, Spotify, Twitch, Prime Video und Disney+ im Reiter „Medien“.", OnOff,
                () => S.ShowMedia ? "1" : "0", v => { S.ShowMedia = v == "1"; BuildRow(false, SelItem?.Id); });
            var info = SystemInfo.Read();
            foreach (var (k, v) in info) ActionRow(sys, k, "Systeminformationen dieses PCs.", () => v, null);

            var notif = Cat("Benachrichtigungen", U.IcBell, "Hinweise oben rechts, z. B. Erfolge und Screenshots.");
            Choice(notif, "Benachrichtigungen anzeigen", "Hinweise oben rechts einblenden. Im Guide bleiben sie trotzdem nachlesbar.", OnOff,
                () => S.Notifications ? "1" : "0", v => S.Notifications = v == "1");
            ActionRow(notif, "Alle Benachrichtigungen", "Die letzten Hinweise anzeigen.", () => $"{notifications.Count}", ShowNotifications);

            AddSystemCategories();
            var access = Cat("Barrierefreiheit", U.IcAccess, "Bewegung und Bedienung anpassen.");
            Choice(access, "Bewegung reduzieren", "Schaltet Animationen und Übergänge fast ganz ab.", OnOff,
                () => S.ReduceMotion ? "1" : "0", v => { S.ReduceMotion = v == "1"; U.Speed = S.ReduceMotion ? 0.05 : 1; StartKenBurns(); });
            Choice(access, "Lichtpartikel", "Schwebende Lichtpunkte im Hintergrund.", OnOff, () => S.Particles ? "1" : "0", v => { S.Particles = v == "1"; ApplyTheme(); });
            Choice(access, "Schriftgröße", "Größere Schrift überall in Monolith. Gilt für alle Profile, Monolith startet dafür neu.",
                new[] { ("normal", "Normal"), ("large", "Groß"), ("xl", "Sehr groß") }, () => profiles.TextSize ?? "normal",
                v => { if (v == profiles.TextSize) return; profiles.TextSize = v; profiles.Save(); AskRestart(); });
            Choice(access, "Hoher Kontrast", "Kräftigere, besser lesbare Schrift. Gilt für alle Profile, Monolith startet dafür neu.", OnOff,
                () => profiles.HighContrast ? "1" : "0", v => { bool on = v == "1"; if (on == profiles.HighContrast) return; profiles.HighContrast = on; profiles.Save(); AskRestart(); });

            var parent = Cat("Jugendschutz", U.IcLock, "Spielzeit-Grenzen für dieses Profil, geschützt mit einem eigenen Passcode.");
            ActionRow(parent, "Spielzeit pro Tag", "So lange darf mit diesem Profil pro Tag gespielt werden. Fünf Minuten vorher kommt eine Warnung. Änderungen nur mit dem Jugendschutz-Passcode.",
                () => S.DailyLimit <= 0 ? "Unbegrenzt" : Duration(S.DailyLimit), () =>
                {
                    if (currentProfile == null) { ShowToast("Für Gäste gibt es keinen Jugendschutz."); return; }
                    WithParentCode(() =>
                    {
                        var opts = new[] { 0, 30, 60, 90, 120, 180, 240 };
                        var e = opts.Select(m => (m == 0 ? "Unbegrenzt" : Duration(m), S.DailyLimit == m, (System.Action)(() => { S.DailyLimit = m; st.Save(); UpdateSettingsFocus(); }))).ToList();
                        ShowPopup("Spielzeit pro Tag", e, OptX + OptW - 560, ListY + 80, Math.Max(0, Array.IndexOf(opts, S.DailyLimit)));
                    });
                });
            ActionRow(parent, "Spiel bei Limit schließen", "Ist die Zeit um, wird das laufende Spiel nach einer Minute geschlossen. Sonst gibt es nur einen Hinweis.",
                () => S.LimitCloseGame ? "An" : "Aus", () =>
                {
                    if (currentProfile == null) { ShowToast("Für Gäste gibt es keinen Jugendschutz."); return; }
                    WithParentCode(() => { S.LimitCloseGame = !S.LimitCloseGame; st.Save(); UpdateSettingsFocus(); });
                });
            ActionRow(parent, "Heute gespielt", "Spielzeit dieses Profils heute, über Monolith gemessen.", () => Duration(MinutesOn(Today)), null);

            var ctrl = Cat("Controller", U.IcGamepad, "Vibration und Akku des Controllers.");
            Choice(ctrl, "Vibration", "Kurzes Rütteln beim Spielstart, bei Erfolge und Screenshots.", OnOff,
                () => S.Vibration ? "1" : "0", v => { S.Vibration = v == "1"; if (S.Vibration) Rumble(0.6, 0.25); });
            Choice(ctrl, "Vibrationsstärke", "Wie stark der Controller vibriert.",
                new[] { ("weak", "Schwach"), ("medium", "Mittel"), ("strong", "Stark") }, () => S.VibrationStrength, v => { S.VibrationStrength = v; Rumble(0.8, 0.3); });
            Choice(ctrl, "Haptisches Feedback", "Ganz leichtes Antippen bei jeder Bewegung im Menü, etwas stärker beim Auswählen und am Rand.", OnOff,
                () => S.HapticNav ? "1" : "0", v => S.HapticNav = v == "1");
            Choice(ctrl, "Trigger-Haptik", "Vibration in den Triggern: links/rechts beim Navigieren, Welle beim Spielstart, Auslöser-Klick beim Screenshot.", OnOff,
                () => S.TriggerHaptics ? "1" : "0", v => { S.TriggerHaptics = v == "1"; if (S.TriggerHaptics) TriggerWave(); });
            Choice(ctrl, "Home-Taste im Spiel", "Die Home-Taste (Xbox-Taste) holt mitten im Spiel das Home-Menü, das Spiel rückt nach hinten. Wenn die Xbox Game Bar dieselbe Taste nutzt, dort unter Windows-Einstellungen → Spielen ausschalten.", OnOff,
                () => S.HomeInGame ? "1" : "0", v => S.HomeInGame = v == "1");
            ActionRow(ctrl, "Vibration testen", "Lässt nacheinander den linken und rechten Griff und dann den linken und rechten Trigger vibrieren.", () => "", RunVibrationTest);
            ActionRow(ctrl, "Verbundene Controller", "Xbox-kompatible Controller (XInput). PlayStation-Controller gehen über Steam Input oder DS4Windows.",
                () => pad.Count == 0 ? "Keiner" : pad.Count.ToString(), null);
            ActionRow(ctrl, "Akku", "Akkustand des Controllers.", () => pad.BatteryLevel switch
            {
                < 0 => "–", 0 => "Fast leer", 1 => "Niedrig", 2 => "Mittel", 3 => "Voll", 4 => "Kabel", _ => "Wird nicht gemeldet",
            }, null);
            ActionRow(ctrl, "Tastenbelegung", "A Auswählen · B Zurück · X Suchen · Y Favorit · LB/RB Reiter · ☰ Optionen · Xbox-Taste: Guide, im Spiel und in Apps zurück ins Menü · View Screenshot.", () => "", null);

            var power = Cat("Energiesparen", U.IcMoon, "Bildschirmschoner und Ruhemodus bei Inaktivität.");
            Choice(power, "Bildschirmschoner nach", "Ein schwarzer Bildschirm mit wandernder Uhr, wenn niemand etwas drückt.",
                new[] { ("0", "Nie"), ("5", "5 Minuten"), ("10", "10 Minuten"), ("20", "20 Minuten"), ("30", "30 Minuten") },
                () => S.ScreenSaver.ToString(), v => S.ScreenSaver = int.Parse(v));
            Choice(power, "Energiesparmodus nach", "Legt den PC schlafen, wenn Monolith so lange unbenutzt im Vordergrund ist. Läuft ein Spiel, passiert nichts.",
                new[] { ("0", "Nie"), ("30", "30 Minuten"), ("60", "1 Stunde"), ("120", "2 Stunden") },
                () => S.AutoSleep.ToString(), v => S.AutoSleep = int.Parse(v));

            var storage = Cat("Speicher", U.IcStorage, "Belegung der Laufwerke und Größe der Spiele.");
            storage.Dynamic = () =>
            {
                var rows = new List<SetRow>();
                foreach (var d in System.IO.DriveInfo.GetDrives())
                {
                    try
                    {
                        if (!d.IsReady || d.DriveType != System.IO.DriveType.Fixed) continue;
                        long free = d.AvailableFreeSpace, total = d.TotalSize;
                        string label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? d.Name : $"{d.VolumeLabel} ({d.Name.TrimEnd('\\')})";
                        rows.Add(new SetRow { Label = label, Hint = $"{Size(total - free)} belegt von {Size(total)}.", Value = () => $"{Size(free)} frei", Activate = null });
                    }
                    catch { }
                }
                foreach (var it in items.Where(i => i.SizeOnDisk > 0).OrderByDescending(i => i.SizeOnDisk).Take(8))
                {
                    var g = it;
                    rows.Add(new SetRow
                    {
                        Label = g.Name, Hint = "A öffnet den Installationsordner.", Value = () => Size(g.SizeOnDisk),
                        Activate = g.InstallDir != null && System.IO.Directory.Exists(g.InstallDir) ? () => OpenUri(g.InstallDir) : null,
                    });
                }
                return rows;
            };

            // System sinnvoll sortieren, Hardware-Infos in eine eigene Kategorie, Zuruecksetzen ans Ende
            string[] sysOrder =
            {
                "Sprache", "Mit Windows starten", "Hintergrundaufnahme", "Nach dem Spiel zurück zu Monolith", "Uhrzeitformat", "Streaming-Apps auf der Startseite", "Bibliothek aktualisieren",
                "Ausgeblendete wiederherstellen", "Eigene Programme", "Alles zurücksetzen",
            };
            var infoRows = sys.Rows.Where(r => !sysOrder.Contains(r.Label)).ToList();
            sys.Rows = sys.Rows.Where(r => sysOrder.Contains(r.Label)).OrderBy(r => Array.IndexOf(sysOrder, r.Label)).ToList();
            var infoCat = Cat("Systeminformationen", U.IcScreen, "Hardware und Version dieses PCs.");
            infoCat.Rows = infoRows;
            foreach (var r in infoRows) r.Hint = "Systeminformationen dieses PCs.";

            RenderSettingsOptions();
        }

        static readonly (string, string)[] OnOff = { ("1", "An"), ("0", "Aus") };
        static readonly (string, string)[] Percents = Enumerable.Range(0, 11).Select(i => ((i * 10).ToString(), i == 0 ? "Aus" : $"{i * 10} %")).ToArray();

        SetCat Cat(string name, string icon, string desc) { var c = new SetCat { Name = name, Icon = icon, Desc = desc }; cats.Add(c); return c; }

        void Choice(SetCat c, string label, string hint, (string key, string label)[] opts, Func<string> get, Action<string> set)
        {
            c.Rows.Add(new SetRow
            {
                Label = label, Hint = hint, Options = opts, Get = get, Set = set,
                Value = () => opts.FirstOrDefault(o => o.key == get()).label ?? opts[0].label,
            });
        }

        void ActionRow(SetCat c, string label, string hint, Func<string> value, System.Action act) =>
            c.Rows.Add(new SetRow { Label = label, Hint = hint, Value = value, Activate = act });

        IEnumerable<SetCat> AreaCats => SetAreas[catIdx].cats.Select(n => cats.FirstOrDefault(c => c.Name == n)).Where(c => c != null);

        void RenderSettingsOptions()
        {
            optTitle.Text = SetAreas[catIdx].name;
            optPanel.Children.Clear(); setTiles.Clear();
            optShift.BeginAnimation(TranslateTransform.YProperty, null);
            optShift.Y = optOff = 0;
            double y = 0;
            foreach (var c in AreaCats)
            {
                if (c.Dynamic != null) c.Rows = c.Dynamic();
                if (c.Rows.Count == 0) continue;
                if (AreaCats.Count() > 1)
                {
                    var head = U.Text(c.Name, 24, FontWeights.SemiBold, U.White(0.9));
                    U.Place(head, 2, y); optPanel.Children.Add(head);
                    y += 48;
                }
                for (int i = 0; i < c.Rows.Count; i++)
                {
                    var r = c.Rows[i];
                    int idx = setTiles.Count;
                    r.Box = FlatTile(STileW, STileH, SetIcons.TryGetValue(r.Label, out var ic) ? ic : c.Icon, r.Label, " ", () => { inOptions = true; optIdx = idx; UpdateSettingsFocus(); OpenOption(); });
                    var g = (Grid)r.Box.Child;
                    r.ValueText = (TextBlock)((StackPanel)g.Children[1]).Children[1];
                    r.Check = null;
                    if (r.IsSwitch)   // Schalter: Kaestchen mit Haken, wie auf der Konsole
                    {
                        r.Check = new Border { Width = 34, Height = 34, BorderThickness = new Thickness(2), BorderBrush = Brushes.White, CornerRadius = R4, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 26, 0), Child = U.Icon("!M5 12.5L10 17.5L19 7", 24, Brushes.White) };
                        g.Children.Add(r.Check);
                        ((StackPanel)g.Children[1]).Margin = new Thickness(82, 0, 76, 0);
                    }
                    if (r.Options == null && r.Activate == null) r.Box.Cursor = null;
                    double ty = y + i / 2 * (STileH + 20);
                    U.Place(r.Box, i % 2 * (STileW + 20), ty);
                    optPanel.Children.Add(r.Box);
                    setTiles.Add((r, i % 2, ty));
                }
                y += (c.Rows.Count + 1) / 2 * (STileH + 20) + 26;
            }
            optIdx = Math.Clamp(optIdx, 0, Math.Max(0, setTiles.Count - 1));
            UpdateSettingsFocus();
        }

        void UpdateSettingsFocus()
        {
            bool blocked = ccOpen || dialogOpen || popupOpen;
            for (int i = 0; i < setRail.Count; i++) StyleRail(setRail[i], i == catIdx, i == catIdx && !inOptions && !blocked);
            for (int i = 0; i < setTiles.Count; i++)
            {
                var r = setTiles[i].row;
                StyleTile(r.Box, inOptions && i == optIdx && !blocked);
                var v = r.Value();
                if (r.Check != null)
                {
                    bool on = r.Get() == "1";
                    r.Check.Background = on ? U.Fill : Brushes.Transparent;
                    r.Check.Child.Visibility = on ? Visibility.Visible : Visibility.Hidden;
                }
                r.ValueText.Text = v;
                r.ValueText.Visibility = string.IsNullOrEmpty(v) ? Visibility.Collapsed : Visibility.Visible;
            }
            optHint.Text = inOptions && optIdx < setTiles.Count ? setTiles[optIdx].row.Hint : "";
            if (inOptions && setTiles.Count > 0)
            {
                double y = setTiles[optIdx].y;
                ScrollTo(optShift, ref optOff, y < 60 ? 0 : y, y < 60 ? y + STileH : STileH, OptViewH);
            }
            UpdateHints();
        }

        void OpenOption()
        {
            var r = setTiles[optIdx].row;
            if (r.Activate != null) { r.Activate(); UpdateSettingsFocus(); return; }
            if (r.Options == null) { audio.Play("edge"); return; }   // reine Anzeige
            var cur = r.Get();
            if (r.IsSwitch) { r.Set(cur == "1" ? "0" : "1"); st.Save(); UpdateSettingsFocus(); return; }
            var entries = r.Options.Select(o => (o.label, o.key == cur, (System.Action)(() =>
            {
                r.Set(o.key);
                st.Save();
                UpdateSettingsFocus();
            }))).ToList();
            ShowPopup(r.Label, entries, OptX + OptW - 560, 150, Math.Max(0, Array.FindIndex(r.Options, o => o.key == cur)));
        }

        void PickWallpaper()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Hintergrundbild wählen",
                Filter = "Bilder|*.jpg;*.jpeg;*.png;*.bmp;*.webp;*.gif|Alle Dateien|*.*",
                InitialDirectory = File.Exists(S.ImagePath) ? System.IO.Path.GetDirectoryName(S.ImagePath)
                                                           : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            };
            if (dlg.ShowDialog(this) == true)
            {
                S.ImagePath = dlg.FileName;
                S.Background = "image";
                ApplyTheme();
                st.Save();
            }
            else if (S.Background == "image" && !File.Exists(S.ImagePath)) S.Background = "hero";
            FocusSink();
        }

        void ApplyAll()
        {
            U.Speed = S.ReduceMotion ? 0.05 : 1;
            ApplyAudioSettings();
            ApplySizeSettings();
            LayoutHome();
            RefreshAvatars();
            ApplyTheme();
            TickClock();
            BuildRow(false, SelItem?.Id);
        }

        void OpenSettings()
        {
            if (screen != Screen.Home) return;
            optIdx = 0; inOptions = false;   // zuletzt gewaehlter Bereich bleibt
            EnterPage(Screen.Settings, settingsView);
            RenderSettingsOptions();
        }

        void CloseSettings()
        {
            if (screen != Screen.Settings) return;
            zone = Zone.Row;
            LeavePage(Screen.Settings, settingsView);
        }

        void SettingsInput(Btn b)
        {
            if (!inOptions)
            {
                switch (b)
                {
                    case Btn.B: CloseSettings(); return;
                    case Btn.Up:
                    case Btn.Down:
                        int n = Math.Clamp(catIdx + (b == Btn.Up ? -1 : 1), 0, SetAreas.Length - 1);
                        if (n == catIdx) { audio.Play("edge"); return; }
                        catIdx = n; optIdx = 0; audio.Play("move"); RenderSettingsOptions(); return;
                    case Btn.Right:
                    case Btn.A:
                        if (setTiles.Count == 0) { audio.Play("edge"); return; }
                        inOptions = true; optIdx = 0; audio.Play(b == Btn.A ? "select" : "move"); UpdateSettingsFocus(); return;
                }
                return;
            }
            var cur = setTiles[optIdx];
            switch (b)
            {
                case Btn.B: inOptions = false; audio.Play("back"); UpdateSettingsFocus(); return;
                case Btn.Left:
                    if (cur.col == 1) optIdx--; else inOptions = false;
                    audio.Play("move"); UpdateSettingsFocus(); return;
                case Btn.Right:
                    if (cur.col == 1 || optIdx + 1 >= setTiles.Count || setTiles[optIdx + 1].y != cur.y) { audio.Play("edge"); return; }
                    optIdx++; audio.Play("move"); UpdateSettingsFocus(); return;
                case Btn.Up:
                case Btn.Down:
                    // naechste Zeile suchen, moeglichst in derselben Spalte
                    var lines = setTiles.Select(t => t.y).Distinct().OrderBy(v => v).ToList();
                    int l = lines.IndexOf(cur.y) + (b == Btn.Up ? -1 : 1);
                    if (l < 0 || l >= lines.Count) { audio.Play("edge"); return; }
                    int next = setTiles.FindIndex(t => t.y == lines[l] && t.col == cur.col);
                    optIdx = next >= 0 ? next : setTiles.FindIndex(t => t.y == lines[l]);
                    audio.Play("move"); UpdateSettingsFocus(); return;
                case Btn.A: audio.Play("select"); OpenOption(); return;
            }
        }
    }
}
