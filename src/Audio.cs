using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace Konsole
{
    /// <summary>
    /// Kleiner Software-Synthesizer: alle Menuetoene und die Hintergrundmusik werden live erzeugt
    /// (keine Sounddateien). Ausgabe ueber winmm waveOut, gemischt in einem eigenen Thread.
    /// </summary>
    public sealed class Audio : IDisposable
    {
        const int Rate = 44100;
        const int Frames = 512;      // pro Puffer, ~12 ms
        const int Buffers = 4;

        public double SfxVolume = 0.8;
        public double MusicVolume = 0.6;
        public string MusicStyle = "space";   // calm, waves, space, off
        bool MusicOn => MusicStyle != "off" && MusicVolume > 0;
        string lastStyle;
        volatile bool paused;        // Fenster im Hintergrund: Musik ausblenden

        readonly ConcurrentQueue<Voice> incoming = new();
        readonly List<Voice> voices = new();
        readonly Reverb reverb = new();
        readonly Random rnd = new();
        Thread thread;
        volatile bool running;
        double musicLevel;
        double time, quiet;

        public void Start()
        {
            running = true;
            thread = new Thread(Run) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "Audio" };
            thread.Start();
        }

        public void SetPaused(bool p) => paused = p;

        /// <summary>--mute: ganz ohne Ton (fuer Testlaeufe).</summary>
        public static bool Muted;

        public void Dispose() { running = false; thread?.Join(500); }

        // ================================================================ Klaenge

        /// <summary>Wird bei jedem Menueklang ausgeloest (fuer das haptische Feedback des Controllers).</summary>
        public event Action<string> Played;

        public void Play(string name)
        {
            Played?.Invoke(name);
            if (SfxVolume <= 0) return;
            switch (name)
            {
                // Klangfarbe: weiche, holzige Tipper und Quinten nach oben oder unten, wenig Hall
                case "move":
                    Tone(520, f2: 430, d: 0.045, g: 0.13, rev: 0.03, lp: 2600, wave: Wave.Soft);
                    Noise(1800, 900, d: 0.018, a: 0.001, g: 0.03, rev: 0);
                    break;
                case "edge":
                    Tone(150, f2: 110, d: 0.09, g: 0.16, rev: 0.02, lp: 700, wave: Wave.Soft);
                    break;
                case "select":
                    Tone(392, d: 0.09, g: 0.12, rev: 0.08, lp: 3000, wave: Wave.Soft);
                    Tone(587.33, delay: 0.055, d: 0.20, g: 0.11, rev: 0.18, lp: 3400, wave: Wave.Soft);
                    break;
                case "back":
                    Tone(440, d: 0.08, g: 0.10, rev: 0.08, lp: 2600, wave: Wave.Soft);
                    Tone(293.66, delay: 0.055, d: 0.17, g: 0.11, rev: 0.12, lp: 2200, wave: Wave.Soft);
                    break;
                case "tab":
                    Tone(660, f2: 740, d: 0.06, g: 0.10, rev: 0.08, lp: 3200, wave: Wave.Soft);
                    break;
                case "open":
                    Tone(196, f2: 392, a: 0.02, d: 0.22, g: 0.12, rev: 0.2, lp: 1800, wave: Wave.Soft);
                    Tone(587.33, delay: 0.09, d: 0.28, g: 0.05, rev: 0.3, lp: 3000, wave: Wave.Soft);
                    break;
                case "close":
                    Tone(392, f2: 196, a: 0.01, d: 0.20, g: 0.12, rev: 0.15, lp: 1600, wave: Wave.Soft);
                    break;
                case "trophy":
                    Tone(98, a: 0.01, d: 0.7, g: 0.16, rev: 0.2, lp: 500);
                    Tone(392, d: 0.16, g: 0.10, rev: 0.25, lp: 4000, wave: Wave.Soft);
                    Tone(587.33, delay: 0.13, d: 0.16, g: 0.10, rev: 0.3, lp: 4000, wave: Wave.Soft);
                    foreach (var f in new[] { 783.99, 1174.66, 1567.98 }) Tone(f, delay: 0.27, d: 1.1, g: 0.055, rev: 0.6, lp: 5000, wave: Wave.Soft);
                    break;
                case "capture":
                    Noise(2400, 700, d: 0.035, a: 0.001, g: 0.22, rev: 0.03);
                    Noise(1500, 500, d: 0.05, a: 0.001, g: 0.16, rev: 0.05);
                    break;
                case "toast":
                    Tone(587.33, d: 0.14, g: 0.09, rev: 0.2, lp: 3600, wave: Wave.Soft);
                    Tone(880, delay: 0.11, d: 0.35, g: 0.08, rev: 0.35, lp: 3600, wave: Wave.Soft);
                    break;
                case "boot":
                    // zum Startbild: tiefer Druck, waehrend die Facetten aufleuchten steigt eine Tonreihe, der Glanz bekommt einen offenen Quintklang
                    Tone(36.71, a: 0.9, hold: 1.3, d: 2.6, g: 0.20, rev: 0.3, lp: 300);
                    Tone(73.42, a: 1.1, hold: 1.0, d: 2.4, g: 0.10, rev: 0.4, lp: 600, wave: Wave.Soft);
                    foreach (var (f, i) in new[] { (293.66, 0), (329.63, 1), (440.0, 2), (587.33, 3), (659.25, 4), (880.0, 5) })
                        Tone(f, delay: 0.5 + i * 0.19, d: 0.5, g: 0.03 + i * 0.004, rev: 0.6, lp: 3000, wave: Wave.Soft, pan: -0.5 + i * 0.2);
                    foreach (var f in new[] { 146.83, 220.0, 440.0, 587.33, 1174.66 })
                        Tone(f, delay: 1.75, a: 0.03, hold: 0.4, d: 2.8, g: f > 1000 ? 0.018 : 0.05, rev: 0.8, lp: 3800, wave: Wave.Soft);
                    break;
                case "login":
                    foreach (var (f, i) in new[] { (220.0, 0), (329.63, 1), (440.0, 2), (659.25, 3) })
                        Tone(f, delay: i * 0.05, a: 0.02, d: 0.9, g: 0.055, rev: 0.45, lp: 3000, wave: Wave.Soft);
                    break;
                case "launch":
                    Tone(55, f2: 110, a: 0.5, d: 1.1, g: 0.18, rev: 0.25, lp: 500);
                    foreach (var f in new[] { 220.0, 329.63, 440.0, 659.25 })
                        Tone(f, delay: 0.45, a: 0.05, hold: 0.2, d: 1.4, g: 0.045, rev: 0.6, lp: 3000, wave: Wave.Soft);
                    break;
            }
        }

        enum Wave { Sine, Triangle, Soft }

        void Tone(double f, double d = 0.2, double g = 0.05, double delay = 0, double a = 0.003, double hold = 0,
                  double rev = 0.2, double f2 = 0, double lp = 0, double partial = 0, double pg = 0,
                  Wave wave = Wave.Sine, double pan = 0, bool music = false)
        {
            incoming.Enqueue(new ToneVoice
            {
                Freq = f, Freq2 = f2 > 0 ? f2 : f, Attack = a, Hold = hold, Decay = d, Gain = g,
                Start = (int)(delay * Rate), Send = rev, Partial = partial, PartialGain = pg,
                Kind = (int)wave, Pan = pan, Music = music,
                Lp = lp > 0 ? 1 - Math.Exp(-2 * Math.PI * lp / Rate) : 1,
            });
        }

        void Noise(double from, double to, double d, double g, double rev = 0.2, double a = 0.06, bool music = false)
        {
            incoming.Enqueue(new NoiseVoice { From = from, To = to, Decay = d, Attack = a, Gain = g, Send = rev, Seed = rnd.Next(), Music = music });
        }

        // ================================================================ Musik

        int chordIdx, step;
        double nextChord, nextSparkle, nextStep;

        void MusicTick(string style)
        {
            if (style == "waves") WavesTick();
            else if (style == "space") DeepTick();
            else GlowTick();
        }

        // "Kristall": glaeserne, weit auseinander liegende Toene ueber offenen Quinten
        static readonly double[][] WChords =
        {
            new[] { 73.42, 146.83, 220.00, 329.63 },
            new[] { 65.41, 130.81, 196.00, 293.66 },
            new[] { 87.31, 130.81, 220.00, 349.23 },
            new[] { 98.00, 146.83, 220.00, 293.66 },
        };
        static readonly double[][] WArps =
        {
            new[] { 880.00, 1318.51, 587.33, 1174.66, 659.25, 987.77, 1760.00, 880.00 },
            new[] { 783.99, 1174.66, 587.33, 1046.50, 659.25, 1318.51, 783.99, 987.77 },
            new[] { 698.46, 1046.50, 880.00, 1318.51, 523.25, 783.99, 1396.91, 880.00 },
            new[] { 783.99, 987.77, 587.33, 1174.66, 880.00, 1318.51, 987.77, 587.33 },
        };
        static readonly bool[] WPattern = { true, false, false, true, false, false, true, false, false, false, true, false, false, true, false, false };
        const double WStep = 0.42;

        void WavesTick()
        {
            while (time >= nextStep)
            {
                int bar = (step / 16) % 4, s = step % 16;
                if (s == 0)
                {
                    var c = WChords[bar];
                    Tone(c[0], a: 0.08, hold: 3.4, d: 2.6, g: 0.055, rev: 0.3, lp: 500, music: true);
                    for (int i = 1; i < c.Length; i++)
                        Tone(c[i], a: 1.4, hold: 2.6, d: 3.2, g: 0.014, rev: 0.85, lp: 1600, wave: Wave.Soft, pan: (i - 2) * 0.4, music: true);
                }
                if (WPattern[s])
                {
                    var f = WArps[bar][s % 8];
                    if (step / 64 % 2 == 1 && s >= 8) f *= 2;   // jede zweite Runde eine Oktave hoeher
                    Tone(f, a: 0.003, d: 1.5, g: 0.022, rev: 0.65, partial: 2.0, pg: 0.3, pan: s % 2 == 0 ? -0.35 : 0.35, music: true);
                    Tone(f * 2, delay: 0.15, a: 0.003, d: 0.8, g: 0.005, rev: 0.9, music: true);
                }
                step++;
                nextStep += WStep;
            }
        }

        /// <summary>Fernes Echo: derselbe Ton mehrmals, leiser, abwechselnd links und rechts.</summary>
        void Echo(double f, double g, double delay, double d, double gap, int n, double lp)
        {
            for (int i = 0; i < n; i++)
                Tone(f, delay: delay + i * gap, a: 0.012, d: d, g: g * Math.Pow(0.52, i), rev: 0.7 + 0.1 * i, lp: lp / (1 + 0.35 * i),
                    wave: Wave.Soft, pan: (i % 2 == 0 ? -0.45 : 0.45), music: true);
        }

        // "Tiefe": dunkler Grundton, ruhiger Puls, breite Flaechen und ferne Rufe mit Echo, 72 Schlaege pro Minute
        static readonly double[][] DChords =
        {
            new[] { 73.42, 146.83, 220.00, 261.63, 329.63 },  // Dm9
            new[] { 58.27, 146.83, 174.61, 220.00, 349.23 },  // Bbmaj7
            new[] { 87.31, 130.81, 196.00, 220.00, 329.63 },  // Fmaj9
            new[] { 65.41, 130.81, 196.00, 293.66, 392.00 },  // Csus2
        };
        static readonly double[][] DCalls =
        {
            new[] { 440.00, 659.25, 587.33 },
            new[] { 587.33, 523.25, 349.23 },
            new[] { 392.00, 523.25, 659.25 },
            new[] { 587.33, 783.99, 440.00 },
        };
        const double Beat = 60.0 / 72;

        void DeepTick()
        {
            while (time >= nextStep)
            {
                int s = step % 16, bar = step / 16;
                var c = DChords[bar % 4];
                if (s == 0)
                {
                    double len = 16 * Beat;
                    Tone(c[0], a: 2.2, hold: len - 4, d: 4, g: 0.060, rev: 0.15, lp: 260, music: true);
                    Tone(c[0] * 2.003, a: 3, hold: len - 5, d: 4, g: 0.022, rev: 0.4, lp: 420, wave: Wave.Soft, music: true);
                    for (int i = 1; i < c.Length; i++)
                    {
                        double p = (i - 2.5) * 0.45;
                        Tone(c[i], a: 4, hold: len - 7, d: 6, g: 0.015, rev: 0.8, lp: 900, wave: Wave.Soft, pan: p, music: true);
                        Tone(c[i] * 1.005, a: 5, hold: len - 8, d: 6, g: 0.010, rev: 0.9, lp: 700, wave: Wave.Soft, pan: -p, music: true);
                    }
                    Noise(260, 1100, d: 9, a: 5, g: 0.012, rev: 0.8, music: true);   // Luft
                }
                // Puls: zwei weiche Schlaege, der zweite leiser
                if (s % 4 == 0) Tone(c[0] * 1.35, f2: c[0], a: 0.012, d: 0.55, g: 0.055, rev: 0.12, lp: 300, music: true);
                if (s % 4 == 1) Tone(c[0] * 1.2, f2: c[0], a: 0.012, d: 0.4, g: 0.025, rev: 0.12, lp: 260, music: true);
                // Ruf: nur jeden zweiten Takt ganz, sonst ein einzelner Ton
                var call = DCalls[bar % 4];
                if (s == 5) Echo(call[0], 0.026, 0, 1.6, Beat * 0.75, 4, 2200);
                if (bar % 2 == 0 && s == 7) Echo(call[1], 0.024, 0, 1.8, Beat * 0.75, 4, 2200);
                if (bar % 2 == 0 && s == 8) Echo(call[2], 0.022, Beat / 2, 2.4, Beat * 0.75, 5, 1800);
                if (s == 13 && rnd.NextDouble() < 0.6) Tone(call[rnd.Next(3)] * 2, a: 1.2, d: 3, g: 0.006, rev: 1.0, pan: rnd.NextDouble() - 0.5, music: true);
                step++;
                nextStep += Beat;
            }
        }

        // "Leuchten": heller und waermer, ohne Puls, weiche Filzklavier-Toene ueber Flaechen
        static readonly double[][] GChords =
        {
            new[] { 98.00, 196.00, 246.94, 293.66, 369.99 },  // Gmaj7
            new[] { 82.41, 164.81, 246.94, 293.66, 392.00 },  // Em7
            new[] { 65.41, 196.00, 246.94, 329.63, 369.99 },  // Cmaj7(#11)
            new[] { 73.42, 146.83, 220.00, 293.66, 329.63 },  // Dadd9
        };
        static readonly int[] GOrder = { 1, 3, 2, 4, 3, 1, 4, 2 };

        void GlowTick()
        {
            const double st = 0.62;
            while (time >= nextStep)
            {
                int s = step % 16, bar = step / 16;
                var c = GChords[bar % 4];
                if (s == 0)
                    for (int i = 0; i < c.Length; i++)
                    {
                        double p = (i - 2) * 0.4;
                        Tone(c[i], a: 3, hold: 5, d: 5.5, g: i == 0 ? 0.045 : 0.013, rev: 0.8, lp: i == 0 ? 400 : 1200, wave: Wave.Soft, pan: i == 0 ? 0 : p, music: true);
                        if (i > 0) Tone(c[i] * 0.996, a: 4, hold: 4, d: 5.5, g: 0.009, rev: 0.9, lp: 900, wave: Wave.Soft, pan: -p, music: true);
                    }
                // nicht jeder Schritt klingt, damit Luft bleibt
                if (s is 2 or 3 or 5 or 8 or 10 or 11 or 14 && rnd.NextDouble() < 0.8)
                {
                    double f = c[GOrder[(s + bar * 3) % 8]] * 2;
                    Tone(f, a: 0.008, d: 1.9, g: 0.024, rev: 0.6, lp: 1700, wave: Wave.Soft, pan: s % 2 == 0 ? -0.3 : 0.3, music: true);
                    Tone(f, delay: st * 1.5, a: 0.02, d: 1.6, g: 0.009, rev: 0.9, lp: 1100, wave: Wave.Soft, pan: s % 2 == 0 ? 0.5 : -0.5, music: true);
                }
                step++;
                nextStep += st;
            }
        }

        /// <summary>--musik ORDNER: jeden Stil stumm als WAV schreiben, zum Pruefen und Probehoeren.</summary>
        public static void RenderFiles(string dir, int seconds)
        {
            System.IO.Directory.CreateDirectory(dir);
            System.Threading.Tasks.Parallel.ForEach(new[] { "space", "calm", "waves" }, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 2 }, style =>
            {
                var a = new Audio { MusicStyle = style, MusicVolume = 0.6 };
                var mix = new float[Frames * 2];
                int blocks = seconds * Rate / Frames, bytes = blocks * Frames * 4;
                using var w = new System.IO.BinaryWriter(System.IO.File.Create(System.IO.Path.Combine(dir, style + ".wav")));
                w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)2);
                w.Write(Rate); w.Write(Rate * 4); w.Write((short)4); w.Write((short)16); w.Write("data"u8); w.Write(bytes);
                for (int b = 0; b < blocks; b++)
                {
                    a.Mix(mix);
                    foreach (var v in mix) w.Write((short)(Math.Clamp(v, -1f, 1f) * 32000));
                }
            });
        }

        // ================================================================ Mischpult

        void Mix(float[] outBuf)
        {
            var dryL = new float[Frames]; var dryR = new float[Frames]; var send = new float[Frames];
            while (incoming.TryDequeue(out var v)) voices.Add(v);

            var style = MusicStyle;
            if (style != lastStyle)
            {
                lastStyle = style;
                nextChord = nextSparkle = nextStep = time + 0.4;
                step = 0; chordIdx = 0;
            }
            double target = MusicOn && !paused ? 1 : 0;
            bool musicWanted = target > 0 || musicLevel > 0.001;
            if (MusicOn && !paused) MusicTick(style);
            else
            {
                nextChord = Math.Max(nextChord, time + 1.0); nextSparkle = Math.Max(nextSparkle, time + 1.0);
                nextStep = Math.Max(nextStep, time + 1.0);
            }

            var mDryL = new float[Frames]; var mDryR = new float[Frames]; var mSend = new float[Frames];
            for (int i = voices.Count - 1; i >= 0; i--)
            {
                var v = voices[i];
                if (v.Music) { if (musicWanted) v.Render(mDryL, mDryR, mSend, Frames); else v.Done = true; }
                else v.Render(dryL, dryR, send, Frames);
                if (v.Done) voices.RemoveAt(i);
            }

            double fade = 1.0 / (Rate * 1.5);   // Musik blendet in 1,5 s ein bzw. aus
            float sv = Muted ? 0 : (float)SfxVolume, mv = Muted ? 0 : (float)MusicVolume;
            // Nichts zu hoeren und Hall abgeklungen: Stille ausgeben, ohne zu rechnen (spart Leistung im Spiel)
            if (voices.Count == 0 && target == 0 && musicLevel < 0.0001) quiet += (double)Frames / Rate; else quiet = 0;
            if (quiet > 6)
            {
                musicLevel = 0;
                Array.Clear(outBuf);
                time += (double)Frames / Rate;
                return;
            }
            for (int n = 0; n < Frames; n++)
            {
                musicLevel += Math.Clamp(target - musicLevel, -fade, fade);
                float ml = (float)musicLevel * mv;
                float s = send[n] * sv + mSend[n] * ml;
                reverb.Process(s, out float rl, out float rr);
                float l = dryL[n] * sv + mDryL[n] * ml + rl;
                float r = dryR[n] * sv + mDryR[n] * ml + rr;
                outBuf[n * 2] = (float)Math.Tanh(l * 1.2) * 0.9f;
                outBuf[n * 2 + 1] = (float)Math.Tanh(r * 1.2) * 0.9f;
            }
            time += (double)Frames / Rate;
        }

        abstract class Voice
        {
            public bool Done, Music;
            public double Gain, Send, Pan;
            public int Start;
            public abstract void Render(float[] l, float[] r, float[] send, int frames);
        }

        sealed class ToneVoice : Voice
        {
            public double Freq, Freq2, Attack, Hold, Decay, Partial, PartialGain, Lp = 1;
            public int Kind;
            double phase, phase2, t, lpState;

            public override void Render(float[] l, float[] r, float[] send, int frames)
            {
                double dt = 1.0 / Rate;
                double total = Attack + Hold + Decay;
                double gl = Math.Sqrt(0.5 * (1 - Pan)), gr = Math.Sqrt(0.5 * (1 + Pan));
                for (int n = 0; n < frames; n++)
                {
                    if (Start > 0) { Start--; continue; }
                    if (t >= total) { Done = true; return; }
                    double env = t < Attack ? t / Attack
                        : t < Attack + Hold ? 1
                        : Math.Exp(-(t - Attack - Hold) * 6.9 / Decay);
                    if (t < Attack) env = env * env * (3 - 2 * env);   // weicher Einsatz
                    double f = Freq2 == Freq ? Freq : Freq * Math.Pow(Freq2 / Freq, Math.Min(1, t / (Attack + Decay)));
                    phase += f * dt; if (phase > 1) phase -= 1;
                    double s = Kind switch
                    {
                        1 => 1 - 4 * Math.Abs(phase - 0.5),
                        2 => Math.Sin(2 * Math.PI * phase) + 0.18 * Math.Sin(4 * Math.PI * phase) + 0.06 * Math.Sin(6 * Math.PI * phase),
                        _ => Math.Sin(2 * Math.PI * phase),
                    };
                    if (Partial > 0)
                    {
                        phase2 += f * Partial * dt; if (phase2 > 1) phase2 -= 1;
                        s += PartialGain * Math.Sin(2 * Math.PI * phase2) * Math.Exp(-t * 14);
                    }
                    lpState += (s - lpState) * Lp;
                    float v = (float)(lpState * env * Gain);
                    l[n] += (float)(v * gl); r[n] += (float)(v * gr);
                    send[n] += (float)(v * Send);
                    t += dt;
                }
            }
        }

        sealed class NoiseVoice : Voice
        {
            public double From, To, Decay, Attack;
            public int Seed;
            double t, low, band;
            uint state;

            public override void Render(float[] l, float[] r, float[] send, int frames)
            {
                if (state == 0) state = (uint)Seed | 1;
                double dt = 1.0 / Rate;
                double total = Attack + Decay;
                for (int n = 0; n < frames; n++)
                {
                    if (t >= total) { Done = true; return; }
                    state ^= state << 13; state ^= state >> 17; state ^= state << 5;
                    double w = (state / (double)uint.MaxValue) * 2 - 1;
                    double p = Math.Min(1, t / total);
                    double fc = From * Math.Pow(To / From, p);
                    double f = 2 * Math.Sin(Math.PI * Math.Min(fc, Rate / 6.0) / Rate);
                    const double q = 0.9;
                    low += f * band;
                    double high = w - low - q * band;
                    band += f * high;
                    double env = t < Attack ? Math.Sin(t / Attack * Math.PI / 2) : Math.Exp(-(t - Attack) * 5.5 / Decay);
                    float v = (float)(band * env * Gain);
                    l[n] += v; r[n] += v;
                    send[n] += (float)(v * Send);
                    t += dt;
                }
            }
        }

        /// <summary>Freeverb-artiger Hall, damit alles weich und raeumlich klingt.</summary>
        sealed class Reverb
        {
            readonly Comb[] cl, cr; readonly Allpass[] al, ar;
            public Reverb()
            {
                int[] c = { 1116, 1188, 1277, 1356, 1422, 1491 };
                int[] a = { 556, 441, 341 };
                cl = Array.ConvertAll(c, x => new Comb(x)); cr = Array.ConvertAll(c, x => new Comb(x + 23));
                al = Array.ConvertAll(a, x => new Allpass(x)); ar = Array.ConvertAll(a, x => new Allpass(x + 23));
            }
            public void Process(float input, out float l, out float r)
            {
                float x = input * 0.12f, ol = 0, or = 0;
                foreach (var c in cl) ol += c.Process(x);
                foreach (var c in cr) or += c.Process(x);
                foreach (var a in al) ol = a.Process(ol);
                foreach (var a in ar) or = a.Process(or);
                l = ol; r = or;
            }
            sealed class Comb
            {
                readonly float[] buf; int i; float store;
                public Comb(int n) { buf = new float[n]; }
                public float Process(float x)
                {
                    float y = buf[i];
                    store = y * 0.75f + store * 0.25f;
                    buf[i] = x + store * 0.87f;
                    if (++i >= buf.Length) i = 0;
                    return y;
                }
            }
            sealed class Allpass
            {
                readonly float[] buf; int i;
                public Allpass(int n) { buf = new float[n]; }
                public float Process(float x)
                {
                    float b = buf[i];
                    buf[i] = x + b * 0.5f;
                    if (++i >= buf.Length) i = 0;
                    return b - x;
                }
            }
        }

        // ================================================================ waveOut

        [StructLayout(LayoutKind.Sequential)]
        struct WaveFormat { public ushort Tag, Channels; public uint SampleRate, BytesPerSec; public ushort BlockAlign, Bits, Size; }

        [StructLayout(LayoutKind.Sequential)]
        struct WaveHdr { public IntPtr Data; public uint Length, Recorded; public IntPtr User; public uint Flags, Loops; public IntPtr Next, Reserved; }

        [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr h, uint dev, ref WaveFormat fmt, IntPtr cb, IntPtr inst, uint flags);
        [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, uint size);
        [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, uint size);
        [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr h, IntPtr hdr, uint size);
        [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr h);

        void Run()
        {
            var fmt = new WaveFormat { Tag = 1, Channels = 2, SampleRate = Rate, Bits = 16, BlockAlign = 4, BytesPerSec = Rate * 4 };
            var evt = new AutoResetEvent(false);
            const uint CALLBACK_EVENT = 0x50000, WHDR_DONE = 1;
            if (waveOutOpen(out var h, 0xFFFFFFFF, ref fmt, evt.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CALLBACK_EVENT) != 0)
            {
                Log.Write("Audio: kein Ausgabegeraet");
                return;
            }
            uint hdrSize = (uint)Marshal.SizeOf<WaveHdr>();
            int flagsOffset = (int)Marshal.OffsetOf<WaveHdr>("Flags");
            int bytes = Frames * 4;
            var hdrs = new IntPtr[Buffers];
            var mix = new float[Frames * 2];
            var pcm = new short[Frames * 2];

            void Fill(IntPtr hdr)
            {
                Mix(mix);
                for (int i = 0; i < mix.Length; i++) pcm[i] = (short)(Math.Clamp(mix[i], -1f, 1f) * 32000);
                var data = Marshal.ReadIntPtr(hdr, 0);
                Marshal.Copy(pcm, 0, data, pcm.Length);
            }

            for (int b = 0; b < Buffers; b++)
            {
                var hdr = new WaveHdr { Data = Marshal.AllocHGlobal(bytes), Length = (uint)bytes };
                hdrs[b] = Marshal.AllocHGlobal((int)hdrSize);
                Marshal.StructureToPtr(hdr, hdrs[b], false);
                waveOutPrepareHeader(h, hdrs[b], hdrSize);
                Fill(hdrs[b]);
                waveOutWrite(h, hdrs[b], hdrSize);
            }
            try
            {
                while (running)
                {
                    evt.WaitOne(20);
                    foreach (var hdr in hdrs)
                    {
                        if (((uint)Marshal.ReadInt32(hdr, flagsOffset) & WHDR_DONE) == 0) continue;
                        try { Fill(hdr); }
                        catch (Exception e) { Log.Write("Audio: " + e.Message); Array.Clear(pcm); }
                        waveOutWrite(h, hdr, hdrSize);
                    }
                }
            }
            finally
            {
                waveOutReset(h);
                foreach (var hdr in hdrs)
                {
                    waveOutUnprepareHeader(h, hdr, hdrSize);
                    Marshal.FreeHGlobal(Marshal.ReadIntPtr(hdr, 0));
                    Marshal.FreeHGlobal(hdr);
                }
                waveOutClose(h);
            }
        }
    }
}
