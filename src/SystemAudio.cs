using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Konsole
{
    /// <summary>
    /// Windows-Lautstaerke und Audio-Ausgabegeraet (TV, Headset, Lautsprecher) ueber die Core-Audio-Schnittstelle.
    /// Das Umschalten des Standardgeraets nutzt IPolicyConfig, wie es auch das Windows-Audio-Menue tut.
    /// </summary>
    public static class SystemAudio
    {
        public sealed record Device(string Id, string Name);

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumerator { }
        [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")] class PolicyConfigClient { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
            int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceCollection
        {
            int GetCount(out int count);
            int Item(int index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
            int OpenPropertyStore(int access, out IPropertyStore store);
            int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            int GetState(out int state);
        }

        [StructLayout(LayoutKind.Sequential)] struct PropertyKey { public Guid fmtid; public int pid; }

        [StructLayout(LayoutKind.Explicit)]
        struct PropVariant { [FieldOffset(0)] public short vt; [FieldOffset(8)] public IntPtr p; }

        [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            int GetCount(out int count);
            int GetAt(int index, out PropertyKey key);
            int GetValue(ref PropertyKey key, out PropVariant value);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            int RegisterControlChangeNotify(IntPtr notify);
            int UnregisterControlChangeNotify(IntPtr notify);
            int GetChannelCount(out int count);
            int SetMasterVolumeLevel(float db, ref Guid ctx);
            int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
            int GetMasterVolumeLevel(out float db);
            int GetMasterVolumeLevelScalar(out float level);
            int SetChannelVolumeLevel(int ch, float db, ref Guid ctx);
            int SetChannelVolumeLevelScalar(int ch, float level, ref Guid ctx);
            int GetChannelVolumeLevel(int ch, out float db);
            int GetChannelVolumeLevelScalar(int ch, out float level);
            int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
            int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }

        [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPolicyConfig
        {
            int GetMixFormat(IntPtr a, IntPtr b);
            int GetDeviceFormat(IntPtr a, int b, IntPtr c);
            int ResetDeviceFormat(IntPtr a);
            int SetDeviceFormat(IntPtr a, IntPtr b, IntPtr c);
            int GetProcessingPeriod(IntPtr a, int b, IntPtr c, IntPtr d);
            int SetProcessingPeriod(IntPtr a, IntPtr b);
            int GetShareMode(IntPtr a, IntPtr b);
            int SetShareMode(IntPtr a, IntPtr b);
            int GetPropertyValue(IntPtr a, IntPtr b, IntPtr c);
            int SetPropertyValue(IntPtr a, IntPtr b, IntPtr c);
            int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
        }

        const int Render = 0, Active = 1;
        static Guid ctx = Guid.Empty;
        static PropertyKey FriendlyName = new() { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };

        static IMMDeviceEnumerator Enumerator() => (IMMDeviceEnumerator)new MMDeviceEnumerator();

        static IAudioEndpointVolume Volume()
        {
            Enumerator().GetDefaultAudioEndpoint(Render, 0, out var dev);
            var iid = typeof(IAudioEndpointVolume).GUID;
            dev.Activate(ref iid, 23, IntPtr.Zero, out var o);
            return (IAudioEndpointVolume)o;
        }

        /// <summary>Lautstaerke 0..100, -1 wenn unbekannt.</summary>
        public static int GetVolume()
        {
            try { Volume().GetMasterVolumeLevelScalar(out var v); return (int)Math.Round(v * 100); } catch { return -1; }
        }

        public static void SetVolume(int percent)
        {
            try { var v = Volume(); v.SetMasterVolumeLevelScalar(Math.Clamp(percent, 0, 100) / 100f, ref ctx); if (percent > 0) v.SetMute(false, ref ctx); }
            catch (Exception e) { Log.Write("Lautstärke: " + e.Message); }
        }

        public static bool IsMuted() { try { Volume().GetMute(out var m); return m; } catch { return false; } }
        public static void SetMuted(bool mute) { try { Volume().SetMute(mute, ref ctx); } catch (Exception e) { Log.Write("Stumm: " + e.Message); } }

        public static List<Device> Outputs()
        {
            var list = new List<Device>();
            try
            {
                Enumerator().EnumAudioEndpoints(Render, Active, out var col);
                col.GetCount(out int n);
                for (int i = 0; i < n; i++)
                {
                    col.Item(i, out var d);
                    d.GetId(out var id);
                    d.OpenPropertyStore(0, out var store);
                    var key = FriendlyName;
                    store.GetValue(ref key, out var pv);
                    var name = pv.vt == 31 ? Marshal.PtrToStringUni(pv.p) : id;
                    list.Add(new Device(id, name));
                }
            }
            catch (Exception e) { Log.Write("Audiogeräte: " + e.Message); }
            return list;
        }

        public static string DefaultOutputId()
        {
            try { Enumerator().GetDefaultAudioEndpoint(Render, 0, out var d); d.GetId(out var id); return id; } catch { return null; }
        }

        public static bool SetDefaultOutput(string id)
        {
            try
            {
                var pc = (IPolicyConfig)new PolicyConfigClient();
                for (int role = 0; role < 3; role++) pc.SetDefaultEndpoint(id, role);   // Konsole, Multimedia, Kommunikation
                return true;
            }
            catch (Exception e) { Log.Write("Ausgabegerät: " + e.Message); return false; }
        }
    }
}
