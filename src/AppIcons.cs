using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Konsole
{
    /// <summary>Echte Programm-Symbole (256 px) fuer eigene Apps, statt leerer Kacheln.</summary>
    public static class AppIcons
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHDefExtractIcon(string file, int index, uint flags, out IntPtr large, out IntPtr small, uint size);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);

        static readonly ConcurrentDictionary<string, ImageSource> Cache = new();

        /// <summary>Datei, deren Symbol zu einem Eintrag passt (auch fuer Links wie steam:// oder ms-settings:).</summary>
        public static string IconFile(Item it)
        {
            if (it.Exe != null) return it.Exe;
            var uri = it.LaunchUri ?? "";
            var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (uri.StartsWith("steam:", StringComparison.OrdinalIgnoreCase) && Library.SteamRoot != null)
                return Path.Combine(Library.SteamRoot, "steam.exe");
            if (uri.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase))
                return Path.Combine(win, "ImmersiveControlPanel", "SystemSettings.exe");
            return null;
        }

        public static ImageSource Get(Item it)
        {
            var file = IconFile(it);
            if (file == null || !File.Exists(file)) return null;
            return Cache.GetOrAdd(file, f =>
            {
                try
                {
                    if (SHDefExtractIcon(f, 0, 0, out var large, out var small, (16u << 16) | 256u) != 0 || large == IntPtr.Zero) return null;
                    try
                    {
                        var src = Imaging.CreateBitmapSourceFromHIcon(large, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        src.Freeze();
                        return src;
                    }
                    finally
                    {
                        DestroyIcon(large);
                        if (small != IntPtr.Zero) DestroyIcon(small);
                    }
                }
                catch (Exception e) { Log.Write($"Symbol {f}: {e.Message}"); return null; }
            });
        }
    }
}
