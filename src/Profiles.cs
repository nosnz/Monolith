using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Konsole
{
    /// <summary>Ein Benutzerprofil. Alles Persoenliche liegt in einem eigenen Ordner (profiles\{Id}\state.json).</summary>
    public sealed class ProfileInfo
    {
        public string Id;
        public string Name;
        public string Avatar = "blue";
        public string Hash;      // Passwort, nur als PBKDF2-Hash gespeichert (null = kein Passwort)
        public string Salt;
        public string PassKind;  // "code" = Passcode aus 4 Controller-Tasten (wie auf der Konsole), sonst altes Textpasswort
        public long Created;
        public long LastUsed;
        public string SteamAccountId;   // verknuepftes Steam-Konto (32-Bit-Konto-ID, wie im userdata-Ordner)

        [JsonIgnore] public bool HasPassword => !string.IsNullOrEmpty(Hash);
        [JsonIgnore] public string StatePath => Path.Combine(ProfileStore.ProfilesDir, Id, "state.json");
        [JsonIgnore] public string Initial => string.IsNullOrWhiteSpace(Name) ? "?" : Name.Trim().Substring(0, 1).ToUpperInvariant();
    }

    /// <summary>Liste aller Profile und Einstellungen, die vor der Anmeldung gelten (z. B. Startintro).</summary>
    public sealed class ProfileStore
    {
        public List<ProfileInfo> Profiles = new();
        public bool Intro = true;
        public string Language;   // "de" / "en"; null = noch nie eingerichtet (dann laeuft die Ersteinrichtung)
        public string ParentHash, ParentSalt;   // Jugendschutz-Passcode (gilt fuer alle Profile), nur als Hash
        public string TextSize = "normal";      // Bedienungshilfe fuer alle Profile: normal, large, xl
        public bool HighContrast;               // Bedienungshilfe: kraeftigere Schrift, dunklere Flaechen

        static readonly JsonSerializerOptions Opt = new() { IncludeFields = true, WriteIndented = true };
        static string FilePath => Path.Combine(AppPaths.Data, "profiles.json");
        public static string ProfilesDir => Path.Combine(AppPaths.Data, "profiles");

        public static ProfileStore Load()
        {
            ProfileStore s = null;
            foreach (var f in new[] { FilePath, FilePath + ".bak" })   // beschaedigt: Sicherungskopie nehmen, nie Profile verlieren
            {
                try
                {
                    if (!File.Exists(f)) continue;
                    s = JsonSerializer.Deserialize<ProfileStore>(File.ReadAllText(f), Opt);
                    if (s != null) { if (f != FilePath) Log.Write("profiles.json beschädigt, Sicherung geladen"); break; }
                }
                catch (Exception e) { Log.Write($"{Path.GetFileName(f)}: {e.Message}"); }
            }
            if (s != null)
            {
                // Installationen von vor der Sprachauswahl: die waren Deutsch, keine Ersteinrichtung noetig
                if (s.Language == null && s.Profiles.Count > 0) { s.Language = "de"; s.Save(); }
                return s;
            }

            s = new ProfileStore();
            var old = Path.Combine(AppPaths.Data, "state.json");
            // Ganz neu (wie eine neue Konsole): keine Profile, keine Sprache -> Ersteinrichtung beim Start
            if (!File.Exists(old)) return s;

            // Umstieg von einer aelteren Version ohne Profile: bisherige Daten werden zum ersten Profil
            s.Language = "de";
            var first = s.Create(string.IsNullOrWhiteSpace(Environment.UserName) ? "Spieler" : Environment.UserName);
            try
            {
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(first.StatePath));
                    File.Copy(old, first.StatePath, false);
                    var st = AppState.Load(first.StatePath);
                    if (st.Settings != null)
                    {
                        s.Intro = st.Settings.Intro;
                        first.Avatar = st.Settings.Avatar is "photo" or "aurora" ? "photo" : st.Settings.Avatar;
                    }
                }
            }
            catch (Exception e) { Log.Write("Profil-Umzug: " + e.Message); }
            s.Save();
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(AppPaths.Data);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(this, Opt));
                if (File.Exists(FilePath)) File.Copy(FilePath, FilePath + ".bak", true);   // letzte gute Fassung behalten
                File.Move(tmp, FilePath, true);
            }
            catch (Exception e) { Log.Write("profiles.json speichern: " + e.Message); }
        }

        static readonly string[] Colors = { "blue", "teal", "red", "orange", "green", "grey" };

        public ProfileInfo Create(string name)
        {
            var p = new ProfileInfo
            {
                Id = Guid.NewGuid().ToString("N").Substring(0, 12),
                Name = name.Trim(),
                Avatar = Colors[Profiles.Count % Colors.Length],
                Created = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            };
            Profiles.Add(p);
            Save();
            return p;
        }

        public void Delete(ProfileInfo p)
        {
            Profiles.Remove(p);
            Save();
            try
            {
                var dir = Path.GetDirectoryName(p.StatePath);
                if (Directory.Exists(dir))
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(dir, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                        Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            }
            catch (Exception e) { Log.Write("Profil löschen: " + e.Message); }
        }

        // ---------------------------------------------------------------- Passwort

        public void SetPassword(ProfileInfo p, string password)
        {
            if (string.IsNullOrEmpty(password)) { p.Hash = p.Salt = p.PassKind = null; Save(); return; }
            var salt = RandomNumberGenerator.GetBytes(16);
            p.Salt = Convert.ToBase64String(salt);
            p.Hash = Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2(password, salt, 120_000, HashAlgorithmName.SHA256, 32));
            Save();
        }

        public static bool CheckPassword(ProfileInfo p, string password)
        {
            if (!p.HasPassword) return true;
            try
            {
                var salt = Convert.FromBase64String(p.Salt);
                var hash = Rfc2898DeriveBytes.Pbkdf2(password ?? "", salt, 120_000, HashAlgorithmName.SHA256, 32);
                return CryptographicOperations.FixedTimeEquals(hash, Convert.FromBase64String(p.Hash));
            }
            catch { return false; }
        }
    }
}
