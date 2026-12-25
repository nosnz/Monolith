using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace Konsole
{
    /// <summary>
    /// Sprachen. Der Quelltext ist auf Deutsch geschrieben; jede andere Sprache ist eine Textdatei in lang\
    /// (eingebettet), Zeile fuer Zeile "Deutsch => Uebersetzung" (\s am Rand = Leerzeichen). Zeilen mit ~ sind Muster fuer zusammengesetzte
    /// Texte (Regex auf den deutschen Text; $1 = Gruppe wie sie ist, %1 = Gruppe ebenfalls uebersetzt).
    /// Uebersetzt wird zentral in LText, dem TextBlock, den die ganze Oberflaeche benutzt.
    /// </summary>
    public static class L
    {
        public static readonly (string code, string name)[] Languages = { ("de", "Deutsch"), ("en", "English") };
        public static string Code { get; private set; } = "de";

        static Dictionary<string, string> exact = new();
        static List<(Regex re, string rep)> patterns = new();
        static readonly Dictionary<string, string> cache = new();

        /// <summary>Sprache setzen (vor dem Aufbau der Oberflaeche). Unbekannte Codes = Deutsch.</summary>
        public static void Set(string code)
        {
            Code = code == "en" ? "en" : "de";
            exact = new Dictionary<string, string>();
            patterns = new List<(Regex, string)>();
            cache.Clear();
            var culture = CultureInfo.GetCultureInfo(Code == "en" ? "en-US" : "de-DE");
            CultureInfo.CurrentCulture = culture; CultureInfo.CurrentUICulture = culture;
            CultureInfo.DefaultThreadCurrentCulture = culture; CultureInfo.DefaultThreadCurrentUICulture = culture;
            if (Code == "de") return;
            try
            {
                var res = Application.GetResourceStream(new Uri($"pack://application:,,,/lang/{Code}.txt"));
                if (res == null) return;
                using var r = new StreamReader(res.Stream);
                string line;
                while ((line = r.ReadLine()) != null)
                {
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int tab = line.IndexOf(" => ", StringComparison.Ordinal);
                    if (tab <= 0) continue;
                    var de = line.Substring(0, tab); var tr = Unescape(line.Substring(tab + 4));
                    if (!de.StartsWith("~")) de = Unescape(de);   // Muster sind Regex, dort bedeutet \s etwas anderes
                    if (de.StartsWith("~")) patterns.Add((new Regex(de.Substring(1), RegexOptions.Compiled), tr));
                    else exact[de] = tr;
                }
            }
            catch (Exception e) { Log.Write("Sprache: " + e.Message); }
        }

        /// <summary>Alle schon angezeigten Texte neu uebersetzen (nach einem Sprachwechsel ohne Neustart).</summary>
        public static void Refresh(DependencyObject root)
        {
            if (root is LText t) t.CoerceValue(TextBlock.TextProperty);
            foreach (var child in LogicalTreeHelper.GetChildren(root))
                if (child is DependencyObject d) Refresh(d);
        }

        static string Unescape(string s) => s.Replace("\\t", "\t").Replace("\\n", "\n").Replace("\\s", " ");

        /// <summary>Text in die eingestellte Sprache bringen (unbekannte Texte, z. B. Spielnamen, bleiben wie sie sind).</summary>
        public static string T(string s)
        {
            if (Code == "de" || string.IsNullOrEmpty(s)) return s;
            if (cache.TryGetValue(s, out var c)) return c;
            var result = Translate(s, 0);
            if (cache.Count > 4000) cache.Clear();
            cache[s] = result;
            return result;
        }

        static string Translate(string s, int depth)
        {
            if (exact.TryGetValue(s, out var e)) return e;
            if (depth > 4) return s;
            foreach (var (re, rep) in patterns)
            {
                var m = re.Match(s);
                if (!m.Success) continue;
                return Regex.Replace(rep, @"([$%])(\d)", x =>
                {
                    int g = x.Groups[2].Value[0] - '0';
                    var v = g < m.Groups.Count ? m.Groups[g].Value : "";
                    return x.Groups[1].Value == "%" && v.Length > 0 ? Translate(v, depth + 1) : v;
                });
            }
            // zusammengesetzte Zeilen ("A   ·   B") Stueck fuer Stueck
            const string Sep = "   ·   ";
            if (s.Contains(Sep))
            {
                var parts = s.Split(Sep);
                for (int i = 0; i < parts.Length; i++) parts[i] = Translate(parts[i], depth + 1);
                return string.Join(Sep, parts);
            }
            return s;
        }
    }

    /// <summary>TextBlock, der seinen Text automatisch in die eingestellte Sprache bringt.</summary>
    public sealed class LText : TextBlock
    {
        static LText()
        {
            TextProperty.OverrideMetadata(typeof(LText), new FrameworkPropertyMetadata(string.Empty, null, (_, v) => L.T(v as string)));
        }
    }
}
