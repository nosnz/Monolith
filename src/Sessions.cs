using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;

namespace Konsole
{
    /// <summary>
    /// Spielzeit pro Sitzung und Tag (fuer "Letzte Sitzung", Wochenrueckblick und Jugendschutz-Limit).
    /// Gemessen wird, solange Steam ein Spiel als laufend meldet, pro Profil gespeichert.
    /// </summary>
    public partial class MainWindow
    {
        string sessionItem;          // Spiel der laufenden Sitzung
        double sessionSeconds, lastTrack = -1, minuteAcc;
        bool limitWarned, limitHit;

        static string Today => DateTime.Now.ToString("yyyy-MM-dd");

        void TrackPlaytime()
        {
            double now = clock.Elapsed.TotalSeconds;
            double dt = lastTrack < 0 ? 0 : Math.Min(5, now - lastTrack);
            lastTrack = now;
            var run = RunningItem;
            if (run == null) { EndSession(); return; }
            if (sessionItem != run.Id) { EndSession(); sessionItem = run.Id; sessionSeconds = 0; minuteAcc = 0; }
            sessionSeconds += dt;
            minuteAcc += dt;
            if (minuteAcc < 60) return;
            minuteAcc -= 60;
            if (!st.Days.TryGetValue(Today, out var day)) st.Days[Today] = day = new Dictionary<string, int>();
            day[run.Id] = day.GetValueOrDefault(run.Id) + 1;
            st.LastSessionMin[run.Id] = (int)(sessionSeconds / 60);
            if ((int)(sessionSeconds / 60) % 5 == 0) st.Save();
            CheckDailyLimit(run);
        }

        void EndSession()
        {
            if (sessionItem == null) return;
            if (sessionSeconds >= 60) { st.LastSessionMin[sessionItem] = (int)(sessionSeconds / 60); st.Save(); }
            sessionItem = null; sessionSeconds = 0; minuteAcc = 0;
        }

        /// <summary>Alte Tage wegraeumen (nur die letzten 60 Tage werden gebraucht).</summary>
        void PruneDays()
        {
            var cut = DateTime.Now.AddDays(-60).ToString("yyyy-MM-dd");
            foreach (var k in st.Days.Keys.Where(k => string.CompareOrdinal(k, cut) < 0).ToList()) st.Days.Remove(k);
        }

        int MinutesOn(string day) => st.Days.TryGetValue(day, out var d) ? d.Values.Sum() : 0;

        /// <summary>Minuten pro Spiel in den letzten n Tagen (heute eingeschlossen).</summary>
        Dictionary<string, int> MinutesLastDays(int n)
        {
            var sum = new Dictionary<string, int>();
            for (int i = 0; i < n; i++)
                if (st.Days.TryGetValue(DateTime.Now.AddDays(-i).ToString("yyyy-MM-dd"), out var d))
                    foreach (var (k, v) in d) sum[k] = sum.GetValueOrDefault(k) + v;
            return sum;
        }

        static string Duration(int min) => min >= 60 ? (min % 60 == 0 ? $"{min / 60} Std." : $"{min / 60} Std. {min % 60} Min.") : $"{min} Min.";

        // ---------------------------------------------------------------- Jugendschutz

        void CheckDailyLimit(Item run)
        {
            int limit = S.DailyLimit;
            if (limit <= 0) return;
            int today = MinutesOn(Today);
            if (today >= limit - 5 && today < limit && !limitWarned)
            {
                limitWarned = true;
                Notify("Noch 5 Minuten Spielzeit für heute", true, "toast");
                Rumble(0.4, 0.25);
            }
            if (today >= limit && !limitHit)
            {
                limitHit = true;
                Notify("Die Spielzeit für heute ist um", true, "toast");
                Rumble(0.5, 0.4);
                if (S.LimitCloseGame)
                    Delay(60000, async () =>
                    {
                        if (RunningItem != run) return;
                        Log.Write($"Jugendschutz: {run.Name} wird geschlossen");
                        await Running.QuitGame(run);
                    });
            }
        }

        bool ParentCodeSet => !string.IsNullOrEmpty(profiles.ParentHash);

        /// <summary>Jugendschutz-Einstellungen nur mit dem Jugendschutz-Passcode (beim ersten Mal wird er festgelegt).</summary>
        void WithParentCode(System.Action then)
        {
            if (!ParentCodeSet)
            {
                OpenPasscode("Jugendschutz-Passcode festlegen", "Damit nur Erwachsene die Grenzen ändern können.", first =>
                {
                    Delay(10, () => OpenPasscode("Passcode bestätigen", "Drücke dieselben vier Tasten noch einmal.", second =>
                    {
                        if (second != first) { PasscodeReject("Die Passcodes stimmen nicht überein. Noch einmal."); return false; }
                        var salt = RandomNumberGenerator.GetBytes(16);
                        profiles.ParentSalt = Convert.ToBase64String(salt);
                        profiles.ParentHash = Convert.ToBase64String(Rfc2898DeriveBytes.Pbkdf2(second, salt, 120_000, HashAlgorithmName.SHA256, 32));
                        profiles.Save();
                        Delay(250, then);
                        return true;
                    }));
                    return false;
                });
                return;
            }
            OpenPasscode("Jugendschutz-Passcode", "Gib den Jugendschutz-Passcode ein.", code =>
            {
                try
                {
                    if (PassLocked(PasscodeReject)) return false;
                    var hash = Rfc2898DeriveBytes.Pbkdf2(code, Convert.FromBase64String(profiles.ParentSalt), 120_000, HashAlgorithmName.SHA256, 32);
                    if (!PassResult(CryptographicOperations.FixedTimeEquals(hash, Convert.FromBase64String(profiles.ParentHash)))) { PasscodeReject("Falscher Passcode"); return false; }
                }
                catch { PasscodeReject("Falscher Passcode"); return false; }
                Delay(250, then);
                return true;
            });
        }
    }
}
