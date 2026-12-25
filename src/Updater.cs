using System;
using System.Reflection;

namespace Konsole
{
    /// <summary>Versionsangabe. Ein Online-Update gibt es noch nicht: neue Versionen einfach mit dem Installer drueberinstallieren.</summary>
    public static class Updater
    {
        public static Version Current => Assembly.GetExecutingAssembly().GetName().Version is Version v ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : new Version(0, 0, 0);
        public static string CurrentText => $"{Current.Major}.{Current.Minor}.{Current.Build}";
    }
}
