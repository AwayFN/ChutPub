package fr.chutpub;

import android.app.Notification;
import android.content.ComponentName;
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
        Status.log("ChutPub actif" + (trackerUsable ? "" : " (protection des autres sons limitée sur ce téléphone)"));
        evaluate();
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
        Status.log("ChutPub arrêté (son rendu)");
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
        testUntil = SystemClock.elapsedRealtime() + 2000;
        Status.log("Test : fausse pub de 2 secondes");
        evaluate();
    }

    void evaluate() {
        if (!connected || logic == null) return;
        long now = SystemClock.elapsedRealtime();

        String app = "", title = "", artist = "";
        boolean playing = false, isAd = false;
        for (Watched w : watched) {
            MediaController c = w.controller;
            try {
                MediaController.PlaybackInfo info = c.getPlaybackInfo();
                // Spotify Connect / Chromecast : le son sort d'un autre appareil, rien à couper ici.
                if (info != null && info.getPlaybackType() == MediaController.PlaybackInfo.PLAYBACK_TYPE_REMOTE) continue;
                boolean p = isPlayingState(safeState(c));
                MediaMetadata md = safeMetadata(c);
                String t = md == null ? "" : first(md.getString(MediaMetadata.METADATA_KEY_TITLE), md.getString(MediaMetadata.METADATA_KEY_DISPLAY_TITLE));
                String a = md == null ? "" : first(md.getString(MediaMetadata.METADATA_KEY_ARTIST), md.getString(MediaMetadata.METADATA_KEY_ALBUM_ARTIST), md.getString(MediaMetadata.METADATA_KEY_DISPLAY_SUBTITLE));
                String album = md == null ? "" : str(md.getString(MediaMetadata.METADATA_KEY_ALBUM));
                String mediaId = md == null ? null : md.getString(MediaMetadata.METADATA_KEY_MEDIA_ID);
                long flag = md == null ? 0 : md.getLong(AdRules.METADATA_KEY_ADVERTISEMENT);
                boolean ad = AdRules.isAd(c.getPackageName(), flag, mediaId, t, a, album, notifTexts.get(c.getPackageName()));
                // On retient en priorité le lecteur qui joue (et une pub avant une chanson).
                boolean better = app.isEmpty() || (p && !playing) || (p == playing && ad && !isAd);
                if (better) {
                    app = AdRules.isSpotify(c.getPackageName()) ? "Spotify" : "Deezer";
                    title = t; artist = a; playing = p; isAd = ad;
                }
            } catch (Exception ignored) { }
        }

        // Bouton "Tester" : 2 s de fausse pub, puis on fait comme si une chanson reprenait.
        if (now < testUntil) { isAd = true; playing = true; title = "(test)"; if (app.isEmpty()) app = "Test"; }
        else if (testUntil > 0 && now < testUntil + Prefs.rampMs(this) + 1500) { isAd = false; playing = true; }

        boolean protect = Prefs.protectOthers(this);
        boolean foreign = protect && (callActive() || (trackerUsable ? tracker.foreignActive(now) : otherAppPlaying()));

        try {
            logic.tick(now, Prefs.enabled(this), isAd, playing, foreign, Prefs.rampMs(this));
        } catch (Exception e) {
            Status.log("Erreur volume : " + e.getMessage());
        }

        publish(app, title, artist, playing, isAd, foreign);

        // Prochaine vérification : rapide pendant une remontée, normale pendant une pub, lente sinon.
        handler.removeCallbacks(tick);
        long delay = -1;
        if (logic.isRamping()) delay = 80;
        else if (logic.isSilenced() || now < testUntil + 500) delay = 200;
        else if (playing) delay = 1000;
        long pending = tracker.msUntilDecision(now);
        if (pending > 0 && (delay < 0 || pending + 20 < delay)) delay = pending + 20;
        if (delay > 0) handler.postDelayed(tick, delay);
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
        String sig = app + "|" + title + "|" + artist + "|" + playing + isAd + foreign + Status.silenced + Status.ramping;
        if (!sig.equals(lastStatusSig)) {
            if (!app.isEmpty() && (!Objects.equals(lastTrackLogged, app + title + artist + isAd))) {
                lastTrackLogged = app + title + artist + isAd;
                Status.log(app + " : « " + title + " » " + (artist.isEmpty() ? "" : "– " + artist) + (isAd ? "  => PUB" : ""));
            }
            lastStatusSig = sig;
            Status.changed();
        }
    }

    private String lastTrackLogged = "";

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
