using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Konsole
{
    /// <summary>Systeminformationen fuer die Einstellungen (nur lokal gelesen).</summary>
    public static class SystemInfo
    {
        [StructLayout(LayoutKind.Sequential)]
        struct MemStatus
        {
            public uint Length, Load;
            public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExtended;
        }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MemStatus m);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);

        public static List<(string, string)> Read()
        {
            var l = new List<(string, string)>();
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
                string name = k?.GetValue("ProductName") as string ?? "Windows";
                int.TryParse(k?.GetValue("CurrentBuild") as string, out int build);
                if (build >= 22000) name = name.Replace("Windows 10", "Windows 11");
                l.Add(("Betriebssystem", $"{name} {k?.GetValue("DisplayVersion")}".Trim()));
            }
            catch { }
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
                var cpu = (k?.GetValue("ProcessorNameString") as string)?.Trim();
                if (!string.IsNullOrEmpty(cpu)) l.Add(("Prozessor", cpu));
            }
            catch { }
            try
            {
                var m = new MemStatus { Length = (uint)Marshal.SizeOf<MemStatus>() };
                if (GlobalMemoryStatusEx(ref m)) l.Add(("Arbeitsspeicher", $"{Math.Round(m.TotalPhys / 1073741824.0)} GB"));
            }
            catch { }
            try
            {
                using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
                if (cls != null)
                    foreach (var sub in cls.GetSubKeyNames())
                    {
                        if (sub.Length != 4) continue;
                        using var k = cls.OpenSubKey(sub);
                        var gpu = k?.GetValue("DriverDesc") as string;
                        if (gpu != null && !gpu.Contains("Basic", StringComparison.OrdinalIgnoreCase) && !gpu.Contains("Virtual", StringComparison.OrdinalIgnoreCase))
                        { l.Add(("Grafikkarte", gpu)); break; }
                    }
            }
            catch { }
            l.Add(("Bildschirm", $"{GetSystemMetrics(0)} × {GetSystemMetrics(1)}"));
            l.Add(("Monolith-Version", Updater.CurrentText));
            return l;
        }
    }
}
