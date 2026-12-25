using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace Konsole
{
    /// <summary>
    /// Bedientest (--demo --walk Ordner bzw. --dev --walk Ordner): drueckt unsichtbar Controller-Tasten und vergleicht nach jedem
    /// Schritt, wo der Fokus gelandet ist. Startet nie ein Spiel und loest nichts am PC aus.
    /// </summary>
    public partial class MainWindow
    {
        async void RunWalk()
        {
            int ok = 0, bad = 0;
            void Check(string what, bool good)
            {
                if (good) ok++; else bad++;
                if (!good) Log.Write($"WALK FEHLER: {what} (screen={screen} zone={zone} sel={Sel} guide={ccOpen}/{guideTab}/{guideIdx} popup={popupOpen} libHead={libHead}/{headIdx}/{gridIdx})");
            }
            async Task Press(string what, Func<bool> expect, params Btn[] keys)
            {
                foreach (var k in keys) { OnBtn(k); await Task.Delay(40); }
                await Task.Delay(130);
                Check(what, expect());
            }
            void Shot(string n) => SaveFrame(Path.Combine(Demo.ShotsDir, n + ".png"));
            try
            {
                await Task.Delay(3300); Shot("boot");
                await Task.Delay(1900); Check("Startbild wartet auf Taste", screen == Screen.PressAny);
                await Press("Benutzerauswahl", () => screen == Screen.Profile, Btn.A);
                await Task.Delay(900); Shot("profiles");
                if (Demo.On) await Press("Anmelden", () => screen == Screen.Home, Btn.A);
                else { Login(null); Check("Gast angemeldet", screen == Screen.Home); }
                await Task.Delay(Demo.On ? 1500 : 5000);
                Log.Write("WALK Bibliothek: " + string.Join(", ", items.GroupBy(i => i.Source).Select(g => $"{g.Key} {g.Count()}")) + $"; Gruppen: {string.Join(", ", groups.Select(g => g.Title + " " + g.Tiles.Count))}");
                if (!Demo.On) Shot("real-home");

                await Press("Reihe rechts", () => zone == Zone.Row && Sel == 2, Btn.Right, Btn.Right);
                await Press("Reihe links bis Anschlag", () => Sel == 0, Btn.Left, Btn.Left, Btn.Left);
                await Press("Reihe bis Ende = Bibliothekskachel", () => SelTile.IsLibrary, Enumerable.Repeat(Btn.Right, rowTiles.Count + 2).ToArray());
                await Press("Bibliothekskachel oeffnet Bibliothek", () => screen == Screen.Library, Btn.A);
                await Press("zurueck zur Startseite", () => screen == Screen.Home, Btn.B);
                Sel = 0; zone = Zone.Row; UpdateHomeFocus();

                await Press("hoch zum Schnellzugriff", () => zone == Zone.Top, Btn.Up);
                await Press("links bis Profil", () => topIdx == 0, Btn.Left, Btn.Left, Btn.Left, Btn.Left, Btn.Left, Btn.Left);
                await Press("Profil oeffnet Guide", () => ccOpen && guideTab == GuidePages.Length - 1, Btn.A);
                await Press("Guide zu", () => !ccOpen && zone == Zone.Top, Btn.B);
                await Press("Einstellungen oben rechts", () => screen == Screen.Settings, Btn.Right, Btn.Right, Btn.Right, Btn.Right, Btn.Right, Btn.A);
                await Press("Einstellung waehlen, Auswahl offen", () => popupOpen, Btn.Right, Btn.A);
                await Press("Auswahl zu", () => !popupOpen && inOptions, Btn.B);
                await Press("Kacheln: rechts, runter", () => optIdx == 3, Btn.Right, Btn.Down);
                await Press("Kacheln: links zurueck in die Leiste", () => !inOptions, Btn.Left, Btn.Left);
                for (int i = 1; i < SetAreas.Length; i++) { int t = i; await Press("Bereich " + SetAreas[i].name, () => catIdx == t && setTiles.Count > 0, Btn.Down); }
                Shot(Demo.On ? "walk-settings" : "real-settings");
                await Press("Bereiche hoch", () => catIdx == 0, Enumerable.Repeat(Btn.Up, SetAreas.Length).ToArray());
                await Press("Einstellungen verlassen", () => screen == Screen.Home, Btn.B, Btn.B, Btn.B);

                await Press("Karten", () => zone == Zone.Cards && cardIdx == 3, Btn.Down, Btn.Right, Btn.Right, Btn.Right, Btn.Right);
                await Press("Karte: anpassen", () => screen == Screen.Settings, Btn.A);
                await Press("zurueck", () => screen == Screen.Home, Btn.B);
                await Press("Gruppen", () => zone == Zone.Groups && groupIdx == 0 && pageOff > 0, Btn.Down, Btn.Down);
                Shot(Demo.On ? "walk-groups" : "real-groups");
                await Press("letzte Gruppe", () => groupIdx == groups.Count - 1, Enumerable.Repeat(Btn.Down, groups.Count * 2 + 1).ToArray());
                for (int i = 0; i < 40 && zone == Zone.Groups; i++) { OnBtn(Btn.Up); await Task.Delay(40); }
                await Task.Delay(130); Check("hoch bis Karten", zone == Zone.Cards && pageOff == 0);
                await Press("B zurueck zur Reihe", () => zone == Zone.Row, Btn.B);

                // Optionen und Spielhub auf dem ersten echten Spiel
                Sel = Math.Max(0, rowTiles.FindIndex(t => t.Item != null && t.Item.Source != Source.App && !IsRunning(t.Item))); UpdateHomeFocus();
                await Press("Menue-Taste: Optionen", () => popupOpen, Btn.Start);
                await Press("Spielhub", () => HubOpen && hub.Visibility == Visibility.Visible && hubItem != null, Btn.Down, Btn.A);
                await Press("Hub: Infokarten", () => zone == Zone.Detail, Btn.Up);
                await Press("Hub: zurueck zu den Aktionen", () => zone == Zone.Actions, Btn.Down);
                await Press("Hub zu", () => zone == Zone.Row && !HubOpen, Btn.B);

                await Press("Guide", () => ccOpen && guideTab == 0, Btn.Guide);
                for (int i = 1; i < GuidePages.Length; i++) { int t = i; await Press("Guide-Reiter " + t, () => guideTab == t && guideRows.Count > 0, Btn.RB, Btn.Down); }
                await Press("Guide links zurueck", () => guideTab == 0, Btn.LB, Btn.LB, Btn.LB, Btn.LB, Btn.LB);
                await Press("Guide: Ein/Aus-Band", () => popupOpen && bandMode && popupIdx == 1, Btn.Start, Btn.Right);
                Shot(Demo.On ? "walk-power" : "real-power");
                await Press("Band zu", () => !popupOpen && ccOpen, Btn.B);
                await Press("Guide: zweite Karte", () => popupOpen && !bandMode, Btn.Down, Btn.A);
                await Press("Guide: Bibliothek", () => !ccOpen && screen == Screen.Library, Btn.A);
                await Press("Bibliothek: Seitenleiste", () => libHead && filter == "all", Btn.Left);
                await Press("Filter wechselt mit", () => chips.Count < 3 || filter != "all", Btn.Down);
                await Press("ganz hoch = Suchfeld", () => headIdx == chips.Count, Btn.Up, Btn.Up, Btn.Up);
                await Press("rechts ins Raster", () => !libHead, Btn.Right);
                await Press("Optionen in der Bibliothek", () => popupOpen, Btn.Start);
                await Press("Hub aus der Bibliothek", () => screen == Screen.Home && HubOpen, Btn.Down, Btn.A);
                await Press("Hub zu", () => !HubOpen, Btn.B);
                await Press("X = Suche", () => screen == Screen.Library && libHead && headIdx == chips.Count, Btn.X);
                await Press("Suche zu", () => screen == Screen.Home, oskOpen ? new[] { Btn.B, Btn.B } : new[] { Btn.B });
                foreach (var (n, open, scr) in new (string, Action, Screen)[] { ("Store", OpenStore, Screen.Store), ("Freunde", OpenFriends, Screen.Friends), ("Galerie", OpenGallery, Screen.Gallery), ("Profil", OpenProfileView, Screen.ProfileView) })
                {
                    open(); await Task.Delay(300); Check(n + " offen", screen == scr);
                    await Press(n + ": Guide > Startseite", () => screen == Screen.Home && !ccOpen, Btn.Guide, Btn.A);
                }
                OpenProfileView();
                await Press("Profil: Reiter", () => profTab == 2, Btn.RB, Btn.RB);
                await Press("Profil: Zeile", () => profRows.Count < 2 || profFocus == 1, Btn.Down);
                await Press("Profil zu", () => screen == Screen.Home, Btn.B);
                OpenStore(); await Task.Delay(4000);
                if (storeRows.Count > 1)
                {
                    await Press("Store: Mosaik oben", () => storeRow == 0 && storeRows[0].Idx == 1, Btn.Right);
                    await Press("Store: Mosaik unten", () => storeRows[0].Idx == 2, Btn.Down);
                    await Press("Store: naechste Reihe", () => storeRow == 1, Btn.Down);
                    await Press("Store: Leiste", () => storeInRail, Btn.Left);
                    await Press("Store: zurueck", () => !storeInRail, Btn.Right);
                }
                else Log.Write("WALK: Store nicht erreichbar, uebersprungen");
                await Press("Store zu", () => screen == Screen.Home, Btn.B);
                // andere Kachelgroessen und Farben
                foreach (var size in new[] { "small", "medium", "xl", "large" }) { S.IconSize = size; ApplySizeSettings(); BuildRow(false); await Press("Groesse " + size, () => Sel == rowTiles.Count - 1 && Cols > 2, Enumerable.Repeat(Btn.Right, rowTiles.Count).ToArray()); Sel = 0; }
            }
            catch (Exception e) { bad++; Log.Write("WALK Ausnahme: " + e); }
            Log.Write($"WALK fertig: {ok} ok, {bad} Fehler");
            Application.Current.Shutdown();
        }
    }
}
