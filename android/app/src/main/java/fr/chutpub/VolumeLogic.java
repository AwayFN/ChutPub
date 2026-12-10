package fr.chutpub;

/**
 * Coupe le son "média" pendant une pub, puis le fait remonter doucement jusqu'au niveau d'avant.
 *
 * Android ne permet pas à une appli de baisser le son d'une AUTRE appli : on coupe donc le flux
 * "média" du téléphone, mais uniquement pendant qu'une pub joue, et on le rend immédiatement dès
 * qu'un autre son démarre (vocal, GPS, vidéo, appel), si l'appli est mise en pause, ou si
 * l'utilisateur touche au volume. Les sonneries, alarmes, notifications et appels utilisent
 * d'autres flux : ils ne sont jamais coupés.
 *
 * La coupure utilise ADJUST_MUTE, qui ne modifie pas le niveau mémorisé de chaque sortie
 * (haut-parleur, casque, Bluetooth) : brancher un casque pendant une pub ne dérègle rien.
 * Aucune dépendance Android : testé par VolumeLogicTest.
 */
public final class VolumeLogic {

    public interface MusicStream {
        int getVolume();          // niveau de la sortie actuelle (0 si coupé)
        boolean isMuted();
        void mute();
        void unmute();
        void setVolume(int index);
        String route();           // "signature" des sorties audio branchées
    }

    public interface Store {
        void save(boolean active, int savedIndex, String route, boolean indexTouched);
    }

    public interface Logger {
        void log(String msg);
    }

    public enum State { NORMAL, MUTED, WAITING, RAMPING }

    public static final long UNMUTE_DELAY_MS = 350;
    public static final long PAUSE_DELAY_MS = 400;
    public static final long SELF_CHANGE_GRACE_MS = 1000;
    public static final long MISMATCH_CONFIRM_MS = 150;
    public static final long MAX_AD_MS = 5 * 60 * 1000L;

    private final MusicStream stream;
    private final Store store;
    private final Logger logger;

    private State state = State.NORMAL;
    private int savedIndex;
    private String routeAtMute = "";
    private boolean fallbackMode;   // ce téléphone refuse ADJUST_MUTE : plan B, volume à 0
    private boolean indexTouched;   // on a modifié le niveau (remontée ou plan B)
    private int lastSetIndex = -1;
    private long muteStart, waitStart, rampStart;
    private long lastActionAt = Long.MIN_VALUE / 2;
    private long mismatchSince = -1;
    private boolean userOverride, gaveUp;

    public VolumeLogic(MusicStream stream, Store store, Logger logger) {
        this.stream = stream;
        this.store = store;
        this.logger = logger;
    }

    public State state() { return state; }
    public boolean isSilenced() { return state == State.MUTED || state == State.WAITING; }
    public boolean isRamping() { return state == State.RAMPING; }

    /**
     * @param isAd    Spotify/Deezer affiche une pub
     * @param playing Spotify/Deezer est en lecture
     * @param foreign une autre appli fait du son (ou un appel est en cours)
     */
    public void tick(long now, boolean enabled, boolean isAd, boolean playing, boolean foreign, int rampMs) {
        if (!isAd) { userOverride = false; gaveUp = false; }
        boolean wantMute = enabled && isAd && playing && !foreign && !userOverride && !gaveUp;

        switch (state) {
            case NORMAL:
                if (wantMute) enterMute(now);
                break;

            case MUTED:
            case WAITING:
                if (userUnmuted(now)) {
                    userOverride = true;
                    log("Volume touché pendant la pub : ChutPub laisse le son jusqu'à la fin de cette pub");
                    finish();
                    break;
                }
                if (wantMute) {
                    state = State.MUTED;
                    if (now - muteStart > MAX_AD_MS) {
                        gaveUp = true;
                        log("Sécurité : « pub » de plus de 5 min, le son est rendu");
                        restoreNow();
                    }
                    break;
                }
                if (foreign) { log("Un autre son démarre (vocal, GPS, vidéo, appel...) : son rendu tout de suite"); restoreNow(); break; }
                if (!enabled) { log("ChutPub désactivé : son rendu"); restoreNow(); break; }
                if (userOverride || gaveUp) { restoreNow(); break; }
                if (state == State.MUTED) { state = State.WAITING; waitStart = now; }
                long waited = now - waitStart;
                if (!playing) {
                    if (waited >= PAUSE_DELAY_MS) { log("Lecture en pause : son rendu"); restoreNow(); }
                } else if (waited >= UNMUTE_DELAY_MS) {
                    startRamp(now, rampMs);
                }
                break;

            case RAMPING:
                if (wantMute) { reMute(now); break; }
                if (foreign || !enabled || !playing) { restoreNow(); break; }
                rampStep(now, rampMs);
                break;
        }
    }

    /** Remet le son tout de suite si ChutPub l'avait coupé (arrêt du service...). */
    public void restoreIfActive() {
        if (state != State.NORMAL) restoreNow();
    }

    /** Au démarrage : répare un son resté coupé après un arrêt brutal de ChutPub. */
    public static boolean recover(MusicStream stream, Store store, boolean active, int savedIndex, String route, boolean touched) {
        if (!active) return false;
        boolean sameRoute = route != null && route.equals(stream.route());
        if (touched && sameRoute && savedIndex > 0) stream.setVolume(savedIndex);
        if (stream.isMuted()) stream.unmute();
        store.save(false, 0, "", false);
        return true;
    }

    // -----------------------------------------------------------------------------------------

    private void enterMute(long now) {
        int cur = stream.getVolume();
        if (stream.isMuted() || cur <= 0) return; // déjà silencieux : rien à faire
        savedIndex = cur;
        routeAtMute = stream.route();
        fallbackMode = false;
        indexTouched = false;
        stream.mute();
        if (!stream.isMuted()) {
            // Certains téléphones ignorent la coupure "propre" : on baisse le niveau à 0.
            fallbackMode = true;
            indexTouched = true;
            stream.setVolume(0);
        }
        state = State.MUTED;
        muteStart = now;
        lastActionAt = now;
        mismatchSince = -1;
        persist();
        log("Pub détectée : son coupé" + (fallbackMode ? " (mode secours)" : ""));
    }

    private void reMute(long now) {
        if (!fallbackMode) stream.mute();
        if (fallbackMode || !stream.isMuted()) {
            fallbackMode = true;
            stream.setVolume(0);
        }
        state = State.MUTED;
        muteStart = now;
        lastActionAt = now;
        mismatchSince = -1;
        persist();
        log("Nouvelle pub : son recoupé");
    }

    private boolean userUnmuted(long now) {
        if (now - lastActionAt < SELF_CHANGE_GRACE_MS) { mismatchSince = -1; return false; }
        boolean audible = fallbackMode ? stream.getVolume() > 0 : !stream.isMuted();
        if (!audible) { mismatchSince = -1; return false; }
        if (mismatchSince < 0) { mismatchSince = now; return false; }
        return now - mismatchSince >= MISMATCH_CONFIRM_MS;
    }

    private void startRamp(long now, int rampMs) {
        if (!routeAtMute.equals(stream.route())) {
            log("Sortie audio changée pendant la pub : son rendu directement");
            restoreNow();
            return;
        }
        if (rampMs <= 0 || savedIndex <= 1) {
            restoreNow();
            log("Fin de la pub : son revenu");
            return;
        }
        state = State.RAMPING;
        rampStart = now;
        indexTouched = true;
        persist();
        stream.setVolume(1);
        if (stream.isMuted()) stream.unmute();
        lastSetIndex = 1;
        lastActionAt = now;
        mismatchSince = -1;
        log("Fin de la pub : le son remonte doucement");
    }

    private void rampStep(long now, int rampMs) {
        int cur = stream.getVolume();
        if (cur != lastSetIndex && now - lastActionAt >= 100) {
            if (mismatchSince < 0) { mismatchSince = now; return; }
            if (now - mismatchSince >= MISMATCH_CONFIRM_MS) {
                log("Volume changé à la main pendant la remontée : ChutPub s'arrête là");
                finish();
            }
            return;
        }
        mismatchSince = -1;
        double p = rampMs <= 0 ? 1.0 : (now - rampStart) / (double) rampMs;
        if (p < 0) p = 0;
        if (p > 1) p = 1;
        int idx = p >= 1 ? savedIndex : Math.max(1, (int) Math.ceil(savedIndex * p));
        if (idx != lastSetIndex) {
            stream.setVolume(idx);
            lastSetIndex = idx;
            lastActionAt = now;
        }
        if (p >= 1) {
            log("Volume revenu à son niveau d'avant");
            finish();
        }
    }

    /** Rend le son immédiatement, au bon niveau. */
    private void restoreNow() {
        boolean sameRoute = routeAtMute.equals(stream.route());
        if (indexTouched && sameRoute) stream.setVolume(savedIndex);
        if (stream.isMuted()) stream.unmute();
        finish();
    }

    private void finish() {
        state = State.NORMAL;
        lastSetIndex = -1;
        mismatchSince = -1;
        indexTouched = false;
        fallbackMode = false;
        persist();
    }

    private void persist() {
        store.save(state != State.NORMAL, savedIndex, routeAtMute, indexTouched || fallbackMode);
    }

    private void log(String msg) {
        if (logger != null) logger.log(msg);
    }
}
