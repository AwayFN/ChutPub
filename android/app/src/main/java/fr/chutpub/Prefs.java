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
