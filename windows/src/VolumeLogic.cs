// ChutPub - logique "couper pendant la pub, puis remonter doucement".
// Ne touche QUE le volume de l'appli de musique (Spotify ou Deezer) dans le mélangeur Windows :
// les autres sons du PC (vocal Discord/WhatsApp, YouTube, jeux, notifications) ne sont jamais coupés.
// Aucune dépendance Windows ici : la logique est testée avec de faux volumes (windows/tests).
using System;
using System.Collections.Generic;

namespace ChutPub
{
    /// <summary>Un volume d'appli dans le mélangeur Windows (une "session audio").</summary>
    public interface IVolumeSession
    {
        string Id { get; }
        float GetVolume();
        void SetVolume(float v);
    }

    public enum MuteState { Normal, Muted, WaitingToRamp, Ramping }

    public class PlayerController
    {
        public readonly Player Player;
        public MuteState State = MuteState.Normal;

        /// <summary>Volumes à remettre pour les sessions qu'on a baissées pendant ce cycle.</summary>
        readonly Dictionary<string, float> saved = new Dictionary<string, float>();
        /// <summary>Dernier volume qu'on a nous-mêmes réglé (pour repérer si l'utilisateur y touche).</summary>
        readonly Dictionary<string, float> lastSet = new Dictionary<string, float>();
        /// <summary>Volumes à remettre plus tard (appli fermée pendant une pub, ou ChutPub fermé brutalement).</summary>
        public readonly Dictionary<string, float> Recovery = new Dictionary<string, float>();

        DateTime muteStart, waitStart, rampStart;
        bool userOverride;   // l'utilisateur a touché au volume pendant la pub : on le laisse faire
        bool gaveUp;         // pub "trop longue" : sécurité, on rend le son

        public const float Tolerance = 0.02f;
        public static TimeSpan UnmuteDelay = TimeSpan.FromMilliseconds(350);
        public static TimeSpan MaxAdMute = TimeSpan.FromMinutes(5);

        public Action<string> Log;
        public Action Persist;

        public PlayerController(Player p) { Player = p; }

        public bool NeedsSessions { get { return State != MuteState.Normal || Recovery.Count > 0; } }
        public bool IsRamping { get { return State == MuteState.Ramping || State == MuteState.WaitingToRamp; } }
        public bool IsSilenced { get { return State == MuteState.Muted || State == MuteState.WaitingToRamp; } }

        /// <summary>Tout ce qu'il faut remettre si ChutPub s'arrêtait maintenant.</summary>
        public Dictionary<string, float> PendingRestore()
        {
            var all = new Dictionary<string, float>(Recovery);
            foreach (var kv in saved) all[kv.Key] = kv.Value;
            return all;
        }

        /// <param name="isAd">L'appli joue (ou affiche) une pub en ce moment.</param>
        /// <param name="playing">L'appli est en lecture.</param>
        /// <param name="sessions">Les volumes de cette appli (peut être vide si l'appli n'a pas encore de son).</param>
        public void Tick(DateTime now, bool enabled, bool isAd, bool playing, int rampMs, IList<IVolumeSession> sessions)
        {
            if (sessions == null) sessions = new IVolumeSession[0];
            if (!isAd) { userOverride = false; gaveUp = false; }

            bool wantMute = enabled && isAd && !userOverride && !gaveUp
                            && (playing || State == MuteState.Muted || State == MuteState.WaitingToRamp);

            switch (State)
            {
                case MuteState.Normal:
                    ApplyRecovery(sessions);
                    if (wantMute)
                    {
                        State = MuteState.Muted;
                        muteStart = now;
                        Say("Pub détectée : son de " + Player + " coupé");
                        HoldMute(sessions);
                    }
                    break;

                case MuteState.Muted:
                    if (!wantMute)
                    {
                        State = MuteState.WaitingToRamp;
                        waitStart = now;
                        HoldMute(sessions);
                    }
                    else if (now - muteStart > MaxAdMute)
                    {
                        gaveUp = true;
                        Say("Sécurité : pub anormalement longue, le son est rendu");
                        StartRamp(now);
                        RampStep(now, rampMs, sessions);
                    }
                    else HoldMute(sessions);
                    break;

                case MuteState.WaitingToRamp:
                    if (wantMute) { State = MuteState.Muted; HoldMute(sessions); }
                    else if (now - waitStart >= UnmuteDelay)
                    {
                        StartRamp(now);
                        RampStep(now, rampMs, sessions);
                    }
                    else HoldMute(sessions);
                    break;

                case MuteState.Ramping:
                    if (wantMute)
                    {
                        State = MuteState.Muted;
                        muteStart = now;
                        Say("Nouvelle pub : son de " + Player + " recoupé");
                        HoldMute(sessions);
                    }
                    else RampStep(now, rampMs, sessions);
                    break;
            }
        }

        /// <summary>Remet tout de suite le son (fermeture de ChutPub, arrêt de Windows...).</summary>
        public void RestoreNow(IList<IVolumeSession> sessions)
        {
            if (sessions == null) sessions = new IVolumeSession[0];
            if (saved.Count == 0 && Recovery.Count == 0) { State = MuteState.Normal; return; }
            var seen = new HashSet<string>();
            foreach (var s in sessions)
            {
                float target;
                try
                {
                    if (saved.TryGetValue(s.Id, out target)) { s.SetVolume(target); seen.Add(s.Id); }
                    else if (Recovery.TryGetValue(s.Id, out target))
                    {
                        if (s.GetVolume() < 0.01f) s.SetVolume(target);
                        seen.Add(s.Id);
                    }
                }
                catch { }
            }
            foreach (var kv in saved) if (!seen.Contains(kv.Key)) Recovery[kv.Key] = kv.Value;
            foreach (string id in seen) Recovery.Remove(id);
            saved.Clear(); lastSet.Clear();
            State = MuteState.Normal;
            DoPersist();
        }

        // ---------------------------------------------------------------------------------

        void HoldMute(IList<IVolumeSession> sessions)
        {
            bool changed = false;
            foreach (var s in sessions)
            {
                float cur;
                try { cur = s.GetVolume(); } catch { continue; }
                if (!saved.ContainsKey(s.Id))
                {
                    saved[s.Id] = InitialTarget(s.Id, cur);
                    changed = true;
                }
                else
                {
                    float ls;
                    if (lastSet.TryGetValue(s.Id, out ls) && Math.Abs(cur - ls) > Tolerance)
                    {
                        UserTookOver(s.Id, sessions);
                        return;
                    }
                }
                if (cur != 0f || !lastSet.ContainsKey(s.Id))
                {
                    try { s.SetVolume(0f); } catch { continue; }
                }
                lastSet[s.Id] = 0f;
            }
            if (changed) DoPersist();
        }

        void StartRamp(DateTime now)
        {
            State = MuteState.Ramping;
            rampStart = now;
        }

        void RampStep(DateTime now, int rampMs, IList<IVolumeSession> sessions)
        {
            double p = rampMs <= 0 ? 1.0 : (now - rampStart).TotalMilliseconds / rampMs;
            if (p < 0) p = 0;
            if (p > 1) p = 1;
            // Courbe douce : l'oreille perçoit une montée régulière.
            double f = p * p;

            var seen = new HashSet<string>();
            foreach (var s in sessions)
            {
                float cur;
                try { cur = s.GetVolume(); } catch { continue; }
                float target;
                if (!saved.TryGetValue(s.Id, out target))
                {
                    float rec;
                    if (Recovery.TryGetValue(s.Id, out rec)) { target = rec; Recovery.Remove(s.Id); }
                    else if (cur < 0.01f && saved.Count > 0) target = MaxSaved();
                    else continue; // session qui n'est pas à nous : on n'y touche pas
                    saved[s.Id] = target;
                    lastSet[s.Id] = cur;
                }
                float ls;
                if (lastSet.TryGetValue(s.Id, out ls) && Math.Abs(cur - ls) > Tolerance)
                {
                    UserTookOver(s.Id, sessions);
                    return;
                }
                float v = p >= 1 ? target : (float)(target * f);
                try { s.SetVolume(v); } catch { continue; }
                lastSet[s.Id] = v;
                seen.Add(s.Id);
            }

            if (p >= 1)
            {
                foreach (var kv in saved) if (!seen.Contains(kv.Key)) Recovery[kv.Key] = kv.Value;
                saved.Clear(); lastSet.Clear();
                State = MuteState.Normal;
                Say("Fin de la pub : son de " + Player + " revenu à son niveau d'avant");
                DoPersist();
            }
        }

        /// <summary>L'utilisateur a changé le volume pendant la pub : il a la priorité.</summary>
        void UserTookOver(string changedId, IList<IVolumeSession> sessions)
        {
            Say("Volume changé à la main : ChutPub laisse faire jusqu'à la fin de cette pub");
            userOverride = true;
            var seen = new HashSet<string>();
            foreach (var s in sessions)
            {
                seen.Add(s.Id);
                float target;
                if (s.Id != changedId && saved.TryGetValue(s.Id, out target))
                {
                    try { s.SetVolume(target); } catch { }
                }
            }
            foreach (var kv in saved) if (!seen.Contains(kv.Key)) Recovery[kv.Key] = kv.Value;
            saved.Clear(); lastSet.Clear();
            State = MuteState.Normal;
            DoPersist();
        }

        void ApplyRecovery(IList<IVolumeSession> sessions)
        {
            if (Recovery.Count == 0) return;
            bool changed = false;
            foreach (var s in sessions)
            {
                float rec;
                if (!Recovery.TryGetValue(s.Id, out rec)) continue;
                try
                {
                    float cur = s.GetVolume();
                    if (cur < 0.01f && rec > 0.01f)
                    {
                        s.SetVolume(rec);
                        Say("Volume de " + Player + " remis comme avant (coupure précédente non terminée)");
                    }
                }
                catch { continue; }
                Recovery.Remove(s.Id);
                changed = true;
            }
            if (changed) DoPersist();
        }

        float InitialTarget(string id, float cur)
        {
            float rec;
            if (Recovery.TryGetValue(id, out rec)) { Recovery.Remove(id); return rec; }
            // Windows mémorise le volume de chaque appli : une nouvelle session à 0 pendant une coupure
            // vient sûrement de nous, on lui redonnera le même niveau que les autres.
            if (cur < 0.01f && saved.Count > 0) return MaxSaved();
            return cur;
        }

        float MaxSaved()
        {
            float m = 0f;
            foreach (var v in saved.Values) if (v > m) m = v;
            return m;
        }

        void Say(string msg) { if (Log != null) Log(msg); }
        void DoPersist() { if (Persist != null) Persist(); }
    }
}
