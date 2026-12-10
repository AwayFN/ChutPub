// ChutPub - auto-test du réglage de volume sur les vraies sessions Spotify / Deezer.
// Lancement : ChutPub-Windows.exe --test-volume  (résultat dans le journal)
using System;
using System.Collections.Generic;
using System.Threading;

namespace ChutPub
{
    static class Diagnostics
    {
        public static int TestVolume()
        {
            Log.Write("--- Test du volume ---");
            int failures = 0;
            foreach (Player p in new[] { Player.Spotify, Player.Deezer })
            {
                var before = new Dictionary<string, float>();
                using (var snap = AudioSnapshot.Take())
                {
                    foreach (var s in snap.For(p)) before[s.Id] = s.GetVolume();
                }
                if (before.Count == 0) { Log.Write(p + " : aucune session audio, test sauté"); continue; }
                Log.Write(p + " : " + before.Count + " session(s), volume(s) avant = " + string.Join(", ", Values(before)));

                var ctl = new PlayerController(p);
                ctl.Log = Log.Write;
                DateTime t0 = DateTime.UtcNow;
                Func<bool, bool> tick = delegate(bool ad)
                {
                    using (var snap = AudioSnapshot.Take()) ctl.Tick(DateTime.UtcNow, true, ad, true, 1500, snap.For(p));
                    return true;
                };
                tick(true);
                bool allZero = true;
                using (var snap = AudioSnapshot.Take()) foreach (var s in snap.For(p)) if (s.GetVolume() != 0f) allZero = false;
                Log.Write(p + " : coupé -> " + (allZero ? "OK (volume 0)" : "ECHEC"));
                if (!allZero) failures++;
                Thread.Sleep(300);
                var deadline = DateTime.UtcNow.AddSeconds(6);
                while (ctl.State != MuteState.Normal && DateTime.UtcNow < deadline) { tick(false); Thread.Sleep(40); }
                bool restored = true;
                using (var snap = AudioSnapshot.Take())
                    foreach (var s in snap.For(p))
                    {
                        float b;
                        if (before.TryGetValue(s.Id, out b) && Math.Abs(s.GetVolume() - b) > 0.001f) restored = false;
                    }
                Log.Write(p + " : remonté en " + (int)(DateTime.UtcNow - t0).TotalMilliseconds + " ms -> " + (restored ? "OK (volume d'origine)" : "ECHEC"));
                if (!restored)
                {
                    failures++;
                    using (var snap = AudioSnapshot.Take()) foreach (var s in snap.For(p)) { float b; if (before.TryGetValue(s.Id, out b)) s.SetVolume(b); }
                }
            }
            return failures;
        }

        static List<string> Values(Dictionary<string, float> d)
        {
            var l = new List<string>();
            foreach (var v in d.Values) l.Add(v.ToString("0.00"));
            return l;
        }
    }
}
