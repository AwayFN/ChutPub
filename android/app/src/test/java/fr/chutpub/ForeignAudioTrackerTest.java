package fr.chutpub;

import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertTrue;

import java.util.Arrays;
import java.util.Collections;

import org.junit.Test;

public class ForeignAudioTrackerTest {

    @Test public void spotifyPlayerIsNotForeign() {
        ForeignAudioTracker t = new ForeignAudioTracker();
        t.onTargetEvent(1000);                                  // Spotify change de morceau
        t.onActivePlayers(Collections.singletonList("10"), 1200); // son lecteur démarre
        assertFalse(t.foreignActive(5000));
    }

    @Test public void playerStartingJustBeforeSpotifyEventIsSpotify() {
        ForeignAudioTracker t = new ForeignAudioTracker();
        t.onActivePlayers(Collections.singletonList("10"), 1000);
        t.onTargetEvent(1200);
        assertFalse(t.foreignActive(5000));
    }

    @Test public void voiceMessageIsForeign() {
        ForeignAudioTracker t = new ForeignAudioTracker();
        t.onTargetEvent(1000);
        t.onActivePlayers(Collections.singletonList("10"), 1100);          // la pub joue
        t.onActivePlayers(Arrays.asList("10", "11"), 20000);                // vocal WhatsApp / GPS
        assertFalse(t.foreignActive(20100));                               // petit délai de confirmation
        assertTrue(t.foreignActive(20400));
        t.onActivePlayers(Collections.singletonList("10"), 25000);          // le vocal est fini
        assertFalse(t.foreignActive(25100));
    }

    @Test public void resumingSpotifyPlayerStaysSpotify() {
        ForeignAudioTracker t = new ForeignAudioTracker();
        t.onTargetEvent(1000);
        t.onActivePlayers(Collections.singletonList("10"), 1100);
        t.onActivePlayers(Collections.<String>emptyList(), 30000);          // pause
        t.onActivePlayers(Collections.singletonList("10"), 90000);          // reprise, même lecteur
        assertFalse(t.foreignActive(95000));
    }

    @Test public void startupMarksCurrentPlayers() {
        ForeignAudioTracker t = new ForeignAudioTracker();
        t.onActivePlayers(Collections.singletonList("7"), 100000);
        t.markAllActiveAsTarget();
        assertFalse(t.foreignActive(200000));
    }
}
