// ChutPub - lit ce que joue Spotify / Deezer :
//  1) les infos "média" de Windows (celles qui s'affichent quand on appuie sur une touche volume),
//  2) le titre de la fenêtre Spotify ("Advertisement" pendant une pub, "Artiste - Titre" pour une chanson).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Windows.Foundation;
using Windows.Media.Control;

namespace ChutPub
{
    public class MediaInfo
    {
        public Player Player;
        public bool Present;      // une session média Windows existe pour cette appli
        public bool Playing;
        public string Title = "", Artist = "", Album = "";
    }

    public class MediaWatcher
    {
        GlobalSystemMediaTransportControlsSessionManager manager;
        DateTime nextManagerTry = DateTime.MinValue;
        bool loggedUnavailable;

        public List<MediaInfo> Read()
        {
            var result = new List<MediaInfo>();
            var mgr = GetManager();
            if (mgr == null) return result;
            IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions;
            try { sessions = mgr.GetSessions(); }
            catch (Exception e)
            {
                Log.Write("Infos média indisponibles : " + e.Message);
                manager = null; // on retentera
                return result;
            }
            foreach (var s in sessions)
            {
                try
                {
                    string aumid = s.SourceAppUserModelId ?? "";
                    string low = aumid.ToLowerInvariant();
                    Player p;
                    if (low.Contains("spotify")) p = Player.Spotify;
                    else if (low.Contains("deezer")) p = Player.Deezer;
                    else continue; // navigateurs et autres applis : on n'y touche jamais

                    var info = new MediaInfo { Player = p, Present = true };
                    var pb = s.GetPlaybackInfo();
                    if (pb != null)
                    {
                        var st = pb.PlaybackStatus;
                        info.Playing = st == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing
                                    || st == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Changing;
                    }
                    var props = Wait(s.TryGetMediaPropertiesAsync(), 1500);
                    if (props != null)
                    {
                        info.Title = props.Title ?? "";
                        info.Artist = props.Artist ?? "";
                        info.Album = props.AlbumTitle ?? "";
                    }
                    // Si une appli a plusieurs sessions, on garde celle qui joue.
                    MediaInfo existing = result.Find(x => x.Player == p);
                    if (existing == null) result.Add(info);
                    else if (!existing.Playing && info.Playing) { result.Remove(existing); result.Add(info); }
                }
                catch (Exception e)
                {
                    Log.Write("Lecture d'une session média impossible : " + e.Message);
                }
            }
            return result;
        }

        GlobalSystemMediaTransportControlsSessionManager GetManager()
        {
            if (manager != null) return manager;
            if (DateTime.UtcNow < nextManagerTry) return null;
            nextManagerTry = DateTime.UtcNow.AddSeconds(20);
            try
            {
                manager = Wait(GlobalSystemMediaTransportControlsSessionManager.RequestAsync(), 5000);
            }
            catch (Exception e)
            {
                if (!loggedUnavailable) { Log.Write("Infos média Windows indisponibles (" + e.Message + ") : détection par le titre de fenêtre seulement"); loggedUnavailable = true; }
                manager = null;
            }
            return manager;
        }

        static T Wait<T>(IAsyncOperation<T> op, int timeoutMs) where T : class
        {
            if (op == null) return null;
            using (var ev = new ManualResetEvent(false))
            {
                op.Completed = delegate { try { ev.Set(); } catch { } };
                if (op.Status == AsyncStatus.Started && !ev.WaitOne(timeoutMs))
                {
                    try { op.Cancel(); } catch { }
                    return null;
                }
            }
            if (op.Status != AsyncStatus.Completed) return null;
            return op.GetResults();
        }
    }

    /// <summary>Titre de la fenêtre principale de Spotify.</summary>
    public static class WindowTitles
    {
        delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr hwnd, out int pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder sb, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder sb, int max);

        static HashSet<int> pids = new HashSet<int>();
        static DateTime pidsTime = DateTime.MinValue;

        /// <summary>null si Spotify n'est pas lancé.</summary>
        public static string Spotify()
        {
            if ((DateTime.UtcNow - pidsTime).TotalSeconds > 2)
            {
                var set = new HashSet<int>();
                foreach (var p in Process.GetProcessesByName("Spotify")) { set.Add(p.Id); p.Dispose(); }
                pids = set;
                pidsTime = DateTime.UtcNow;
            }
            if (pids.Count == 0) return null;
            string found = "";
            var mine = pids;
            EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                int pid;
                GetWindowThreadProcessId(h, out pid);
                if (!mine.Contains(pid)) return true;
                var cls = new StringBuilder(256);
                GetClassName(h, cls, 256);
                if (!cls.ToString().StartsWith("Chrome_WidgetWin", StringComparison.Ordinal)) return true;
                var t = new StringBuilder(512);
                GetWindowText(h, t, 512);
                string title = t.ToString();
                if (title.Length == 0) return true;
                found = title;
                return false; // première fenêtre principale trouvée
            }, IntPtr.Zero);
            return found;
        }
    }
}
