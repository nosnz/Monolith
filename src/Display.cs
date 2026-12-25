using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace Konsole
{
    /// <summary>
    /// Hauptbildschirm: Aufloesung, Bildrate und HDR. Aufloesung/Bildrate ueber ChangeDisplaySettingsEx,
    /// HDR ueber die DisplayConfig-Schnittstelle ("Advanced Color"), wie es auch die Windows-Einstellungen tun.
    /// </summary>
    public static class Display
    {
        public sealed record Mode(int Width, int Height, int Hz);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public int dmFields;
            public int dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string device, int mode, ref DEVMODE dm);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsEx(string device, ref DEVMODE dm, IntPtr hwnd, int flags, IntPtr param);

        const int ENUM_CURRENT = -1, CDS_UPDATEREGISTRY = 1, DM_PELSWIDTH = 0x80000, DM_PELSHEIGHT = 0x100000, DM_DISPLAYFREQUENCY = 0x400000;

        static DEVMODE New() => new() { dmSize = (short)Marshal.SizeOf<DEVMODE>() };

        public static Mode Current()
        {
            var dm = New();
            return EnumDisplaySettings(null, ENUM_CURRENT, ref dm) ? new Mode(dm.dmPelsWidth, dm.dmPelsHeight, dm.dmDisplayFrequency) : null;
        }

        /// <summary>Alle Modi des Hauptbildschirms (32 Bit Farbe), ohne Doppelte.</summary>
        public static List<Mode> Modes()
        {
            var set = new HashSet<Mode>();
            var dm = New();
            for (int i = 0; EnumDisplaySettings(null, i, ref dm); i++)
                if (dm.dmBitsPerPel == 32 && dm.dmPelsWidth >= 1024) set.Add(new Mode(dm.dmPelsWidth, dm.dmPelsHeight, dm.dmDisplayFrequency));
            return set.ToList();
        }

        /// <summary>Modus setzen. true = hat geklappt.</summary>
        public static bool Set(Mode m)
        {
            var dm = New();
            if (!EnumDisplaySettings(null, ENUM_CURRENT, ref dm)) return false;
            dm.dmPelsWidth = m.Width; dm.dmPelsHeight = m.Height; dm.dmDisplayFrequency = m.Hz;
            dm.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY;
            int r = ChangeDisplaySettingsEx(null, ref dm, IntPtr.Zero, CDS_UPDATEREGISTRY, IntPtr.Zero);
            if (r != 0) Log.Write($"Bildschirmmodus {m}: Fehler {r}");
            return r == 0;
        }

        // ---------------------------------------------------------------- HDR (Advanced Color)

        [StructLayout(LayoutKind.Sequential)] struct LUID { public uint Low; public int High; }
        [StructLayout(LayoutKind.Sequential)] struct PATH_SOURCE { public LUID adapterId; public uint id, modeInfoIdx, statusFlags; }
        [StructLayout(LayoutKind.Sequential)] struct RATIONAL { public uint Num, Den; }
        [StructLayout(LayoutKind.Sequential)]
        struct PATH_TARGET
        {
            public LUID adapterId; public uint id, modeInfoIdx; public int outputTechnology, rotation, scaling;
            public RATIONAL refreshRate; public int scanLineOrdering; public bool targetAvailable; public uint statusFlags;
        }
        [StructLayout(LayoutKind.Sequential)] struct PATH_INFO { public PATH_SOURCE source; public PATH_TARGET target; public uint flags; }
        [StructLayout(LayoutKind.Sequential, Size = 64)] struct MODE_INFO { public int infoType; }
        [StructLayout(LayoutKind.Sequential)] struct HEADER { public int type; public int size; public LUID adapterId; public uint id; }
        [StructLayout(LayoutKind.Sequential)] struct GET_ADVANCED_COLOR { public HEADER header; public uint value; public int colorEncoding; public uint bitsPerColorChannel; }
        [StructLayout(LayoutKind.Sequential)] struct SET_ADVANCED_COLOR { public HEADER header; public uint value; }

        [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
        [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint paths, [Out] PATH_INFO[] p, ref uint modes, [Out] MODE_INFO[] m, IntPtr topology);
        [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(ref GET_ADVANCED_COLOR info);
        [DllImport("user32.dll")] static extern int DisplayConfigSetDeviceInfo(ref SET_ADVANCED_COLOR info);

        const uint QDC_ONLY_ACTIVE_PATHS = 2;

        static PATH_INFO? PrimaryPath()
        {
            if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out var np, out var nm) != 0) return null;
            var paths = new PATH_INFO[np]; var modes = new MODE_INFO[nm];
            if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref np, paths, ref nm, modes, IntPtr.Zero) != 0 || np == 0) return null;
            return paths[0];
        }

        /// <summary>null = Bildschirm kann kein HDR; sonst ob HDR gerade an ist.</summary>
        public static bool? HdrState()
        {
            try
            {
                var p = PrimaryPath();
                if (p == null) return null;
                var info = new GET_ADVANCED_COLOR
                {
                    header = new HEADER { type = 9, size = Marshal.SizeOf<GET_ADVANCED_COLOR>(), adapterId = p.Value.target.adapterId, id = p.Value.target.id },
                };
                if (DisplayConfigGetDeviceInfo(ref info) != 0) return null;
                bool supported = (info.value & 1) != 0, enabled = (info.value & 2) != 0;
                return supported ? enabled : null;
            }
            catch (Exception e) { Log.Write("HDR lesen: " + e.Message); return null; }
        }

        public static bool SetHdr(bool on)
        {
            try
            {
                var p = PrimaryPath();
                if (p == null) return false;
                var info = new SET_ADVANCED_COLOR
                {
                    header = new HEADER { type = 10, size = Marshal.SizeOf<SET_ADVANCED_COLOR>(), adapterId = p.Value.target.adapterId, id = p.Value.target.id },
                    value = on ? 1u : 0u,
                };
                return DisplayConfigSetDeviceInfo(ref info) == 0;
            }
            catch (Exception e) { Log.Write("HDR setzen: " + e.Message); return false; }
        }
    }
}
