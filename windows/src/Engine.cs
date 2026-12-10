// ChutPub - le "moteur" qui tourne en arrière-plan : toutes les 0,2 s il regarde ce que jouent
// Spotify et Deezer, décide si c'est une pub, et coupe / remonte le volume de l'appli concernée.
using System;
using System.Collections.Generic;
using System.Threading;

namespace ChutPub
{
    public class PlayerStatus
    {
        public Player Player;
        public bool Running, Playing, IsAd, Silenced, Ramping;
        public string Title = "", Artist = "";

        public string Signature()
        {
            return Player + "|" + Running + Playing + IsAd + Silenced + Ramping + "|" + Title + "|" + Artist;
        }
    }

    public class Engine
    {
        readonly PlayerController[] controllers;
        readonly MediaWatcher media = new MediaWatcher();
        readonly object tickLock = new object();
        Thread thread;
        volatile bool stopRequested;

        List<MediaInfo> lastMedia = new List<MediaInfo>();
        string lastWindow;
        DateTime lastMediaRead = DateTime.MinValue, lastRecoveryCheck = DateTime.MinValue;
        DateTime bareTitleSince = DateTime.MinValue;
        readonly Dictionary<Player, string> lastDetectLog = new Dictionary<Player, string>();
        string lastStatusSig = "";

        static readonly TimeSpan MediaInterval = TimeSpan.FromMilliseconds(200);
        static readonly TimeSpan BareTitleDelay = TimeSpan.FromSeconds(1);

        /// <summary>Appelé (depuis le fil du moteur) quand l'état affiché change.</summary>
        public event Action<List<PlayerStatus>> StatusChanged;

        public Engine()
        {
            controllers = new[] { new PlayerController(Player.Spotify), new PlayerController(Player.Deezer) };
            foreach (var c in controllers)
            {
                var cc = c;
                foreach (var kv in Settings.LoadPending(c.Player)) c.Recovery[kv.Key] = kv.Value;
                if (c.Recovery.Count > 0) Log.Write("Volumes de " + c.Player + " à remettre suite à un arrêt précédent : " + c.Recovery.Count);
                c.Log = Log.Write;
                c.Persist = delegate { Settings.SavePending(cc.Player, cc.PendingRestore()); };
            }
        }

        public void Start()
        {
            thread = new Thread(Run);
            thread.IsBackground = true;
            thread.Name = "ChutPub-moteur";
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        /// <summary>Arrête le moteur et remet tous les volumes tout de suite.</summary>
        public void Stop()
        {
            stopRequested = true;
            if (thread != null && !thread.Join(4000)) RestoreAll();
        }

        void Run()
        {
            Log.Write("ChutPub démarré");
            try
            {
                while (!stopRequested)
                {
                    bool fast = false;
                    try { fast = Tick(DateTime.UtcNow); }
                    catch (Exception e) { Log.Write("Erreur (le moteur continue) : " + e.Message); }
                    Thread.Sleep(fast ? 40 : 200);
                }
            }
            finally
            {
                RestoreAll();
                Log.Write("ChutPub arrêté : volumes remis comme avant");
            }
        }

        public void RestoreAll()
        {
            lock (tickLock)
            {
                try
                {
                    using (var snap = AudioSnapshot.Take())
                    {
                        foreach (var c in controllers)
                        {
                            try { c.RestoreNow(snap.For(c.Player)); }
                            catch (Exception e) { Log.Write("Remise du volume impossible : " + e.Message); }
                        }
                    }
                }
                catch (Exception e) { Log.Write("Remise du volume impossible : " + e.Message); }
            }
        }

        bool Tick(DateTime now)
        {
            lock (tickLock)
            {
                if (stopRequested) return false;
                if (now - lastMediaRead >= MediaInterval)
                {
                    lastMedia = media.Read();
                    lastWindow = WindowTitles.Spotify();
                    lastMediaRead = now;
                }

                AudioSnapshot snap = null;
                try
                {
                    bool fast = false;
                    bool recoveryDue = (now - lastRecoveryCheck).TotalSeconds >= 1;
                    var statuses = new List<PlayerStatus>();
                    foreach (var c in controllers)
                    {
                        MediaInfo mi = lastMedia.Find(x => x.Player == c.Player);
                        var st = new PlayerStatus { Player = c.Player };
                        if (c.Player == Player.Spotify) DetectSpotify(mi, now, ref snap, st);
                        else DetectDeezer(mi, st);

                        bool need = st.IsAd || c.State != MuteState.Normal || (c.Recovery.Count > 0 && recoveryDue);
                        IList<IVolumeSession> sessions;
                        if (need)
                        {
                            if (snap == null) snap = AudioSnapshot.Take();
                            sessions = snap.For(c.Player);
                        }
                        else sessions = new IVolumeSession[0];

                        c.Tick(now, Settings.Enabled, st.IsAd, st.Playing, Settings.RampMs, sessions);

                        st.Silenced = c.IsSilenced;
                        st.Ramping = c.State == MuteState.Ramping;
                        if (c.IsRamping) fast = true;
                        statuses.Add(st);
                        LogDetection(st);
                    }
                    if (recoveryDue) lastRecoveryCheck = now;
                    Publish(statuses);
                    return fast;
                }
                finally
                {
                    if (snap != null) snap.Dispose();
                }
            }
        }

        void DetectSpotify(MediaInfo mi, DateTime now, ref AudioSnapshot snap, PlayerStatus st)
        {
            bool smtc = mi != null && mi.Present;
            string win = lastWindow; // null = Spotify n'est pas lancé
            st.Running = smtc || win != null;
            if (!st.Running) { bareTitleSince = DateTime.MinValue; return; }
            st.Playing = smtc && mi.Playing;
            if (smtc) { st.Title = mi.Title; st.Artist = mi.Artist; }

            bool ad = false;
            if (smtc && AdRules.IsSpotifyAdMedia(mi.Title, mi.Artist)) ad = true;
            bool windowSaysAd = win != null && AdRules.IsSpotifyAdWindowLabel(win);
            if (windowSaysAd) ad = true;

            // Fenêtre qui s'appelle juste "Spotify" alors que du son joue = pub (règle connue de Spotify PC).
            if (win != null && AdRules.IsSpotifyBareWindowTitle(win))
            {
                bool audio;
                if (smtc) audio = mi.Playing;
                else
                {
                    if (snap == null) snap = AudioSnapshot.Take();
                    audio = snap.AnyActive(Player.Spotify);
                }
                if (audio)
                {
                    if (bareTitleSince == DateTime.MinValue) bareTitleSince = now;
                    if (now - bareTitleSince >= BareTitleDelay) ad = true;
                }
                else bareTitleSince = DateTime.MinValue;
            }
            else bareTitleSince = DateTime.MinValue;

            if (!smtc)
            {
                // Pas d'infos média (réglage Spotify désactivé) : on se fie au son qui sort de Spotify.
                if (snap == null && (ad || win != null)) snap = AudioSnapshot.Take();
                st.Playing = snap != null && snap.AnyActive(Player.Spotify);
                if (string.IsNullOrEmpty(st.Title) && win != null) st.Title = win;
            }
            // Spotify n'écrit "Advertisement" dans sa fenêtre que pendant qu'une pub joue.
            if (windowSaysAd) st.Playing = true;
            st.IsAd = ad;
        }

        void DetectDeezer(MediaInfo mi, PlayerStatus st)
        {
            if (mi == null || !mi.Present) return;
            st.Running = true;
            st.Playing = mi.Playing;
            st.Title = mi.Title; st.Artist = mi.Artist;
            st.IsAd = AdRules.IsDeezerAdMedia(mi.Title, mi.Artist, mi.Album);
        }

        void LogDetection(PlayerStatus st)
        {
            string sig = st.Running + "|" + st.Playing + "|" + st.IsAd + "|" + st.Title + "|" + st.Artist + (st.Player == Player.Spotify ? "|" + lastWindow : "");
            string prev;
            if (lastDetectLog.TryGetValue(st.Player, out prev) && prev == sig) return;
            lastDetectLog[st.Player] = sig;
            if (!st.Running) { if (prev != null) Log.Write(st.Player + " : fermé"); return; }
            Log.Write(st.Player + " : " + (st.Playing ? "lecture" : "pause") + " | titre=« " + st.Title + " » artiste=« " + st.Artist + " »"
                + (st.Player == Player.Spotify ? " fenêtre=« " + lastWindow + " »" : "")
                + (st.IsAd ? "  => PUB" : ""));
        }

        void Publish(List<PlayerStatus> statuses)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var s in statuses) sb.Append(s.Signature()).Append('#');
            sb.Append(Settings.Enabled);
            string sig = sb.ToString();
            if (sig == lastStatusSig) return;
            lastStatusSig = sig;
            var h = StatusChanged;
            if (h != null) { try { h(statuses); } catch { } }
        }
    }
}
