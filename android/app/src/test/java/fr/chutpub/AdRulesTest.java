package fr.chutpub;

import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertTrue;

import org.junit.Test;

public class AdRulesTest {
    private static final String S = AdRules.SPOTIFY, D = AdRules.DEEZER;

    @Test public void spotifyAdSignals() {
        assertTrue(AdRules.isAd(S, 1, null, "Marque", "Artiste", "", null));            // drapeau standard
        assertTrue(AdRules.isAd(S, 0, "spotify:ad:000123", "Marque", "x", "", null));    // identifiant pub
        assertTrue(AdRules.isAd(S, 0, null, "Advertisement", "", "", null));
        assertTrue(AdRules.isAd(S, 0, null, "Publicité", "", "", null));
        assertTrue(AdRules.isAd(S, 0, null, "PUBLICITE", "", "", null));
        assertTrue(AdRules.isAd(S, 0, null, "Marque", "Spotify", "", null));
        assertTrue(AdRules.isAd(S, 0, null, "Publicité · Marque", "x", "", null));
        assertTrue(AdRules.isAd(S, 0, null, "Marque", "x", "", new String[]{"Advertisement", "", ""}));
        assertTrue(AdRules.isAd(S, 0, null, "Marque", "x", "", new String[]{"Marque", "Spotify", ""}));
        assertTrue(AdRules.isAd(AdRules.SPOTIFY_LITE, 0, null, "Werbung", "", "", null));
    }

    @Test public void realSongsAreNotAds() {
        assertFalse(AdRules.isAd(S, 0, "spotify:track:4uLU6hMCjMI75M1A2tKUQC", "La Luna", "Mr. Tape", "Arkade", null));
        assertFalse(AdRules.isAd(S, 0, null, "Anunciação", "Alceu Valença", "", null));
        assertFalse(AdRules.isAd(S, 0, null, "Spotify Wrapped Song", "Someone", "", null));
        assertFalse(AdRules.isAd(S, 0, null, "Pub", "Artiste", "", null));
        assertFalse(AdRules.isAd(S, 0, null, "", "", "", null));
        assertFalse(AdRules.isAd(S, 0, null, null, null, null, null));
        assertFalse(AdRules.isAd(S, 0, null, "Song", "Artist", "", new String[]{"Song", "Artist", "Spotify"}));
    }

    @Test public void deezer() {
        assertTrue(AdRules.isAd(D, 0, null, "Publicité", "", "", null));
        assertTrue(AdRules.isAd(D, 0, null, "Marque", "Deezer", "", null));
        assertTrue(AdRules.isAd(D, 1, null, "Marque", "x", "", null));
        assertFalse(AdRules.isAd(D, 0, null, "Bohemian Rhapsody", "Queen", "A Night at the Opera", null));
        assertFalse(AdRules.isAd(D, 0, null, "Song", "Spotify", "", null)); // règle Spotify pas appliquée à Deezer
    }

    @Test public void targets() {
        assertTrue(AdRules.isTarget("com.spotify.music"));
        assertTrue(AdRules.isTarget("deezer.android.app"));
        assertFalse(AdRules.isTarget("com.whatsapp"));
        assertFalse(AdRules.isTarget(null));
    }

    @Test public void placeholders() {
        assertTrue(AdRules.isPlaceholder("—"));
        assertTrue(AdRules.isPlaceholder(" - "));
        assertTrue(AdRules.isPlaceholder(""));
        assertTrue(AdRules.isPlaceholder(null));
        assertFalse(AdRules.isPlaceholder("La Luna"));
        assertFalse(AdRules.isPlaceholder("-M-"));
    }

    @Test public void likelyAds() {
        // Ni titre ni artiste (« — ») : comme sur Spotify PC pendant une pub.
        assertTrue(AdRules.isLikelyAd(S, "—", "", 0, null));
        assertTrue(AdRules.isLikelyAd(S, "", "", 0, new String[]{"", "", ""}));
        assertTrue(AdRules.isLikelyAd(S, "—", "", 0, new String[]{"Une marque", "", ""}));   // la notification ne montre pas d'artiste
        assertTrue(AdRules.isLikelyAd(D, "", "", 0, null));
        // Spotify : pas d'artiste + durée de pub.
        assertTrue(AdRules.isLikelyAd(S, "Une marque", "", 30_000, null));
        // Pas des pubs :
        assertFalse(AdRules.isLikelyAd(S, "La Luna", "Mr. Tape", 30_000, null));
        assertFalse(AdRules.isLikelyAd(S, "Une marque", "", 200_000, null));        // trop long pour une pub
        assertFalse(AdRules.isLikelyAd(S, "Une marque", "", 0, null));              // durée inconnue
        assertFalse(AdRules.isLikelyAd(S, "", "", 0, new String[]{"La Luna", "Mr. Tape", ""})); // la notification montre une chanson
        assertFalse(AdRules.isLikelyAd(D, "Intro", "", 30_000, null));              // règle de durée : Spotify seulement
        assertFalse(AdRules.isLikelyAd("com.whatsapp", "", "", 0, null));
    }
}
