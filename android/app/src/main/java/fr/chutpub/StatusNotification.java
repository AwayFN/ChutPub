package fr.chutpub;

import android.Manifest;
import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.graphics.drawable.Icon;
import android.os.Build;

/**
 * Petite notification permanente (sans son ni vibration) qui montre que ChutPub travaille :
 * « ChutPub actif », « Pub coupée », et le nombre de pubs coupées aujourd'hui.
 */
final class StatusNotification {
    private StatusNotification() {}

    private static final String CHANNEL = "etat";
    private static final int ID = 1;

    static boolean allowed(Context c) {
        return Build.VERSION.SDK_INT < 33
                || c.checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) == PackageManager.PERMISSION_GRANTED;
    }

    static void update(Context c) {
        NotificationManager nm = c.getSystemService(NotificationManager.class);
        if (nm == null) return;
        if (!Prefs.showNotification(c) || !Status.serviceConnected || Prefs.stopped(c)) {
            cancel(c);
            return;
        }
        if (!allowed(c)) return;
        ensureChannel(nm);

        int n = Prefs.adsToday(c);
        String count = n == 0 ? "Aucune pub coupée aujourd'hui" : n == 1 ? "1 pub coupée aujourd'hui" : n + " pubs coupées aujourd'hui";
        String title;
        String text = count;
        if (!Prefs.enabled(c)) {
            title = "ChutPub en pause";
            text = "Les pubs ne sont pas coupées";
        } else if (Status.silenced) {
            title = "🔇 Pub coupée" + (Status.app.isEmpty() ? "" : " (" + Status.app + ")");
        } else if (Status.ramping) {
            title = "🔉 Fin de la pub, le son remonte";
        } else if (Status.isAd && Status.playing && Status.foreign) {
            title = "Pub laissée : un autre son joue";
        } else {
            title = "ChutPub actif";
            if (!Status.app.isEmpty()) text = count + " · " + Status.app + (Status.playing ? " en lecture" : " en pause");
        }

        Intent open = new Intent(c, MainActivity.class)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_SINGLE_TOP);
        PendingIntent pi = PendingIntent.getActivity(c, 0, open,
                PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT);
        // Bouton « Arrêter ChutPub » : plus rien jusqu'à la prochaine ouverture de l'appli.
        PendingIntent stopPi = PendingIntent.getBroadcast(c, 1, new Intent(c, StopReceiver.class),
                PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT);
        Notification.Action stop = new Notification.Action.Builder(
                Icon.createWithResource(c, R.drawable.ic_stat_chutpub), "Arrêter ChutPub", stopPi).build();
        Notification notification = new Notification.Builder(c, CHANNEL)
                .setSmallIcon(R.drawable.ic_stat_chutpub)
                .setColor(0xFF6C4CFF)
                .setContentTitle(title)
                .setContentText(text)
                .setContentIntent(pi)
                .addAction(stop)
                .setOngoing(true)
                .setOnlyAlertOnce(true)
                .setShowWhen(false)
                .setCategory(Notification.CATEGORY_STATUS)
                .build();
        try {
            nm.notify(ID, notification);
        } catch (Exception ignored) {
            // notification refusée par le téléphone : ChutPub continue sans
        }
    }

    static void cancel(Context c) {
        NotificationManager nm = c.getSystemService(NotificationManager.class);
        if (nm != null) nm.cancel(ID);
    }

    private static void ensureChannel(NotificationManager nm) {
        if (nm.getNotificationChannel(CHANNEL) != null) return;
        NotificationChannel ch = new NotificationChannel(CHANNEL, "État de ChutPub", NotificationManager.IMPORTANCE_LOW);
        ch.setDescription("Montre que ChutPub travaille et combien de pubs il a coupées");
        ch.setShowBadge(false);
        ch.setSound(null, null);
        ch.enableVibration(false);
        nm.createNotificationChannel(ch);
    }
}
