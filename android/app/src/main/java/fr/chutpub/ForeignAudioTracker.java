package fr.chutpub;

import java.util.Collection;
import java.util.HashMap;
import java.util.HashSet;
import java.util.Iterator;
import java.util.LinkedHashSet;
import java.util.Map;
import java.util.Set;

/**
 * Repère si une AUTRE appli fait du son (vocal WhatsApp, GPS, vidéo, jeu...) pendant une pub.
 *
 * Android liste les "lecteurs audio" actifs sans dire à quelle appli ils appartiennent.
 * Astuce : un lecteur qui démarre juste au moment où Spotify/Deezer change de morceau ou se met
 * à jouer est attribué à Spotify/Deezer. Tout autre lecteur qui démarre = un autre son
 * -> on rend le son tout de suite (en cas de doute, on préfère laisser entendre la pub).
 * Aucune dépendance Android : testé par ForeignAudioTrackerTest.
 */
public final class ForeignAudioTracker {
    /** Fenêtre de temps autour d'un événement Spotify/Deezer pour lui attribuer un lecteur. */
    public static final long ATTRIBUTION_WINDOW_MS = 2500;
    /** Petit délai avant de déclarer "autre son" (laisse arriver l'événement Spotify/Deezer). */
    public static final long GRACE_MS = 300;
    private static final int MAX_REMEMBERED = 200;

    private final Map<String, Long> active = new HashMap<>();
    private final Set<String> targetPlayers = new LinkedHashSet<>();
    private long lastTargetEvent = Long.MIN_VALUE / 2;

    /** Liste à jour des lecteurs actifs (identifiants). */
    public void onActivePlayers(Collection<String> keys, long now) {
        Set<String> current = new HashSet<>(keys);
        active.keySet().retainAll(current);
        for (String k : current) {
            if (!active.containsKey(k)) {
                active.put(k, now);
                if (now - lastTargetEvent <= ATTRIBUTION_WINDOW_MS) remember(k);
            }
        }
    }

    /** Spotify/Deezer vient de changer de morceau ou de se mettre à jouer. */
    public void onTargetEvent(long now) {
        lastTargetEvent = now;
        for (Map.Entry<String, Long> e : active.entrySet()) {
            if (now - e.getValue() <= ATTRIBUTION_WINDOW_MS) remember(e.getKey());
        }
    }

    /** Au démarrage, si Spotify/Deezer joue déjà, les lecteurs en cours sont les siens. */
    public void markAllActiveAsTarget() {
        for (String k : active.keySet()) remember(k);
    }

    public boolean foreignActive(long now) {
        for (Map.Entry<String, Long> e : active.entrySet()) {
            if (!targetPlayers.contains(e.getKey()) && now - e.getValue() >= GRACE_MS) return true;
        }
        return false;
    }

    /**
     * Comme foreignActive, mais ne compte que les lecteurs apparus depuis "since" (le début de la pub).
     * Un lecteur déjà actif avant la pub jouait en même temps que la musique : c'est le plus souvent un
     * lecteur silencieux d'une autre appli, qui empêcherait sinon toute coupure.
     */
    public boolean foreignActiveSince(long since, long now) {
        for (Map.Entry<String, Long> e : active.entrySet()) {
            if (targetPlayers.contains(e.getKey()) || e.getValue() < since) continue;
            if (now - e.getValue() >= GRACE_MS) return true;
        }
        return false;
    }

    /** Un lecteur inconnu attend la fin du petit délai : il faudra revérifier dans X ms (-1 sinon). */
    public long msUntilDecision(long now) {
        long best = -1;
        for (Map.Entry<String, Long> e : active.entrySet()) {
            if (targetPlayers.contains(e.getKey())) continue;
            long left = GRACE_MS - (now - e.getValue());
            if (left > 0 && (best < 0 || left < best)) best = left;
        }
        return best;
    }

    public int activeCount() {
        return active.size();
    }

    private void remember(String k) {
        targetPlayers.add(k);
        if (targetPlayers.size() > MAX_REMEMBERED) {
            Iterator<String> it = targetPlayers.iterator();
            while (targetPlayers.size() > MAX_REMEMBERED / 2 && it.hasNext()) {
                String old = it.next();
                if (!active.containsKey(old)) it.remove();
            }
        }
    }
}
