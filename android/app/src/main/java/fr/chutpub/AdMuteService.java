package fr.chutpub;

import android.app.Notification;
import android.content.ComponentName;
import android.content.Context;
import android.media.AudioAttributes;
import android.media.AudioDeviceCallback;
import android.media.AudioDeviceInfo;
import android.media.AudioManager;
import android.media.AudioPlaybackConfiguration;
import android.media.MediaMetadata;
import android.media.session.MediaController;
import android.media.session.MediaSessionManager;
import android.media.session.PlaybackState;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import android.service.notification.NotificationListenerService;
import android.service.notification.StatusBarNotification;

import java.util.ArrayList;
import java.util.Arrays;
import java.util.HashMap;
import java.util.HashSet;
import java.util.List;
import java.util.Map;
import java.util.Objects;
import java.util.Set;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/**
 * Le cœur de ChutPub sur Android. C'est un "écouteur de notifications" : Android le lance tout seul
 * (même après un redémarrage du téléphone) une fois l'accès autorisé, et il a le droit de lire ce que
 * jouent Spotify / Deezer. Tout se passe sur un seul fil (le fil principal) : pas de conflit possible.
 */
public class AdMuteService extends NotificationListenerService {

    private static final Pattern PIID = Pattern.compile("piid:(\\d+)");
    private static final Set<Integer> COUNTED_USAGES = new HashSet<>(Arrays.asList(
            AudioAttributes.USAGE_UNKNOWN,
            AudioAttributes.USAGE_MEDIA,
            AudioAttributes.USAGE_GAME,
            AudioAttributes.USAGE_ASSISTANCE_NAVIGATION_GUIDANCE,
            AudioAttributes.USAGE_ASSISTANT));

    static volatile AdMuteService instance;

    private final Handler handler = new Handler(Looper.getMainLooper());
    private final Runnable tick = this::evaluate;
    private final ForeignAudioTracker tracker = new ForeignAudioTracker();
    private final Map<String, String[]> notifTexts = new HashMap<>();
    private final List<Watched> watched = new ArrayList<>();
    private List<MediaController> allControllers = new ArrayList<>();

    private AudioManager audio;
    private MediaSessionManager sessions;
    private ComponentName me;
    private VolumeLogic logic;
    private boolean connected;
    private boolean trackerUsable = true;
    private long testUntil;
    private String lastStatusSig = "";
    private AudioManager.AudioPlaybackCallback playbackCallback;
    private AudioDeviceCallback deviceCallback;

    private final MediaSessionManager.OnActiveSessionsChangedListener sessionsListener = controllers -> {
        refreshControllers(controllers);
        evaluate();
    };

    /** Un lecteur Spotify/Deezer suivi, avec ce qu'on a vu de lui la dernière fois. */
    private final class Watched {
        final MediaController controller;
        final MediaController.Callback callback;
        String lastTrack = null;
        boolean lastPlaying = false;

        Watched(MediaController c) {
            controller = c;
            callback = new MediaController.Callback() {
                @Override public void onMetadataChanged(MediaMetadata metadata) {
                    String track = trackSignature(metadata);
                    if (!Objects.equals(track, lastTrack)) {
                        lastTrack = track;
                        tracker.onTargetEvent(SystemClock.elapsedRealtime());
                    }
                    evaluate();
                }

                @Override public void onPlaybackStateChanged(PlaybackState state) {
                    boolean p = isPlayingState(state);
                    if (p && !lastPlaying) tracker.onTargetEvent(SystemClock.elapsedRealtime());
                    lastPlaying = p;
                    evaluate();
                }

                @Override public void onSessionDestroyed() {
                    refreshControllersSafely();
                    evaluate();
                }
            };
            lastTrack = trackSignature(safeMetadata(c));
            lastPlaying = isPlayingState(safeState(c));
            c.registerCallback(callback, handler);
        }

        void release() {
            try { controller.unregisterCallback(callback); } catch (Exception ignored) { }
        }
    }

    // ------------------------------------------------------------------ cycle de vie

    @Override
    public void onListenerConnected() {
        super.onListenerConnected();
        connected = true;
        instance = this;
        audio = getSystemService(AudioManager.class);
        sessions = getSystemService(MediaSessionManager.class);
        me = new ComponentName(this, AdMuteService.class);
        AndroidStream stream = new AndroidStream(audio);
        VolumeLogic.Store store = Prefs.store(this);

        // Si ChutPub avait été arrêté brutalement pendant une pub, on remet le son.
        try {
            if (VolumeLogic.recover(stream, store, Prefs.muteActive(this), Prefs.muteSaved(this),
                    Prefs.muteRoute(this), Prefs.muteTouched(this))) {
                Status.log("Son remis après un arrêt inattendu");
            }
        } catch (Exception e) {
            Status.log("Réparation du son impossible : " + e.getMessage());
        }
        logic = new VolumeLogic(stream, store, Status::log);

        try {
            sessions.addOnActiveSessionsChangedListener(sessionsListener, me, handler);
        } catch (Exception e) {
            Status.log("Accès aux lecteurs refusé : " + e.getMessage());
        }
        refreshControllersSafely();

        playbackCallback = new AudioManager.AudioPlaybackCallback() {
            @Override public void onPlaybackConfigChanged(List<AudioPlaybackConfiguration> configs) {
                onPlayers(configs);
            }
        };
        try {
            audio.registerAudioPlaybackCallback(playbackCallback, handler);
            onPlayers(audio.getActivePlaybackConfigurations());
        } catch (Exception e) {
            trackerUsable = false;
        }
        for (Watched w : watched) {
            if (w.lastPlaying) { tracker.markAllActiveAsTarget(); break; }
        }

        deviceCallback = new AudioDeviceCallback() {
            @Override public void onAudioDevicesAdded(AudioDeviceInfo[] added) { evaluate(); }
            @Override public void onAudioDevicesRemoved(AudioDeviceInfo[] removed) { evaluate(); }
        };
        try { audio.registerAudioDeviceCallback(deviceCallback, handler); } catch (Exception ignored) { }

        try {
            StatusBarNotification[] active = getActiveNotifications();
            if (active != null) for (StatusBarNotification sbn : active) cacheNotification(sbn);
        } catch (Exception ignored) { }

        Status.serviceConnected = true;
        if (Prefs.stopped(this)) Status.log("ChutPub est arrêté : ouvre l'appli pour le relancer");
        else Status.log("ChutPub actif" + (trackerUsable ? "" : " (protection des autres sons limitée sur ce téléphone)"));
        lastStatusSig = "";
        evaluate();
        StatusNotification.update(this);
    }

    @Override
    public void onListenerDisconnected() {
        shutdown();
        super.onListenerDisconnected();
    }

    @Override
    public void onDestroy() {
        shutdown();
        super.onDestroy();
    }

    private void shutdown() {
        if (!connected) return;
        connected = false;
        handler.removeCallbacksAndMessages(null);
        try { if (logic != null) logic.restoreIfActive(); } catch (Exception ignored) { }
        try { sessions.removeOnActiveSessionsChangedListener(sessionsListener); } catch (Exception ignored) { }
        try { audio.unregisterAudioPlaybackCallback(playbackCallback); } catch (Exception ignored) { }
        try { audio.unregisterAudioDeviceCallback(deviceCallback); } catch (Exception ignored) { }
        for (Watched w : watched) w.release();
        watched.clear();
        if (instance == this) instance = null;
        Status.serviceConnected = false;
        Status.silenced = false;
        Status.ramping = false;
        try { StatusNotification.cancel(this); } catch (Exception ignored) { }
        Status.log("ChutPub arrêté (son rendu)");
    }

    // ------------------------------------------------------------------ arrêt / relance

    /**
     * « Arrêter ChutPub » (bouton de l'appli ou de la notification) : le son est rendu tout de suite,
     * puis ChutPub ne coupe plus rien et n'affiche plus de notification, même après un redémarrage
     * du téléphone, jusqu'à ce qu'on rouvre l'appli.
     */
    static void stop(Context c) {
        if (Prefs.stopped(c)) return;
        Prefs.setStopped(c, true);
        Status.log("ChutPub arrêté : il ne fera plus rien jusqu'à ce que tu rouvres l'appli");
        AdMuteService s = instance;
        if (s != null) s.evaluate();
        StatusNotification.cancel(c);
    }

    /** Ouvrir l'appli relance ChutPub s'il avait été arrêté. */
    static void restart(Context c) {
        if (!Prefs.stopped(c)) return;
        Prefs.setStopped(c, false);
        Status.log("ChutPub relancé");
        AdMuteService s = instance;
        if (s != null) s.evaluate();
        StatusNotification.update(c);
    }

    // ------------------------------------------------------------------ notifications

    @Override
    public void onNotificationPosted(StatusBarNotification sbn) {
        if (sbn != null && AdRules.isTarget(sbn.getPackageName())) {
            cacheNotification(sbn);
            evaluate();
        }
    }

    @Override
    public void onNotificationRemoved(StatusBarNotification sbn) {
        if (sbn != null && AdRules.isTarget(sbn.getPackageName())) {
            notifTexts.remove(sbn.getPackageName());
            evaluate();
        }
    }

    private void cacheNotification(StatusBarNotification sbn) {
        if (sbn == null || !AdRules.isTarget(sbn.getPackageName())) return;
        Notification n = sbn.getNotification();
        if (n == null || n.extras == null) return;
        Bundle x = n.extras;
        // On ne garde que la notification de lecture (celle qui contient un lecteur média).
        if (!x.containsKey(Notification.EXTRA_MEDIA_SESSION)) return;
        notifTexts.put(sbn.getPackageName(), new String[]{
                str(x.getCharSequence(Notification.EXTRA_TITLE)),
                str(x.getCharSequence(Notification.EXTRA_TEXT)),
                str(x.getCharSequence(Notification.EXTRA_SUB_TEXT))});
    }

    // ------------------------------------------------------------------ lecteurs

    private void refreshControllersSafely() {
        try {
            refreshControllers(sessions.getActiveSessions(me));
        } catch (Exception e) {
            Status.log("Lecture des lecteurs impossible : " + e.getMessage());
        }
    }

    private void refreshControllers(List<MediaController> controllers) {
        if (controllers == null) controllers = new ArrayList<>();
        allControllers = new ArrayList<>(controllers);
        List<Watched> keep = new ArrayList<>();
        for (Watched w : watched) {
            boolean still = false;
            for (MediaController c : controllers) {
                if (c.getSessionToken().equals(w.controller.getSessionToken())) { still = true; break; }
            }
            if (still) keep.add(w); else w.release();
        }
        watched.clear();
        watched.addAll(keep);
        for (MediaController c : controllers) {
            if (!AdRules.isTarget(c.getPackageName())) continue;
            boolean known = false;
            for (Watched w : watched) {
                if (w.controller.getSessionToken().equals(c.getSessionToken())) { known = true; break; }
            }
            if (!known) {
                try { watched.add(new Watched(c)); } catch (Exception ignored) { }
            }
        }
    }

    private void onPlayers(List<AudioPlaybackConfiguration> configs) {
        List<String> keys = new ArrayList<>();
        if (configs != null) {
            for (AudioPlaybackConfiguration c : configs) {
                AudioAttributes a = c.getAudioAttributes();
                if (a == null || !COUNTED_USAGES.contains(a.getUsage())) continue;
                Matcher m = PIID.matcher(String.valueOf(c));
                if (m.find()) keys.add(m.group(1));
                else trackerUsable = false;
            }
        }
        tracker.onActivePlayers(keys, SystemClock.elapsedRealtime());
        evaluate();
    }

    // ------------------------------------------------------------------ décision

    /** Lance une fausse pub de 2 secondes (bouton "Tester" de l'écran). */
    void startTest() {
        if (Prefs.stopped(this)) {
            Status.log("ChutPub est arrêté : appuie d'abord sur « Relancer ChutPub »");
            return;
        }
        testUntil = SystemClock.elapsedRealtime() + 2000;
        Status.log("Test : fausse pub de 2 secondes");
        evaluate();
    }

    /** Un indice "probable" de pub (pas de titre ni d'artiste...) doit durer ce temps avant de couper. */
    private static final long LIKELY_DELAY_MS = 600;
    private long likelySince = 0;
    private long adStart = 0;
    private boolean lastAd, lastSilenced, foreignLogged, stoppedSeen;
    private String lastLine = "";

    void evaluate() {
        if (!connected || logic == null) return;

        // « Arrêter ChutPub » : son rendu, puis plus aucune coupure ni notification
        // jusqu'à la prochaine ouverture de l'appli.
        if (Prefs.stopped(this)) {
            handler.removeCallbacks(tick);
            if (!stoppedSeen) {
                stoppedSeen = true;
                testUntil = 0;
                try { logic.restoreIfActive(); } catch (Exception ignored) { }
                lastAd = false;
                lastSilenced = false;
                likelySince = 0;
                foreignLogged = false;
                Status.isAd = false;
                Status.silenced = false;
                Status.ramping = false;
                Status.foreign = false;
                lastStatusSig = "";
                StatusNotification.cancel(this);
                Status.changed();
            }
            return;
        }
        if (stoppedSeen) {
            stoppedSeen = false;
            lastStatusSig = ""; // la notification d'état revient
            lastLine = "";
        }

        long now = SystemClock.elapsedRealtime();

        String app = "", title = "", artist = "", details = "";
        boolean playing = false, strong = false, likely = false;
        for (Watched w : watched) {
            MediaController c = w.controller;
            try {
                MediaController.PlaybackInfo info = c.getPlaybackInfo();
                // Spotify Connect / Chromecast : le son sort d'un autre appareil, rien à couper ici.
                if (info != null && info.getPlaybackType() == MediaController.PlaybackInfo.PLAYBACK_TYPE_REMOTE) continue;
                String pkg = c.getPackageName();
                boolean p = isPlayingState(safeState(c));
                MediaMetadata md = safeMetadata(c);
                String t = md == null ? "" : first(md.getString(MediaMetadata.METADATA_KEY_TITLE), md.getString(MediaMetadata.METADATA_KEY_DISPLAY_TITLE));
                String a = md == null ? "" : first(md.getString(MediaMetadata.METADATA_KEY_ARTIST), md.getString(MediaMetadata.METADATA_KEY_ALBUM_ARTIST), md.getString(MediaMetadata.METADATA_KEY_DISPLAY_SUBTITLE));
                String album = md == null ? "" : str(md.getString(MediaMetadata.METADATA_KEY_ALBUM));
                String mediaId = md == null ? null : md.getString(MediaMetadata.METADATA_KEY_MEDIA_ID);
                long flag = md == null ? 0 : md.getLong(AdRules.METADATA_KEY_ADVERTISEMENT);
                long duration = md == null ? 0 : md.getLong(MediaMetadata.METADATA_KEY_DURATION);
                String[] nt = notifTexts.get(pkg);
                boolean s = AdRules.isAd(pkg, flag, mediaId, t, a, album, nt);
                boolean l = !s && AdRules.isLikelyAd(pkg, t, a, duration, nt);
                // On retient en priorité le lecteur qui joue (et une pub avant une chanson).
                int score = s ? 2 : l ? 1 : 0, bestScore = strong ? 2 : likely ? 1 : 0;
                boolean better = app.isEmpty() || (p && !playing) || (p == playing && score > bestScore);
                if (better) {
                    app = AdRules.isSpotify(pkg) ? "Spotify" : "Deezer";
                    title = t; artist = a; playing = p; strong = s; likely = l;
                    details = describe(app, p, t, a, album, duration, mediaId, flag, nt);
                }
            } catch (Exception ignored) { }
        }

        // Indice probable : il doit durer un court instant (sauf si une pub est déjà en cours).
        if (likely) { if (likelySince == 0) likelySince = now; } else likelySince = 0;
        boolean likelyConfirmed = likely && (lastAd || now - likelySince >= LIKELY_DELAY_MS);
        boolean isAd = strong || likelyConfirmed;

        // Bouton "Tester" : 2 s de fausse pub, puis on fait comme si une chanson reprenait.
        boolean testing = now < testUntil;
        if (testing) { isAd = true; playing = true; title = "(test)"; if (app.isEmpty()) app = "Test"; }
        else if (testUntil > 0 && now < testUntil + Prefs.rampMs(this) + 1500) { isAd = false; playing = true; }

        if (isAd && !lastAd) adStart = now;
        if (!isAd) foreignLogged = false;
        lastAd = isAd;

        // Un AUTRE son qui démarre pendant la pub (vocal, vidéo, GPS) ou un appel : on ne coupe pas.
        // Les lecteurs déjà actifs avant la pub jouaient avec la musique : on les ignore.
        boolean foreign = false;
        if (Prefs.protectOthers(this) && (isAd || logic.state() != VolumeLogic.State.NORMAL)) {
            if (callActive()) foreign = true;
            else if (trackerUsable) foreign = tracker.foreignActiveSince(adStart - ForeignAudioTracker.ATTRIBUTION_WINDOW_MS, now);
            else foreign = otherAppPlaying();
        }
        if (isAd && playing && foreign && !foreignLogged) {
            foreignLogged = true;
            Status.log("Pub détectée, mais un autre son joue (vocal, vidéo, appel...) : son laissé");
        }

        // Journal : ce que l'appli de musique annonce exactement (utile si une pub passe sans être coupée).
        String why = strong || testing ? "" : AdRules.isPlaceholder(title) ? " (ni titre ni artiste)" : " (pas d'artiste, durée de pub)";
        String line = details.isEmpty() ? "" : details + (isAd ? "  => PUB" + why : "");
        if (!line.isEmpty() && !line.equals(lastLine)) {
            lastLine = line;
            Status.log(line);
        }

        try {
            logic.tick(now, Prefs.enabled(this), isAd, playing, foreign, Prefs.rampMs(this));
        } catch (Exception e) {
            Status.log("Erreur volume : " + e.getMessage());
        }

        boolean silenced = logic.isSilenced();
        if (silenced && !lastSilenced && !testing) Prefs.countAd(this);
        lastSilenced = silenced;

        publish(app, title, artist, playing, isAd, foreign);

        // Prochaine vérification : rapide pendant une remontée, normale pendant une pub, lente sinon.
        handler.removeCallbacks(tick);
        long delay = -1;
        if (logic.isRamping()) delay = 80;
        else if (logic.isSilenced() || now < testUntil + 500) delay = 200;
        else if (playing) delay = 1000;
        long pending = tracker.msUntilDecision(now);
        if (pending > 0 && (delay < 0 || pending + 20 < delay)) delay = pending + 20;
        if (likely && !likelyConfirmed) {
            long left = LIKELY_DELAY_MS - (now - likelySince) + 20;
            if (delay < 0 || left < delay) delay = Math.max(20, left);
        }
        if (delay > 0) handler.postDelayed(tick, delay);
    }

    private static String describe(String app, boolean playing, String t, String a, String album, long duration,
                                   String mediaId, long flag, String[] nt) {
        StringBuilder sb = new StringBuilder(app).append(playing ? " ▶ « " : " ⏸ « ").append(t).append(" »");
        if (!a.isEmpty()) sb.append(" – ").append(a);
        if (!album.isEmpty()) sb.append(" | album « ").append(album).append(" »");
        if (duration > 0) sb.append(" | ").append(duration / 1000).append(" s");
        if (mediaId != null && !mediaId.isEmpty()) {
            String[] parts = mediaId.split(":");
            sb.append(" | id ").append(parts.length >= 2 ? parts[0] + ":" + parts[1] : "?");
        }
        if (flag != 0) sb.append(" | drapeau pub ").append(flag);
        if (nt != null && nt.length >= 2) sb.append(" | notif « ").append(nt[0]).append(" » / « ").append(nt[1]).append(" »");
        return sb.toString();
    }

    private boolean callActive() {
        int mode = audio.getMode();
        return mode == AudioManager.MODE_IN_CALL || mode == AudioManager.MODE_IN_COMMUNICATION
                || mode == AudioManager.MODE_RINGTONE;
    }

    /** Solution de repli si le téléphone ne donne pas les infos des lecteurs audio. */
    private boolean otherAppPlaying() {
        for (MediaController c : allControllers) {
            try {
                if (AdRules.isTarget(c.getPackageName())) continue;
                MediaController.PlaybackInfo info = c.getPlaybackInfo();
                if (info != null && info.getPlaybackType() == MediaController.PlaybackInfo.PLAYBACK_TYPE_REMOTE) continue;
                if (isPlayingState(safeState(c))) return true;
            } catch (Exception ignored) { }
        }
        return false;
    }

    private void publish(String app, String title, String artist, boolean playing, boolean isAd, boolean foreign) {
        Status.app = app;
        Status.title = title;
        Status.artist = artist;
        Status.playing = playing;
        Status.isAd = isAd;
        Status.foreign = foreign;
        Status.silenced = logic.isSilenced();
        Status.ramping = logic.isRamping();
        String sig = app + "|" + title + "|" + artist + "|" + playing + isAd + foreign + Status.silenced + Status.ramping
                + Prefs.enabled(this) + Prefs.adsToday(this);
        if (!sig.equals(lastStatusSig)) {
            lastStatusSig = sig;
            Status.changed();
            StatusNotification.update(this);
        }
    }

    // ------------------------------------------------------------------ outils

    static boolean isPlayingState(PlaybackState s) {
        if (s == null) return false;
        switch (s.getState()) {
            case PlaybackState.STATE_PLAYING:
            case PlaybackState.STATE_BUFFERING:
            case PlaybackState.STATE_CONNECTING:
            case PlaybackState.STATE_FAST_FORWARDING:
            case PlaybackState.STATE_REWINDING:
            case PlaybackState.STATE_SKIPPING_TO_NEXT:
            case PlaybackState.STATE_SKIPPING_TO_PREVIOUS:
            case PlaybackState.STATE_SKIPPING_TO_QUEUE_ITEM:
                return true;
            default:
                return false;
        }
    }

    private static PlaybackState safeState(MediaController c) {
        try { return c.getPlaybackState(); } catch (Exception e) { return null; }
    }

    private static MediaMetadata safeMetadata(MediaController c) {
        try { return c.getMetadata(); } catch (Exception e) { return null; }
    }

    private static String trackSignature(MediaMetadata md) {
        if (md == null) return "";
        return str(md.getString(MediaMetadata.METADATA_KEY_MEDIA_ID)) + "|"
                + str(md.getString(MediaMetadata.METADATA_KEY_TITLE)) + "|"
                + str(md.getString(MediaMetadata.METADATA_KEY_ARTIST));
    }

    private static String first(String... values) {
        for (String v : values) if (v != null && !v.trim().isEmpty()) return v;
        return "";
    }

    private static String str(CharSequence s) {
        return s == null ? "" : s.toString();
    }

    /** Le flux "média" du téléphone. */
    static final class AndroidStream implements VolumeLogic.MusicStream {
        private final AudioManager a;

        AndroidStream(AudioManager a) { this.a = a; }

        @Override public int getVolume() {
            try { return a.getStreamVolume(AudioManager.STREAM_MUSIC); } catch (Exception e) { return 0; }
        }

        @Override public boolean isMuted() {
            try { return a.isStreamMute(AudioManager.STREAM_MUSIC); } catch (Exception e) { return false; }
        }

        @Override public void mute() {
            try { a.adjustStreamVolume(AudioManager.STREAM_MUSIC, AudioManager.ADJUST_MUTE, 0); } catch (Exception ignored) { }
        }

        @Override public void unmute() {
            try { a.adjustStreamVolume(AudioManager.STREAM_MUSIC, AudioManager.ADJUST_UNMUTE, 0); } catch (Exception ignored) { }
        }

        @Override public void setVolume(int index) {
            try {
                int max = a.getStreamMaxVolume(AudioManager.STREAM_MUSIC);
                a.setStreamVolume(AudioManager.STREAM_MUSIC, Math.max(0, Math.min(max, index)), 0);
            } catch (Exception ignored) { }
        }

        @Override public String route() {
            try {
                AudioDeviceInfo[] outs = a.getDevices(AudioManager.GET_DEVICES_OUTPUTS);
                List<String> parts = new ArrayList<>();
                for (AudioDeviceInfo d : outs) parts.add(d.getType() + ":" + d.getId());
                java.util.Collections.sort(parts);
                return String.join(",", parts);
            } catch (Exception e) {
                return "";
            }
        }
    }
}
