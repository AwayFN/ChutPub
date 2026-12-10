package fr.chutpub;

import android.content.Context;
import android.content.SharedPreferences;

/** Réglages de l'appli + état de sécurité (son coupé par ChutPub ?), gardés sur le téléphone. */
final class Prefs {
    private Prefs() {}

    private static SharedPreferences p(Context c) {
        return c.getApplicationContext().getSharedPreferences("chutpub", Context.MODE_PRIVATE);
    }

    static boolean enabled(Context c) { return p(c).getBoolean("enabled", true); }
    static void setEnabled(Context c, boolean v) { p(c).edit().putBoolean("enabled", v).apply(); }

    static int rampMs(Context c) { return p(c).getInt("ramp_ms", 3000); }
    static void setRampMs(Context c, int v) { p(c).edit().putInt("ramp_ms", v).apply(); }

    static boolean protectOthers(Context c) { return p(c).getBoolean("protect_others", true); }
    static void setProtectOthers(Context c, boolean v) { p(c).edit().putBoolean("protect_others", v).apply(); }

    /** Notification permanente "ChutPub actif / Pub coupée" (pour le voir travailler). */
    static boolean showNotification(Context c) { return p(c).getBoolean("show_notification", true); }
    static void setShowNotification(Context c, boolean v) { p(c).edit().putBoolean("show_notification", v).apply(); }

    static boolean notificationAsked(Context c) { return p(c).getBoolean("notification_asked", false); }
    static void setNotificationAsked(Context c) { p(c).edit().putBoolean("notification_asked", true).apply(); }

    /**
     * « Arrêter ChutPub » : plus aucune coupure ni notification, même après un redémarrage du téléphone,
     * jusqu'à la prochaine ouverture de l'appli.
     */
    static boolean stopped(Context c) { return p(c).getBoolean("stopped", false); }
    static void setStopped(Context c, boolean v) { p(c).edit().putBoolean("stopped", v).commit(); }

    // --- nombre de pubs coupées aujourd'hui ---

    private static int today() {
        java.util.Calendar cal = java.util.Calendar.getInstance();
        return cal.get(java.util.Calendar.YEAR) * 10000 + (cal.get(java.util.Calendar.MONTH) + 1) * 100
                + cal.get(java.util.Calendar.DAY_OF_MONTH);
    }

    static int adsToday(Context c) {
        SharedPreferences sp = p(c);
        return sp.getInt("count_day", 0) == today() ? sp.getInt("count", 0) : 0;
    }

    static void countAd(Context c) {
        int n = adsToday(c) + 1;
        p(c).edit().putInt("count_day", today()).putInt("count", n).apply();
    }

    // --- état de sécurité (écrit tout de suite sur le disque avec commit) ---

    static VolumeLogic.Store store(Context c) {
        final SharedPreferences sp = p(c);
        return (active, savedIndex, route, touched) -> sp.edit()
                .putBoolean("mute_active", active)
                .putInt("mute_saved", savedIndex)
                .putString("mute_route", route)
                .putBoolean("mute_touched", touched)
                .commit();
    }

    static boolean muteActive(Context c) { return p(c).getBoolean("mute_active", false); }
    static int muteSaved(Context c) { return p(c).getInt("mute_saved", 0); }
    static String muteRoute(Context c) { return p(c).getString("mute_route", ""); }
    static boolean muteTouched(Context c) { return p(c).getBoolean("mute_touched", false); }
}
