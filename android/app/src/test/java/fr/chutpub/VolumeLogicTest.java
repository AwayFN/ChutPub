package fr.chutpub;

import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertTrue;

import org.junit.Test;

public class VolumeLogicTest {

    /** Faux flux média qui imite Android (niveau par sortie + coupure globale). */
    static class FakeStream implements VolumeLogic.MusicStream {
        java.util.Map<String, Integer> levels = new java.util.HashMap<>();
        String route = "speaker";
        boolean muted;
        boolean muteWorks = true;
        int maxLevelSeen = 0;

        FakeStream(int level) { levels.put("speaker", level); levels.put("headphones", 5); }
        int level() { return levels.get(route); }
        @Override public int getVolume() { return muted ? 0 : level(); }
        @Override public boolean isMuted() { return muted; }
        @Override public void mute() { if (muteWorks) muted = true; }
        @Override public void unmute() { muted = false; }
        @Override public void setVolume(int i) { levels.put(route, i); muted = (i == 0); }
        @Override public String route() { return route; }
        int audible() { return muted ? 0 : level(); }
    }

    static class FakeStore implements VolumeLogic.Store {
        boolean active; int saved; String route; boolean touched;
        @Override public void save(boolean a, int s, String r, boolean t) { active = a; saved = s; route = r; touched = t; }
    }

    FakeStream s = new FakeStream(10);
    FakeStore store = new FakeStore();
    VolumeLogic v = new VolumeLogic(s, store, null);
    long now = 0;

    void run(long ms, boolean enabled, boolean ad, boolean playing, boolean foreign) {
        long end = now + ms;
        while (now < end) {
            now += 50;
            v.tick(now, enabled, ad, playing, foreign, 3000);
        }
    }

    @Test public void muteThenProgressiveRamp() {
        run(500, true, false, true, false);
        assertEquals(10, s.audible());
        run(200, true, true, true, false);
        assertEquals("pub : son coupé", 0, s.audible());
        assertEquals("le niveau mémorisé n'est pas modifié", 10, s.level());
        assertTrue(store.active);
        run(20000, true, true, true, false);
        assertEquals(0, s.audible());
        // fin de pub : on vérifie que le son monte progressivement, sans jamais dépasser 10
        int last = 0; boolean sawMiddle = false;
        for (int i = 0; i < 100; i++) {
            run(50, true, false, true, false);
            assertTrue("jamais plus fort qu'avant", s.audible() <= 10);
            assertTrue("ne redescend pas", s.audible() >= last);
            if (s.audible() > 0 && s.audible() < 10) sawMiddle = true;
            last = s.audible();
        }
        assertTrue("passe par des niveaux intermédiaires", sawMiddle);
        assertEquals(10, s.audible());
        assertEquals(VolumeLogic.State.NORMAL, v.state());
        assertFalse(store.active);
    }

    @Test public void voiceMessageDuringAdRestoresInstantly() {
        run(200, true, true, true, false);
        assertEquals(0, s.audible());
        run(100, true, true, true, true); // un autre son démarre
        assertEquals("son rendu tout de suite, au bon niveau", 10, s.audible());
        run(3000, true, true, true, true);
        assertEquals(10, s.audible());
        run(200, true, true, true, false); // le vocal est fini, la pub continue
        assertEquals(0, s.audible());
    }

    @Test public void pausingRestores() {
        run(200, true, true, true, false);
        run(1000, true, true, false, false);
        assertEquals(10, s.audible());
    }

    @Test public void shortGlitchDoesNotLeakAd() {
        run(200, true, true, true, false);
        run(100, true, false, true, false);
        run(100, true, true, true, false);
        assertEquals(0, s.audible());
    }

    @Test public void userVolumeKeyWins() {
        run(200, true, true, true, false);
        run(2000, true, true, true, false);
        s.unmute(); s.setVolume(4); // touche volume
        run(1000, true, true, true, false);
        assertEquals(4, s.audible());
        run(10000, true, true, true, false);
        assertEquals("on ne recoupe pas cette pub", 4, s.audible());
        run(5000, true, false, true, false);
        assertEquals(4, s.audible());
        run(500, true, true, true, false);
        assertEquals("pub suivante coupée", 0, s.audible());
    }

    @Test public void headphonesPluggedDuringAd() {
        run(200, true, true, true, false);
        s.route = "headphones";
        run(2000, true, true, true, false);
        assertEquals("toujours coupé sur le casque", 0, s.audible());
        run(1000, true, false, true, false);
        run(4000, true, false, true, false);
        assertEquals("le casque garde SON niveau", 5, s.audible());
        s.route = "speaker";
        assertEquals("le haut-parleur garde le sien", 10, s.audible());
    }

    @Test public void newAdDuringRampGoesBackToOriginalLevel() {
        run(200, true, true, true, false);
        run(400, true, false, true, false);
        run(1500, true, false, true, false);
        assertTrue(s.audible() > 0 && s.audible() < 10);
        run(100, true, true, true, false);
        assertEquals(0, s.audible());
        run(500, true, false, true, false);
        run(4000, true, false, true, false);
        assertEquals(10, s.audible());
    }

    @Test public void fallbackWhenMuteIsIgnored() {
        s.muteWorks = false;
        run(200, true, true, true, false);
        assertEquals(0, s.audible());
        run(500, true, false, true, false);
        run(4000, true, false, true, false);
        assertEquals(10, s.audible());
    }

    @Test public void alreadySilentIsLeftAlone() {
        s.setVolume(0);
        run(1000, true, true, true, false);
        run(4000, true, false, true, false);
        assertEquals(0, s.level());
        assertFalse(store.active);
    }

    @Test public void disablingRestores() {
        run(200, true, true, true, false);
        run(100, false, true, true, false);
        assertEquals(10, s.audible());
    }

    @Test public void crashRecovery() {
        run(200, true, true, true, false);
        assertTrue(store.active);
        // ChutPub est tué ici. Au redémarrage :
        FakeStore st2 = store;
        boolean repaired = VolumeLogic.recover(s, st2, st2.active, st2.saved, st2.route, st2.touched);
        assertTrue(repaired);
        assertEquals(10, s.audible());
        assertFalse(st2.active);
    }

    @Test public void crashDuringRampRecoversLevel() {
        run(200, true, true, true, false);
        run(400, true, false, true, false);
        run(1000, true, false, true, false);
        assertTrue(s.level() < 10);
        VolumeLogic.recover(s, store, store.active, store.saved, store.route, store.touched);
        assertEquals(10, s.audible());
    }

    @Test public void tooLongAdGivesUp() {
        run(200, true, true, true, false);
        run(6 * 60 * 1000, true, true, true, false);
        assertEquals(10, s.audible());
    }
}
