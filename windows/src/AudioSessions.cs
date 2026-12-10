// ChutPub - accès au mélangeur de volume Windows (Core Audio / WASAPI), sans bibliothèque externe.
// Chaque appli qui fait du son a une "session" par sortie audio : on ne règle que celles de Spotify / Deezer.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ChutPub
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumeratorCom { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item(int index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        [PreserveSig] int OpenPropertyStore(int access, out IntPtr props);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr sessionGuid, int streamFlags, out IntPtr sessionControl);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr sessionGuid, int streamFlags, out IntPtr audioVolume);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessionEnum);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid ctx);
        [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
        [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid ctx);
        [PreserveSig] int GetGroupingParam(out Guid g);
        [PreserveSig] int SetGroupingParam(ref Guid g, ref Guid ctx);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr n);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr n);
        [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetProcessId(out int pid);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float level, ref Guid ctx);
        [PreserveSig] int GetMasterVolume(out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    /// <summary>Une session audio d'une appli (une ligne du mélangeur de volume).</summary>
    public class AppAudioSession : IVolumeSession
    {
        readonly ISimpleAudioVolume vol;
        readonly string id;
        public readonly int ProcessId;
        public readonly string ProcessName;
        public readonly bool Active;
        static Guid ctx = new Guid("6f1c8f8e-4c55-4b4c-9a61-7c0c1b9a3c11"); // "signature" de ChutPub

        internal AppAudioSession(ISimpleAudioVolume vol, string id, int pid, string name, bool active)
        {
            this.vol = vol; this.id = id; ProcessId = pid; ProcessName = name; Active = active;
        }

        public string Id { get { return id; } }

        public float GetVolume()
        {
            float v;
            int hr = vol.GetMasterVolume(out v);
            if (hr != 0) throw new COMException("GetMasterVolume", hr);
            return v;
        }

        public void SetVolume(float v)
        {
            if (v < 0f) v = 0f;
            if (v > 1f) v = 1f;
            int hr = vol.SetMasterVolume(v, ref ctx);
            if (hr != 0) throw new COMException("SetMasterVolume", hr);
        }
    }

    /// <summary>Photo instantanée de toutes les sessions audio de toutes les sorties actives.</summary>
    public sealed class AudioSnapshot : IDisposable
    {
        public readonly List<AppAudioSession> Sessions = new List<AppAudioSession>();
        readonly List<object> com = new List<object>();

        static readonly Dictionary<int, string> nameCache = new Dictionary<int, string>();
        static DateTime nameCacheTime = DateTime.MinValue;

        const int eRender = 0, DEVICE_STATE_ACTIVE = 1, CLSCTX_ALL = 23, AudioSessionStateActive = 1;

        public static AudioSnapshot Take()
        {
            var snap = new AudioSnapshot();
            try { snap.Fill(); }
            catch (Exception e) { Log.Write("Lecture du mélangeur impossible : " + e.Message); }
            return snap;
        }

        void Fill()
        {
            lock (nameCache)
            {
                if ((DateTime.UtcNow - nameCacheTime).TotalSeconds > 10) { nameCache.Clear(); nameCacheTime = DateTime.UtcNow; }
            }
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            com.Add(enumerator);
            IMMDeviceCollection devices;
            if (enumerator.EnumAudioEndpoints(eRender, DEVICE_STATE_ACTIVE, out devices) != 0 || devices == null) return;
            com.Add(devices);
            int count;
            devices.GetCount(out count);
            Guid iidManager = new Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");
            for (int i = 0; i < count; i++)
            {
                IMMDevice device;
                if (devices.Item(i, out device) != 0 || device == null) continue;
                com.Add(device);
                object o;
                if (device.Activate(ref iidManager, CLSCTX_ALL, IntPtr.Zero, out o) != 0 || o == null) continue;
                com.Add(o);
                var manager = o as IAudioSessionManager2;
                if (manager == null) continue;
                IAudioSessionEnumerator sessions;
                if (manager.GetSessionEnumerator(out sessions) != 0 || sessions == null) continue;
                com.Add(sessions);
                int n;
                sessions.GetCount(out n);
                for (int j = 0; j < n; j++)
                {
                    object so;
                    if (sessions.GetSession(j, out so) != 0 || so == null) continue;
                    com.Add(so);
                    var ctl = so as IAudioSessionControl2;
                    var vol = so as ISimpleAudioVolume;
                    if (ctl == null || vol == null) continue;
                    int pid;
                    if (ctl.GetProcessId(out pid) != 0 || pid == 0) continue;
                    string sid;
                    if (ctl.GetSessionIdentifier(out sid) != 0 || string.IsNullOrEmpty(sid)) continue;
                    int state;
                    ctl.GetState(out state);
                    Sessions.Add(new AppAudioSession(vol, sid, pid, ProcessNameOf(pid), state == AudioSessionStateActive));
                }
            }
        }

        static string ProcessNameOf(int pid)
        {
            lock (nameCache)
            {
                string name;
                if (nameCache.TryGetValue(pid, out name)) return name;
                try { using (var p = Process.GetProcessById(pid)) name = p.ProcessName; }
                catch { name = ""; }
                nameCache[pid] = name;
                return name;
            }
        }

        public static bool BelongsTo(Player player, string processName)
        {
            if (string.IsNullOrEmpty(processName)) return false;
            string n = processName.ToLowerInvariant();
            if (player == Player.Spotify) return n == "spotify";
            return n == "deezer" || n.StartsWith("deezer");
        }

        public List<IVolumeSession> For(Player player)
        {
            var list = new List<IVolumeSession>();
            foreach (var s in Sessions) if (BelongsTo(player, s.ProcessName)) list.Add(s);
            return list;
        }

        public bool AnyActive(Player player)
        {
            foreach (var s in Sessions) if (s.Active && BelongsTo(player, s.ProcessName)) return true;
            return false;
        }

        public void Dispose()
        {
            for (int i = com.Count - 1; i >= 0; i--)
            {
                try { if (com[i] != null && Marshal.IsComObject(com[i])) Marshal.ReleaseComObject(com[i]); } catch { }
            }
            com.Clear();
            Sessions.Clear();
        }
    }
}
