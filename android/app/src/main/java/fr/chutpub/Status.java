package fr.chutpub;

import android.os.Handler;
import android.os.Looper;

import java.text.SimpleDateFormat;
import java.util.ArrayList;
import java.util.Date;
import java.util.LinkedList;
import java.util.List;
import java.util.Locale;

/** État affiché à l'écran + petit journal (gardé en mémoire uniquement). */
final class Status {
    private Status() {}

    interface Listener { void onStatusChanged(); }

    static volatile boolean serviceConnected;
    static volatile String app = "";
    static volatile String title = "";
    static volatile String artist = "";
    static volatile boolean playing, isAd, silenced, ramping, foreign;

    private static final LinkedList<String> journal = new LinkedList<>();
    private static Listener listener;
    private static final Handler main = new Handler(Looper.getMainLooper());
    private static final SimpleDateFormat fmt = new SimpleDateFormat("HH:mm:ss", Locale.FRANCE);

    static synchronized void log(String msg) {
        journal.addFirst(fmt.format(new Date()) + "  " + msg);
        while (journal.size() > 60) journal.removeLast();
        changed();
    }

    static synchronized List<String> journal() {
        return new ArrayList<>(journal);
    }

    static synchronized void setListener(Listener l) {
        listener = l;
    }

    static void changed() {
        main.post(() -> {
            Listener l;
            synchronized (Status.class) { l = listener; }
            if (l != null) l.onStatusChanged();
        });
    }
}
