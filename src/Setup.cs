using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Konsole
{
    /// <summary>
    /// Ersteinrichtung wie bei einer neuen Konsole: Sprache waehlen, Willkommen, erstes Profil anlegen.
    /// Laeuft, solange in profiles.json noch keine Sprache steht (also bei einer frischen Installation).
    /// </summary>
    public partial class MainWindow
    {
        int setupStep;   // 0 = keine Einrichtung, 1 = Sprache, 2 = Willkommen
        TextBlock profHeading, profSub;

        void BuildSetupTiles(Action<UIElement, string, System.Action> tile, double size)
        {
            if (setupStep == 1)
            {
                // zweisprachig, solange noch keine Sprache gewaehlt ist
                profHeading.Text = "Sprache wählen  ·  Choose your language";
                profSub.Text = "";
                foreach (var (code, name) in L.Languages)
                {
                    var c = code;
                    tile(LetterFace(code.ToUpperInvariant(), code == "de" ? "#2C6BED" : "#1E9E8F", size), name, () => ChooseLanguage(c));
                }
                return;
            }
            profHeading.Text = "Willkommen bei Monolith";
            profSub.Text = "Richte dein erstes Profil ein.";
            tile(IconFace(U.IcPlus, size), "Profil erstellen", () => CreateProfileFlow(true));
            tile(IconFace(U.IcUser, size), "Erst mal als Gast", () => { FinishSetup(); Login(null); });
        }

        static UIElement LetterFace(string letters, string color, double size)
        {
            var t = U.Text(letters, size * 0.3, FontWeights.SemiBold);
            t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center;
            return new Grid { Width = size, Height = size, Children = { new Ellipse { Fill = U.Hex(color) }, t } };
        }

        void ChooseLanguage(string code)
        {
            L.Set(code);
            profiles.Language = code;
            profiles.Save();
            L.Refresh(this);   // alles schon Gebaute in die neue Sprache bringen
            setupStep = 2;
            RebuildProfileTiles();
            UpdateHints();
            Log.Write($"Ersteinrichtung: Sprache {code}");
        }

        void FinishSetup()
        {
            setupStep = 0;
            if (profiles.Language == null) { profiles.Language = L.Code; }
            profiles.Save();
        }

        /// <summary>Sprache in den Einstellungen geaendert: speichern und Monolith neu starten.</summary>
        void ChangeLanguage(string code)
        {
            if (code == L.Code) return;
            profiles.Language = code;
            profiles.Save();
            Confirm(code == "en" ? "Restart Monolith" : "Monolith neu starten",
                code == "en" ? "Monolith restarts to switch to English." : "Monolith startet neu, um auf Deutsch umzustellen.",
                code == "en" ? "Restart" : "Neu starten", RestartMonolith, code == "en" ? "Later" : "Später");
        }

        void AskRestart() =>
            Confirm("Monolith neu starten", "Die Änderung wird nach einem Neustart von Monolith übernommen.", "Neu starten", RestartMonolith, "Später");

        void RestartMonolith()
        {
            try
            {
                st.Save();
                var args = "--restart" + (!AppPaths.Dev ? "" : AppPaths.DevSuffix == "-Clean" ? " --clean" : " --dev");
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath, args) { UseShellExecute = false });
                Log.Write("Neustart");
                Application.Current.Shutdown();
            }
            catch (Exception e) { Log.Write("Neustart: " + e.Message); ShowToast("Monolith konnte nicht neu starten."); }
        }
    }
}
