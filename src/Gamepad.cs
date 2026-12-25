using System;
using System.Runtime.InteropServices;

namespace Konsole
{
    public enum Btn { Up, Down, Left, Right, A, B, X, Y, LB, RB, Start, Back, Guide, LT, RT }

    /// <summary>
    /// Xbox-kompatible Controller ueber XInput: Tasten mit Wiederholung, Guide-Taste (wie die PS-Taste),
    /// Akkustand und Vibration. Die View-Taste loest auch im Spiel einen Screenshot aus.
    /// </summary>
    public sealed class Gamepad
    {
        [StructLayout(LayoutKind.Sequential)]
        struct XGamepad { public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
        [StructLayout(LayoutKind.Sequential)]
        struct XState { public uint Packet; public XGamepad Pad; }
        [StructLayout(LayoutKind.Sequential)]
        struct XVibration { public ushort Left, Right; }
        [StructLayout(LayoutKind.Sequential)]
        struct XBattery { public byte Type, Level; }

        // Ordinal 100 = XInputGetStateEx, liefert zusaetzlich die Guide-Taste
        [DllImport("xinput1_4.dll", EntryPoint = "#100")] static extern int GetStateEx14(int i, out XState s);
        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")] static extern int GetState14(int i, out XState s);
        [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")] static extern int GetState910(int i, out XState s);
        [DllImport("xinput1_4.dll", EntryPoint = "XInputSetState")] static extern int SetState14(int i, ref XVibration v);
        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetBatteryInformation")] static extern int Battery14(int i, byte devType, out XBattery b);

        static int mode;   // 0 = GetStateEx, 1 = GetState 1.4, 2 = 9.1.0, 3 = nichts
        static int GetState(int i, out XState s)
        {
            s = default;
            try
            {
                if (mode == 0) return GetStateEx14(i, out s);
                if (mode == 1) return GetState14(i, out s);
                if (mode == 2) return GetState910(i, out s);
            }
            catch (Exception) { mode++; }
            return -1;
        }

        public event Action<Btn> Pressed;
        /// <summary>View-Taste gedrueckt, auch wenn die Konsole im Hintergrund ist.</summary>
        public event Action Capture;
        /// <summary>View-Taste gehalten: Clip aufnehmen.</summary>
        public event Action Clip;
        double backDownAt; bool backClipped;
        /// <summary>Guide-Taste, waehrend ein anderes Programm (z. B. ein Spiel) vorne ist.</summary>
        public event Action GuideInBackground;
        /// <summary>Andere Taste, waehrend ein anderes Fenster vorne ist (z. B. Steams Installationsfenster).</summary>
        public event Action<Btn> PressedInBackground;
        public bool Connected { get; private set; }
        /// <summary>Controller in Slot (0..3, = Spieler 1..4) verbunden (true) oder getrennt (false).</summary>
        public event Action<int, bool> SlotChanged;
        /// <summary>Linker Stick zaehlt als Steuerkreuz (aus im Mauszeiger-Modus des Browsers).</summary>
        public bool StickAsDpad = true;
        /// <summary>Sticks -1..1 (Totzone abgezogen, Y nach oben positiv) und rechter Trigger 0..1.</summary>
        public double LeftX { get; private set; }
        public double LeftY { get; private set; }
        public double RightX { get; private set; }
        public double RightY { get; private set; }
        public double RightTrigger { get; private set; }
        public int Count { get; private set; }
        /// <summary>-1 kein Controller, 0..3 Akkustand, 4 per Kabel, 5 verbunden (Akku unbekannt).</summary>
        public int BatteryLevel { get; private set; } = -1;

        readonly bool[] connected = new bool[4];
        readonly bool[] prev = new bool[15];
        readonly double[] next = new double[15];
        double lastProbe = -10, lastBattery = -100, rumbleUntil;
        const double Delay = 0.38, Rate = 0.095;

        /// <summary>Einmal pro Bild aufrufen. now in Sekunden.</summary>
        bool appActive = true;

        public void Poll(double now, bool active)
        {
            appActive = active;
            var down = new bool[15];
            bool probe = now - lastProbe > 2.0;   // getrennte Slots nur selten abfragen, das ist teuer
            if (probe) lastProbe = now;
            int count = 0;
            double lx = 0, ly = 0, rx = 0, ry = 0, rt = 0;
            for (int i = 0; i < 4; i++)
            {
                if (!connected[i] && !probe) continue;
                bool was = connected[i];
                connected[i] = GetState(i, out var s) == 0;
                if (was != connected[i]) SlotChanged?.Invoke(i, connected[i]);
                if (!connected[i]) continue;
                count++;
                var p = s.Pad;
                const int T = 18000;
                bool B(int mask) => (p.Buttons & mask) != 0;
                bool st = StickAsDpad;
                down[(int)Btn.Up] |= B(0x0001) || st && p.LY > T;
                down[(int)Btn.Down] |= B(0x0002) || st && p.LY < -T;
                down[(int)Btn.Left] |= B(0x0004) || st && p.LX < -T;
                down[(int)Btn.Right] |= B(0x0008) || st && p.LX > T;
                static double Axis(short v) { double a = v / 32767.0; double m = Math.Abs(a); return m < 0.18 ? 0 : Math.Sign(a) * (m - 0.18) / 0.82; }
                if (Math.Abs(Axis(p.LX)) + Math.Abs(Axis(p.LY)) > Math.Abs(lx) + Math.Abs(ly)) { lx = Axis(p.LX); ly = Axis(p.LY); }
                if (Math.Abs(Axis(p.RX)) + Math.Abs(Axis(p.RY)) > Math.Abs(rx) + Math.Abs(ry)) { rx = Axis(p.RX); ry = Axis(p.RY); }
                rt = Math.Max(rt, p.RT / 255.0);
                down[(int)Btn.Start] |= B(0x0010);
                down[(int)Btn.Back] |= B(0x0020);
                down[(int)Btn.LB] |= B(0x0100);
                down[(int)Btn.RB] |= B(0x0200);
                down[(int)Btn.Guide] |= B(0x0400);
                down[(int)Btn.A] |= B(0x1000);
                down[(int)Btn.B] |= B(0x2000);
                down[(int)Btn.X] |= B(0x4000);
                down[(int)Btn.Y] |= B(0x8000);
                down[(int)Btn.LT] |= p.LT > 140;   // Trigger als Tasten (z. B. fuer den Passcode)
                down[(int)Btn.RT] |= p.RT > 140;
            }
            LeftX = lx; LeftY = ly; RightX = rx; RightY = ry; RightTrigger = rt;
            if (probe || count > 0) { Connected = count > 0 || Array.Exists(connected, c => c); Count = count; }

            if (now - lastBattery > 10) { lastBattery = now; ReadBattery(); }
            if (rumbleUntil > 0 && now >= rumbleUntil) { rumbleUntil = 0; SetRumble(0, 0); }

            for (int b = 0; b < down.Length; b++)
            {
                // View-Taste: kurz = Screenshot (beim Loslassen), gehalten = Clip der letzten Sekunden
                if (b == (int)Btn.Back)
                {
                    if (down[b] && !prev[b]) { backDownAt = now; backClipped = false; }
                    else if (down[b] && !backClipped && now - backDownAt >= 0.8) { backClipped = true; Clip?.Invoke(); }
                    else if (!down[b] && prev[b] && !backClipped) Capture?.Invoke();
                    prev[b] = down[b];
                    continue;
                }
                if (down[b] && !prev[b])
                {
                    next[b] = now + Delay;
                    if (active) Pressed?.Invoke((Btn)b);
                    else if (b == (int)Btn.Guide) GuideInBackground?.Invoke();
                    else PressedInBackground?.Invoke((Btn)b);
                }
                else if (down[b] && b <= (int)Btn.Right && now >= next[b])
                {
                    next[b] = now + Rate;
                    if (active) Pressed?.Invoke((Btn)b);
                }
                prev[b] = down[b];
            }
        }

        void ReadBattery()
        {
            int lvl = -1;
            for (int i = 0; i < 4; i++)
            {
                if (!connected[i]) continue;
                lvl = Math.Max(lvl, 5);                                  // verbunden, Akku unbekannt
                try
                {
                    if (Battery14(i, 0, out var b) != 0) continue;
                    if (b.Type == 1) lvl = Math.Max(lvl == 5 ? 4 : lvl, 4);  // Kabel
                    else if (b.Type is 2 or 3) lvl = lvl == 5 ? b.Level : Math.Max(lvl, b.Level);
                }
                catch (Exception) { }
            }
            BatteryLevel = lvl;
        }

        /// <summary>Kurzer Impuls nur in den Trigger-Motoren.</summary>
        public void TriggerTick(double now, double lt, double rt, double seconds)
        {
            if (rumbleUntil > now + seconds && rumbleUntil - now > 0.15) return;   // laengeres Ruetteln laeuft
            SetRumble(0, 0, Math.Clamp(lt, 0, 1), Math.Clamp(rt, 0, 1));
            rumbleUntil = now + seconds;
        }

        /// <summary>Ganz kurzes, leichtes Antippen (nur der kleine Motor), wie haptisches Feedback.</summary>
        public void Tick(double now, double strength, double seconds)
        {
            if (strength <= 0 || rumbleUntil > now + seconds) return;   // laufendes staerkeres Ruetteln nicht abschneiden
            SetRumble((ushort)(strength * 0.35 * 65535), (ushort)(Math.Clamp(strength, 0, 1) * 65535));
            rumbleUntil = now + seconds;
        }

        /// <summary>Kurz vibrieren lassen. strength 0..1.</summary>
        public void Rumble(double now, double strength, double seconds)
        {
            if (strength <= 0) return;
            ushort v = (ushort)(Math.Clamp(strength, 0, 1) * 65535);
            SetRumble(v, (ushort)(v * 0.6));
            rumbleUntil = now + seconds;
        }

        /// <summary>Alle vier Motoren einzeln: Griffe links/rechts und Trigger links/rechts (je 0..1).</summary>
        public void Vibrate(double now, double left, double right, double leftTrigger, double rightTrigger, double seconds)
        {
            SetRumble((ushort)(Math.Clamp(left, 0, 1) * 65535), (ushort)(Math.Clamp(right, 0, 1) * 65535), leftTrigger, rightTrigger);
            rumbleUntil = now + seconds;
        }

        // Windows.Gaming.Input kann zusaetzlich die Trigger-Motoren ("Impulse Triggers") ansteuern, XInput nicht.
        Windows.Gaming.Input.Gamepad wgi;
        bool wgiHooked;

        void HookWgi()
        {
            if (wgiHooked) return;
            wgiHooked = true;
            try
            {
                Windows.Gaming.Input.Gamepad.GamepadAdded += (_, g) => wgi ??= g;
                Windows.Gaming.Input.Gamepad.GamepadRemoved += (_, g) => { if (wgi == g) wgi = null; };
                var list = Windows.Gaming.Input.Gamepad.Gamepads;
                if (list.Count > 0) wgi = list[0];
            }
            catch (Exception e) { Log.Write("Windows.Gaming.Input: " + e.Message); }
        }

        /// <summary>True, wenn die Windows-Schnittstelle mit Trigger-Motoren verfuegbar ist.</summary>
        public bool HasWgi { get { HookWgi(); return wgi != null; } }

        bool xinputOn;   // XInput hat gerade Motoren an (muss eigens wieder aus, WGI stoppt sie nicht)

        /// <summary>Alle Motoren aus, ueber beide Schnittstellen (auch eine Vibration, die ein Spiel stehen liess).</summary>
        public void StopAll()
        {
            rumbleUntil = 0;
            HookWgi();
            try { if (wgi != null) wgi.Vibration = default; } catch { }
            XSet(0, 0, true);
        }

        void XSet(ushort l, ushort r, bool force = false)
        {
            if (!force && l == 0 && r == 0 && !xinputOn) return;
            for (int i = 0; i < 4; i++)
            {
                if (!connected[i] && !force) continue;
                var v = new XVibration { Left = l, Right = r };
                try { SetState14(i, ref v); } catch (Exception) { return; }
            }
            xinputOn = l != 0 || r != 0;
        }

        void SetRumble(ushort l, ushort r, double lt = 0, double rt = 0)
        {
            HookWgi();
            // Windows.Gaming.Input vibriert nur fuer das Programm im Vordergrund. Im Hintergrund (z. B. Screenshot
            // waehrend ein Spiel laeuft) deshalb XInput nehmen, das wenigstens die Griffe ansteuert.
            if (wgi != null && appActive)
            {
                try
                {
                    wgi.Vibration = new Windows.Gaming.Input.GamepadVibration
                    {
                        LeftMotor = l / 65535.0, RightMotor = r / 65535.0, LeftTrigger = lt, RightTrigger = rt,
                    };
                    // im Hintergrund per XInput gestartetes Ruetteln stoppt WGI nicht: dort eigens ausschalten
                    if (xinputOn) XSet(0, 0);
                    return;
                }
                catch (Exception e) { Log.Write("Vibration (WGI): " + e.Message); wgi = null; }
            }
            XSet(l, r);
            // umgekehrt: eine Vibration, die vorne per WGI lief, beim Wechsel in den Hintergrund ebenfalls stoppen
            if (l == 0 && r == 0) try { if (wgi != null) wgi.Vibration = default; } catch { }
        }
    }
}
