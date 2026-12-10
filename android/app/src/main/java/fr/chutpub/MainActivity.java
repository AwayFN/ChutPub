package fr.chutpub;

import android.app.Activity;
import android.content.ComponentName;
import android.content.Intent;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.PowerManager;
import android.provider.Settings;
import android.service.notification.NotificationListenerService;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.View;
import android.widget.Button;
import android.widget.CompoundButton;
import android.widget.LinearLayout;
import android.widget.RadioButton;
import android.widget.RadioGroup;
import android.widget.ScrollView;
import android.widget.Switch;
import android.widget.TextView;

import java.util.List;

/** L'écran de ChutPub : autoriser l'accès une fois, puis tout se fait tout seul en arrière-plan. */
public class MainActivity extends Activity implements Status.Listener {

    private static final int ACCENT = Color.rgb(108, 76, 255);

    private static final int REQUEST_NOTIFICATIONS = 1;

    private TextView accessState, batteryState, notifState, live, count, journal, stopHelp;
    private Button accessButton, restrictedButton, batteryButton, notifButton, stopButton;
    private LinearLayout restrictedHelp;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);

        ScrollView scroll = new ScrollView(this);
        scroll.setFitsSystemWindows(true);
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        int pad = dp(18);
        root.setPadding(pad, pad, pad, pad * 2);
        scroll.addView(root);

        TextView title = text("ChutPub", 30, true);
        title.setTextColor(ACCENT);
        root.addView(title);
        root.addView(text("Coupe le son pendant les pubs Spotify et Deezer, puis le remet doucement.", 15, false));

        // 1. Accès
        LinearLayout c1 = card(root, "1. Autoriser ChutPub (une seule fois)");
        c1.addView(text("ChutPub a besoin de voir ce que jouent Spotify et Deezer. Android appelle ça « l'accès aux notifications ». ChutPub ne lit pas tes messages et n'envoie rien sur Internet.", 14, false));
        accessState = text("", 15, true);
        c1.addView(accessState);
        accessButton = button("Autoriser l'accès", v -> openNotificationAccess());
        c1.addView(accessButton);
        restrictedHelp = new LinearLayout(this);
        restrictedHelp.setOrientation(LinearLayout.VERTICAL);
        restrictedHelp.addView(text("Le bouton est grisé ou affiche « Paramètre restreint » ? C'est normal pour une appli installée hors Play Store :\n"
                + "1) appuie sur « Ouvrir les infos de l'appli » ci-dessous,\n"
                + "2) touche les 3 points ⋮ en haut à droite,\n"
                + "3) choisis « Autoriser les paramètres restreints »,\n"
                + "4) reviens ici et appuie de nouveau sur « Autoriser l'accès ».", 13, false));
        restrictedButton = button("Ouvrir les infos de l'appli", v -> openAppInfo());
        restrictedHelp.addView(restrictedButton);
        c1.addView(restrictedHelp);

        // 2. Batterie
        LinearLayout c2 = card(root, "2. Laisser tourner en arrière-plan (conseillé)");
        c2.addView(text("Certains téléphones arrêtent les applis pour économiser la batterie. ChutPub ne consomme presque rien : autorise-le à rester actif.", 14, false));
        batteryState = text("", 15, true);
        c2.addView(batteryState);
        batteryButton = button("Ne pas limiter ChutPub", v -> openBatterySettings());
        c2.addView(batteryButton);

        // 3. Notification d'état
        LinearLayout c2b = card(root, "3. Voir ChutPub travailler");
        c2b.addView(text("Une petite notification (sans son) montre en permanence que ChutPub tourne : « ChutPub actif », « Pub coupée », et le nombre de pubs coupées aujourd'hui.", 14, false));
        notifState = text("", 15, true);
        c2b.addView(notifState);
        notifButton = button("Autoriser la notification", v -> askNotificationPermission());
        c2b.addView(notifButton);
        Switch showNotif = new Switch(this);
        showNotif.setText("Afficher ChutPub dans les notifications");
        showNotif.setTextSize(16);
        showNotif.setChecked(Prefs.showNotification(this));
        showNotif.setOnCheckedChangeListener((CompoundButton b, boolean on) -> {
            Prefs.setShowNotification(this, on);
            StatusNotification.update(this);
            refresh();
        });
        c2b.addView(showNotif);

        // Réglages
        LinearLayout c3 = card(root, "Réglages");
        Switch enabled = new Switch(this);
        enabled.setText("Couper les pubs");
        enabled.setTextSize(16);
        enabled.setChecked(Prefs.enabled(this));
        enabled.setOnCheckedChangeListener((CompoundButton b, boolean on) -> {
            Prefs.setEnabled(this, on);
            Status.log(on ? "Coupure des pubs activée" : "Coupure des pubs désactivée");
            poke();
        });
        c3.addView(enabled);

        c3.addView(text("Remontée du son après la pub :", 14, true));
        RadioGroup ramp = new RadioGroup(this);
        int current = Prefs.rampMs(this);
        addRamp(ramp, "Rapide (1,5 s)", 1500, current);
        addRamp(ramp, "Normale (3 s)", 3000, current);
        addRamp(ramp, "Lente (6 s)", 6000, current);
        c3.addView(ramp);

        Switch protect = new Switch(this);
        protect.setText("Ne jamais couper les autres sons");
        protect.setTextSize(16);
        protect.setChecked(Prefs.protectOthers(this));
        protect.setOnCheckedChangeListener((CompoundButton b, boolean on) -> {
            Prefs.setProtectOthers(this, on);
            poke();
        });
        c3.addView(protect);
        c3.addView(text("Si un vocal, une vidéo, le GPS ou un appel démarre pendant une pub, le son revient tout de suite.", 13, false));

        // En direct
        LinearLayout c4 = card(root, "En direct");
        live = text("", 15, false);
        c4.addView(live);
        count = text("", 14, true);
        c4.addView(count);
        stopButton = button("⏹ Arrêter ChutPub", v -> {
            if (Prefs.stopped(this)) {
                AdMuteService.restart(this);
                refresh();
            } else {
                // Ferme l'appli : ChutPub ne fera plus rien jusqu'à ce que tu la rouvres.
                AdMuteService.stop(this);
                finishAndRemoveTask();
            }
        });
        c4.addView(stopButton);
        stopHelp = text("Arrête complètement ChutPub et ferme l'appli : plus aucune coupure ni notification, même après un redémarrage, jusqu'à ce que tu rouvres l'appli.", 13, false);
        c4.addView(stopHelp);
        c4.addView(button("Tester (coupe 2 s puis remonte)", v -> {
            AdMuteService s = AdMuteService.instance;
            if (s == null) Status.log("Autorise d'abord l'accès (étape 1)");
            else s.startTest();
        }));
        c4.addView(text("Lance une musique, appuie sur Tester : le son doit se couper 2 secondes puis remonter.", 13, false));
        journal = text("", 12, false);
        journal.setTypeface(Typeface.MONOSPACE);
        c4.addView(journal);

        LinearLayout c5 = card(root, "Comment ça marche ?");
        c5.addView(text("• ChutPub tourne tout seul en arrière-plan, même après un redémarrage. Tu n'as pas besoin de laisser cet écran ouvert : le fermer ou le balayer ne l'arrête pas.\n"
                + "• Pour l'arrêter complètement : « Arrêter ChutPub » (ici dans « En direct », ou dans la notification). Il ne fait plus rien jusqu'à ce que tu rouvres l'appli.\n"
                + "• Quand Spotify ou Deezer passe une pub, ChutPub coupe le son « média » du téléphone. Les appels, sonneries, alarmes et notifications ne sont jamais coupés.\n"
                + "• Si un autre son démarre (vocal d'un ami, vidéo, GPS, appel) : le son revient tout de suite.\n"
                + "• Si tu touches au volume pendant une pub, ChutPub te laisse faire.\n"
                + "• À la fin de la pub, le son remonte doucement jusqu'au niveau que tu avais.", 14, false));

        setContentView(scroll);
    }

    @Override
    protected void onResume() {
        super.onResume();
        Status.setListener(this);
        // Rouvrir l'appli relance ChutPub s'il avait été arrêté (bouton « Arrêter ChutPub »).
        AdMuteService.restart(this);
        if (hasNotificationAccess()) {
            // Après une mise à jour, certains téléphones oublient de relancer le service.
            try { NotificationListenerService.requestRebind(new ComponentName(this, AdMuteService.class)); } catch (Exception ignored) { }
        }
        // Première ouverture : on demande tout de suite l'autorisation d'afficher la notification d'état.
        if (!StatusNotification.allowed(this) && !Prefs.notificationAsked(this)) askNotificationPermission();
        StatusNotification.update(this);
        refresh();
    }

    private void askNotificationPermission() {
        Prefs.setNotificationAsked(this);
        if (Build.VERSION.SDK_INT >= 33) {
            requestPermissions(new String[]{android.Manifest.permission.POST_NOTIFICATIONS}, REQUEST_NOTIFICATIONS);
        }
    }

    @Override
    public void onRequestPermissionsResult(int requestCode, String[] permissions, int[] results) {
        super.onRequestPermissionsResult(requestCode, permissions, results);
        if (requestCode == REQUEST_NOTIFICATIONS) {
            if (!StatusNotification.allowed(this) && !shouldShowRequestPermissionRationale(android.Manifest.permission.POST_NOTIFICATIONS)) {
                // Refus définitif : seul l'écran des réglages de l'appli permet de changer d'avis.
                notifButton.setOnClickListener(v -> openAppInfo());
            }
            StatusNotification.update(this);
            refresh();
        }
    }

    @Override
    protected void onPause() {
        Status.setListener(null);
        super.onPause();
    }

    @Override
    public void onStatusChanged() {
        refresh();
    }

    private void refresh() {
        boolean access = hasNotificationAccess();
        accessState.setText(access ? "✅ Accès autorisé" : "❌ Accès pas encore autorisé");
        accessButton.setVisibility(access ? View.GONE : View.VISIBLE);
        restrictedHelp.setVisibility(!access && Build.VERSION.SDK_INT >= 33 ? View.VISIBLE : View.GONE);

        boolean battery = ignoresBatteryOptimizations();
        batteryState.setText(battery ? "✅ ChutPub peut rester actif" : "⚠️ Le téléphone peut arrêter ChutPub");
        batteryButton.setVisibility(battery ? View.GONE : View.VISIBLE);

        boolean notifAllowed = StatusNotification.allowed(this);
        if (!Prefs.showNotification(this)) notifState.setText("Notification d'état désactivée");
        else notifState.setText(notifAllowed ? "✅ Notification d'état affichée" : "⚠️ Notification pas encore autorisée");
        notifButton.setVisibility(notifAllowed || !Prefs.showNotification(this) ? View.GONE : View.VISIBLE);

        int n = Prefs.adsToday(this);
        count.setText(n == 0 ? "Aucune pub coupée aujourd'hui" : n == 1 ? "🔇 1 pub coupée aujourd'hui" : "🔇 " + n + " pubs coupées aujourd'hui");

        boolean stopped = Prefs.stopped(this);
        stopButton.setText(stopped ? "▶ Relancer ChutPub" : "⏹ Arrêter ChutPub");
        stopButton.setVisibility(access ? View.VISIBLE : View.GONE);
        stopHelp.setVisibility(access && !stopped ? View.VISIBLE : View.GONE);

        StringBuilder sb = new StringBuilder();
        if (!access) sb.append("ChutPub attend l'autorisation (étape 1).");
        else if (stopped) sb.append("⏹ ChutPub est arrêté : il ne coupe plus rien.");
        else if (!Status.serviceConnected) sb.append("Démarrage du service...");
        else if (!Prefs.enabled(this)) sb.append("⏸ Coupure des pubs désactivée.");
        else if (Status.app.isEmpty()) sb.append("En attente de Spotify ou Deezer...");
        else {
            sb.append(Status.app).append(" : ");
            if (Status.silenced) sb.append("🔇 pub détectée, son coupé");
            else if (Status.ramping) sb.append("🔉 fin de la pub, le son remonte...");
            else if (Status.isAd && Status.playing && Status.foreign) sb.append("pub, mais un autre son joue : son laissé");
            else if (Status.isAd && Status.playing) sb.append("pub (laissée audible)");
            else if (!Status.playing) sb.append("⏸ en pause");
            else {
                sb.append("▶ ");
                if (!AdRules.isPlaceholder(Status.artist)) sb.append(Status.artist).append(" – ");
                sb.append(Status.title);
            }
        }
        live.setText(sb.toString());

        List<String> lines = Status.journal();
        StringBuilder j = new StringBuilder();
        for (int i = 0; i < Math.min(lines.size(), 25); i++) j.append(lines.get(i)).append('\n');
        journal.setText(j.toString());
    }

    private void poke() {
        AdMuteService s = AdMuteService.instance;
        if (s != null) s.evaluate();
        refresh();
    }

    private void addRamp(RadioGroup group, String label, int ms, int current) {
        RadioButton rb = new RadioButton(this);
        rb.setText(label);
        rb.setId(View.generateViewId());
        group.addView(rb);
        if (ms == current) group.check(rb.getId());
        rb.setOnCheckedChangeListener((CompoundButton b, boolean on) -> {
            if (on) Prefs.setRampMs(this, ms);
        });
    }

    // ------------------------------------------------------------------ autorisations

    private boolean hasNotificationAccess() {
        String flat = Settings.Secure.getString(getContentResolver(), "enabled_notification_listeners");
        if (flat == null) return false;
        ComponentName me = new ComponentName(this, AdMuteService.class);
        for (String part : flat.split(":")) {
            ComponentName cn = ComponentName.unflattenFromString(part);
            if (me.equals(cn)) return true;
        }
        return false;
    }

    private boolean ignoresBatteryOptimizations() {
        PowerManager pm = getSystemService(PowerManager.class);
        return pm != null && pm.isIgnoringBatteryOptimizations(getPackageName());
    }

    private void openNotificationAccess() {
        if (Build.VERSION.SDK_INT >= 30) {
            Intent i = new Intent(Settings.ACTION_NOTIFICATION_LISTENER_DETAIL_SETTINGS);
            i.putExtra(Settings.EXTRA_NOTIFICATION_LISTENER_COMPONENT_NAME,
                    new ComponentName(this, AdMuteService.class).flattenToString());
            if (tryStart(i)) return;
        }
        if (!tryStart(new Intent(Settings.ACTION_NOTIFICATION_LISTENER_SETTINGS))) openAppInfo();
    }

    private void openAppInfo() {
        tryStart(new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.parse("package:" + getPackageName())));
    }

    private void openBatterySettings() {
        Intent i = new Intent(Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS, Uri.parse("package:" + getPackageName()));
        if (!tryStart(i) && !tryStart(new Intent(Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS))) openAppInfo();
    }

    private boolean tryStart(Intent i) {
        try {
            startActivity(i);
            return true;
        } catch (Exception e) {
            return false;
        }
    }

    // ------------------------------------------------------------------ petits outils d'interface

    private int dp(int v) {
        return (int) TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_DIP, v, getResources().getDisplayMetrics());
    }

    private TextView text(String s, int sp, boolean bold) {
        TextView t = new TextView(this);
        t.setText(s);
        t.setTextSize(sp);
        if (bold) t.setTypeface(Typeface.DEFAULT_BOLD);
        t.setPadding(0, dp(4), 0, dp(4));
        return t;
    }

    private Button button(String label, View.OnClickListener l) {
        Button b = new Button(this);
        b.setText(label);
        b.setAllCaps(false);
        b.setOnClickListener(l);
        return b;
    }

    private LinearLayout card(LinearLayout root, String heading) {
        LinearLayout c = new LinearLayout(this);
        c.setOrientation(LinearLayout.VERTICAL);
        int p = dp(14);
        c.setPadding(p, p, p, p);
        GradientDrawable bg = new GradientDrawable();
        bg.setCornerRadius(dp(14));
        bg.setColor(Color.argb(28, 108, 76, 255));
        c.setBackground(bg);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        lp.topMargin = dp(16);
        c.setLayoutParams(lp);
        TextView h = text(heading, 17, true);
        h.setGravity(Gravity.START);
        c.addView(h);
        root.addView(c);
        return c;
    }
}
