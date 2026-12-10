// Tests automatiques de ChutPub (Windows) : règles de détection + logique de volume.
// Lancés par build.ps1 et par GitHub Actions. Code de sortie 0 = tout va bien.
using System;
using System.Collections.Generic;
using ChutPub;

class FakeSession : IVolumeSession
{
    string id; public float Vol;
    public FakeSession(string id, float v) { this.id = id; Vol = v; }
    public string Id { get { return id; } }
    public float GetVolume() { return Vol; }
    public void SetVolume(float v) { Vol = v; }
}

static class Tests
{
    static int failures = 0, passed = 0;

    static void Check(bool cond, string name)
    {
        if (cond) passed++;
        else { failures++; Console.WriteLine("ECHEC : " + name); }
    }

    static int Main()
    {
        Rules();
        BasicMuteAndRamp();
        UserChangesVolumeDuringAd();
        NewAdDuringRamp();
        ShortGlitchDoesNotUnmute();
        PausedOnAdStaysMuted();
        PausedSongIsNeverMuted();
        AppClosedDuringAd();
        CrashRecovery();
        RecoveryDoesNotOverrideUser();
        DisabledWhileMuted();
        TooLongAdGivesUp();
        OtherAppsUntouched();
        NewSessionDuringMute();
        RestoreNowOnExit();
        Console.WriteLine(passed + " vérifications OK, " + failures + " échec(s)");
        return failures == 0 ? 0 : 1;
    }

    static void Rules()
    {
        Check(AdRules.IsSpotifyAdMedia("Advertisement", ""), "titre Advertisement");
        Check(AdRules.IsSpotifyAdMedia("Publicité", ""), "titre Publicité");
        Check(AdRules.IsSpotifyAdMedia("publicite", ""), "titre publicite sans accent");
        Check(AdRules.IsSpotifyAdMedia("Spotify", ""), "titre Spotify");
        Check(AdRules.IsSpotifyAdMedia("Une marque", "Spotify"), "artiste Spotify");
        Check(AdRules.IsSpotifyAdMedia("Une marque", "Sponsored Message"), "artiste Sponsored Message");
        Check(AdRules.IsSpotifyAdMedia("Publicité · Marque", "x"), "Publicité · Marque");
        Check(AdRules.IsSpotifyAdMedia("Werbung", ""), "allemand");
        Check(AdRules.IsSpotifyAdMedia("広告", ""), "japonais");
        Check(!AdRules.IsSpotifyAdMedia("La Luna", "Mr. Tape"), "vraie chanson");
        Check(!AdRules.IsSpotifyAdMedia("What You Know Bout Love", "Pop Smoke"), "vraie chanson 2");
        Check(!AdRules.IsSpotifyAdMedia("Anunciação", "Alceu Valença"), "chanson qui contient 'anunci'");
        Check(!AdRules.IsSpotifyAdMedia("Pub", "Artiste"), "chanson 'Pub' (pas un mot de pub reconnu)");
        Check(!AdRules.IsSpotifyAdMedia("Spotify Wrapped Song", "Someone"), "titre qui contient Spotify");
        Check(!AdRules.IsSpotifyAdMedia("", ""), "vide");
        Check(!AdRules.IsSpotifyAdMedia(null, null), "null");
        Check(AdRules.IsSpotifyAdWindowLabel("Advertisement"), "fenêtre Advertisement");
        Check(!AdRules.IsSpotifyAdWindowLabel("Spotify Free"), "fenêtre en pause");
        Check(!AdRules.IsSpotifyAdWindowLabel("Pop Smoke - What You Know Bout Love"), "fenêtre chanson");
        Check(AdRules.IsSpotifyBareWindowTitle("Spotify"), "fenêtre Spotify seul");
        Check(!AdRules.IsSpotifyBareWindowTitle("Spotify Premium"), "fenêtre Spotify Premium");
        Check(AdRules.IsDeezerAdMedia("Publicité", "", ""), "Deezer Publicité");
        Check(AdRules.IsDeezerAdMedia("Une marque", "Deezer", ""), "Deezer artiste Deezer");
        Check(!AdRules.IsDeezerAdMedia("Bohemian Rhapsody", "Queen", "A Night at the Opera"), "Deezer chanson");
        Check(!AdRules.IsDeezerAdMedia("Deezer Session", "Artiste", ""), "Deezer titre qui contient Deezer");
    }

    static DateTime T0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    static DateTime At(int ms) { return T0.AddMilliseconds(ms); }

    static PlayerController NewCtl() { return new PlayerController(Player.Spotify); }

    static List<IVolumeSession> L(params IVolumeSession[] s) { return new List<IVolumeSession>(s); }

    static void BasicMuteAndRamp()
    {
        var c = NewCtl(); var s = new FakeSession("spo", 0.8f);
        c.Tick(At(0), true, false, true, 3000, L(s));
        Check(Math.Abs(s.Vol - 0.8f) < 0.001, "musique : volume intact");
        c.Tick(At(200), true, true, true, 3000, L(s));
        Check(s.Vol == 0f, "pub : volume à 0");
        Check(c.State == MuteState.Muted, "état coupé");
        c.Tick(At(10000), true, true, true, 3000, L(s));
        Check(s.Vol == 0f, "pub toujours coupée");
        c.Tick(At(10200), true, false, true, 3000, L(s));
        Check(s.Vol == 0f, "fin de pub : petit délai avant de remonter");
        c.Tick(At(10600), true, false, true, 3000, L(s));
        Check(c.State == MuteState.Ramping, "remontée commencée");
        float last = s.Vol; bool increasing = true;
        for (int t = 10650; t <= 13700; t += 50)
        {
            c.Tick(At(t), true, false, true, 3000, L(s));
            if (s.Vol + 0.0001f < last) increasing = false;
            last = s.Vol;
        }
        Check(increasing, "le volume monte progressivement sans redescendre");
        Check(Math.Abs(s.Vol - 0.8f) < 0.001, "volume revenu exactement à 0.8");
        Check(c.State == MuteState.Normal, "état normal après la remontée");
        Check(c.PendingRestore().Count == 0, "plus rien à restaurer");
    }

    static void UserChangesVolumeDuringAd()
    {
        var c = NewCtl(); var s = new FakeSession("spo", 1f);
        c.Tick(At(0), true, true, true, 3000, L(s));
        Check(s.Vol == 0f, "coupé");
        s.Vol = 0.5f; // l'utilisateur remonte Spotify dans le mélangeur
        c.Tick(At(200), true, true, true, 3000, L(s));
        Check(Math.Abs(s.Vol - 0.5f) < 0.001, "on respecte le volume choisi à la main");
        c.Tick(At(400), true, true, true, 3000, L(s));
        Check(Math.Abs(s.Vol - 0.5f) < 0.001, "on ne recoupe pas cette pub");
        c.Tick(At(30000), true, false, true, 3000, L(s));
        c.Tick(At(40000), true, false, true, 3000, L(s));
        Check(Math.Abs(s.Vol - 0.5f) < 0.001, "après la pub : toujours le choix de l'utilisateur");
        c.Tick(At(200000), true, true, true, 3000, L(s));
        Check(s.Vol == 0f, "la pub suivante est coupée normalement");
    }

    static void NewAdDuringRamp()
    {
        var c = NewCtl(); var s = new FakeSession("spo", 0.9f);
        c.Tick(At(0), true, true, true, 3000, L(s));
        c.Tick(At(1000), true, false, true, 3000, L(s));
        c.Tick(At(1400), true, false, true, 3000, L(s));
        c.Tick(At(2900), true, false, true, 3000, L(s));
        Check(s.Vol > 0f && s.Vol < 0.9f, "en pleine remontée");
        c.Tick(At(3000), true, true, true, 3000, L(s));
        Check(s.Vol == 0f, "deuxième pub : recoupé tout de suite");
        c.Tick(At(5000), true, false, true, 3000, L(s));
        for (int t = 5400; t <= 9000; t += 100) c.Tick(At(t), true, false, true, 3000, L(s));
        Check(Math.Abs(s.Vol - 0.9f) < 0.001, "remonte au volume d'origine (pas au volume intermédiaire)");
    }

    static void ShortGlitchDoesNotUnmute()
    {
        var c = NewCtl(); var s = new FakeSession("spo", 1f);
        c.Tick(At(0), true, true, true, 3000, L(s));
        c.Tick(At(200), true, false, true, 3000, L(s)); // les infos changent une fraction de seconde
        c.Tick(At(400), true, true, true, 3000, L(s));
        Check(s.Vol == 0f && c.State == MuteState.Muted, "un clignotement des infos ne laisse pas passer la pub");
    }

    static void PausedOnAdStaysMuted()
    {
        var c = NewCtl(); var s = new FakeSession("spo", 1f);
        c.Tick(At(0), true, true, true, 3000, L(s));
        c.Tick(At(500), true, true, false, 3000, L(s)); // pause pendant la pub
        c.Tick(At(5000), true, true, false, 3000, L(s));
        Check(s.Vol == 0f, "en pause sur la pub : reste coupé (pas de bout de pub à la reprise)");
        c.Tick(At(6000), true, true, true, 3000, L(s));
        Check(s.Vol == 0f, "reprise de la pub : toujours coupé");
    }

    static void PausedSongIsNeverMuted()
    {
        var c = NewCtl(); var s = new FakeSession("spo", 1f);
        c.Tick(At(0), true, true, false, 3000, L(s)); // "pub" affichée mais rien ne joue (démarrage)
        Check(s.Vol == 1f && c.State == MuteState.Normal, "pas de coupure si rien ne joue");
    }

    static void AppClosedDuringAd()
    {
        var c = NewCtl(); var s = new FakeSession("spo", 0.7f);
        c.Tick(At(0), true, true, true, 3000, L(s));
        Check(s.Vol == 0f, "coupé");
        // Spotify est fermé : plus de session, plus de pub.
        c.Tick(At(1000), true, false, false, 3000, L());
        for (int t = 1400; t <= 6000; t += 200) c.Tick(At(t), true, false, false, 3000, L());
        Check(c.State == MuteState.Normal, "état normal");
        Check(c.Recovery.ContainsKey("spo"), "le volume à remettre est gardé en mémoire");
        // Windows rouvre Spotify avec le volume mémorisé (0).
        var s2 = new FakeSession("spo", 0f);
        c.Tick(At(60000), true, false, true, 3000, L(s2));
        Check(Math.Abs(s2.Vol - 0.7f) < 0.001, "à la réouverture, Spotify retrouve son volume");
        Check(c.Recovery.Count == 0, "plus rien en attente");
    }

    static void CrashRecovery()
    {
        // ChutPub a été fermé brutalement pendant une pub : au redémarrage on relit le fichier.
        var c = NewCtl(); c.Recovery["spo"] = 0.6f;
        var s = new FakeSession("spo", 0f);
        c.Tick(At(0), true, false, true, 3000, L(s));
        Check(Math.Abs(s.Vol - 0.6f) < 0.001, "volume réparé au démarrage");

        // Même cas, mais une pub passe justement au redémarrage.
        var c2 = NewCtl(); c2.Recovery["spo"] = 0.6f;
        var s2 = new FakeSession("spo", 0f);
        c2.Tick(At(0), true, true, true, 3000, L(s2));
        Check(s2.Vol == 0f, "pub au démarrage : coupé");
        c2.Tick(At(1000), true, false, true, 3000, L(s2));
        for (int t = 1400; t <= 6000; t += 100) c2.Tick(At(t), true, false, true, 3000, L(s2));
        Check(Math.Abs(s2.Vol - 0.6f) < 0.001, "puis remonte au bon volume (0.6, pas 0)");
    }

    static void RecoveryDoesNotOverrideUser()
    {
        var c = NewCtl(); c.Recovery["spo"] = 0.6f;
        var s = new FakeSession("spo", 0.3f); // l'utilisateur a déjà remis un volume
        c.Tick(At(0), true, false, true, 3000, L(s));
        Check(Math.Abs(s.Vol - 0.3f) < 0.001, "on ne remplace pas un volume réglé à la main");
        Check(c.Recovery.Count == 0, "et on oublie l'ancien");
    }

    static void DisabledWhileMuted()
    {
        var c = NewCtl(); var s = new FakeSession("spo", 1f);
        c.Tick(At(0), true, true, true, 3000, L(s));
        c.Tick(At(200), false, true, true, 3000, L(s)); // l'utilisateur désactive ChutPub
        for (int t = 600; t <= 4000; t += 100) c.Tick(At(t), false, true, true, 3000, L(s));
        Check(Math.Abs(s.Vol - 1f) < 0.001, "désactivé : le son revient");
    }

    static void TooLongAdGivesUp()
    {
        var c = NewCtl(); var s = new FakeSession("spo", 1f);
        c.Tick(At(0), true, true, true, 3000, L(s));
        int t = 0;
        for (t = 1000; t <= 6 * 60 * 1000; t += 1000) c.Tick(At(t), true, true, true, 3000, L(s));
        for (int k = 0; k < 40; k++) { t += 100; c.Tick(At(t), true, true, true, 3000, L(s)); }
        Check(Math.Abs(s.Vol - 1f) < 0.001, "plus de 5 min de 'pub' : sécurité, le son revient");
    }

    static void OtherAppsUntouched()
    {
        // Le contrôleur ne reçoit que les sessions de son appli : on vérifie qu'il ne touche à rien d'autre.
        var c = NewCtl(); var spo = new FakeSession("spo", 1f); var discord = new FakeSession("discord", 1f);
        c.Tick(At(0), true, true, true, 3000, L(spo));
        Check(spo.Vol == 0f && discord.Vol == 1f, "seul Spotify est coupé, Discord reste audible");
    }

    static void NewSessionDuringMute()
    {
        var c = NewCtl(); var s = new FakeSession("spo-casque", 0.8f);
        c.Tick(At(0), true, true, true, 3000, L(s));
        // L'utilisateur branche des enceintes : Spotify ouvre une 2e session (Windows lui met le volume mémorisé, 0).
        var s2 = new FakeSession("spo-enceintes", 0f);
        c.Tick(At(500), true, true, true, 3000, L(s, s2));
        Check(s.Vol == 0f && s2.Vol == 0f, "les deux sorties sont coupées");
        c.Tick(At(1000), true, false, true, 3000, L(s, s2));
        for (int t = 1400; t <= 5000; t += 100) c.Tick(At(t), true, false, true, 3000, L(s, s2));
        Check(Math.Abs(s.Vol - 0.8f) < 0.001 && Math.Abs(s2.Vol - 0.8f) < 0.001, "les deux reviennent au bon volume");
    }

    static void RestoreNowOnExit()
    {
        var c = NewCtl(); var s = new FakeSession("spo", 0.9f);
        c.Tick(At(0), true, true, true, 3000, L(s));
        c.RestoreNow(L(s));
        Check(Math.Abs(s.Vol - 0.9f) < 0.001, "en quittant ChutPub pendant une pub, le son revient tout de suite");
        Check(c.PendingRestore().Count == 0, "rien en attente");
    }
}
