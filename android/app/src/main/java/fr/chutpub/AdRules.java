package fr.chutpub;

import java.text.Normalizer;
import java.util.HashSet;
import java.util.Locale;
import java.util.Set;

/**
 * Règles de détection des pubs Spotify / Deezer. Aucune dépendance Android : testé par AdRulesTest.
 * On compare des champs ENTIERS ("Publicité", "Advertisement"...), jamais un simple "contient",
 * pour ne jamais couper une vraie chanson.
 */
public final class AdRules {
    private AdRules() {}

    public static final String SPOTIFY = "com.spotify.music";
    public static final String SPOTIFY_LITE = "com.spotify.lite";
    public static final String DEEZER = "deezer.android.app";

    /** Clé standard Android qui vaut 1 pendant une pub (utilisée par Spotify). */
    public static final String METADATA_KEY_ADVERTISEMENT = "android.media.metadata.ADVERTISEMENT";

    private static final String[] AD_WORDS_RAW = {
        "Advertisement", "Advertising", "Sponsored message", "Sponsored session",
        "Publicité", "Publicités", "Message sponsorisé", "Annonce sponsorisée",
        "Werbung", "Anzeige", "Anuncio", "Anúncio", "Anunci", "Publicidad", "Publicidade",
        "Pubblicità", "Annuncio", "Advertentie", "Reclame", "Reclamă", "Reklama", "Reklam", "Reklame",
        "Annons", "Annonse", "Mainos", "Hirdetés", "Oglas", "Διαφήμιση", "Реклама", "Оголошення",
        "広告", "광고", "广告", "廣告", "إعلان", "פרסומת", "विज्ञापन", "Iklan", "Quảng cáo", "โฆษณา"
    };

    private static final String[] SEPARATORS = {" - ", " – ", " — ", " · ", " • ", " | ", ": "};

    private static final Set<String> AD_WORDS = new HashSet<>();

    static {
        for (String w : AD_WORDS_RAW) AD_WORDS.add(norm(w));
    }

    /** Minuscules, sans accents, sans espaces autour. */
    public static String norm(String s) {
        if (s == null) return "";
        s = s.trim();
        if (s.isEmpty()) return "";
        String d = Normalizer.normalize(s, Normalizer.Form.NFD).replaceAll("\\p{M}+", "");
        return Normalizer.normalize(d, Normalizer.Form.NFC).toLowerCase(Locale.ROOT);
    }

    /** "Publicité" (ou équivalent) seul, ou "Publicité · Marque". */
    public static boolean isAdLabel(String text) {
        String n = norm(text);
        if (n.isEmpty()) return false;
        if (AD_WORDS.contains(n)) return true;
        for (String sep : SEPARATORS) {
            int i = n.indexOf(sep);
            if (i > 0 && AD_WORDS.contains(n.substring(0, i).trim())) return true;
        }
        return false;
    }

    public static boolean isSpotify(String pkg) {
        return SPOTIFY.equals(pkg) || SPOTIFY_LITE.equals(pkg);
    }

    public static boolean isDeezer(String pkg) {
        return pkg != null && (pkg.equals(DEEZER) || pkg.startsWith("deezer."));
    }

    public static boolean isTarget(String pkg) {
        return isSpotify(pkg) || isDeezer(pkg);
    }

    /**
     * @param adFlag     valeur de METADATA_KEY_ADVERTISEMENT (0 si absente)
     * @param mediaId    identifiant du morceau ("spotify:track:..." ou "spotify:ad:...")
     * @param notifTexts titre, texte et sous-texte de la notification de lecture (peut être null)
     */
    public static boolean isAd(String pkg, long adFlag, String mediaId, String title, String artist,
                               String album, String[] notifTexts) {
        if (adFlag == 1) return true;
        if (mediaId != null && mediaId.toLowerCase(Locale.ROOT).startsWith("spotify:ad:")) return true;
        if (isAdLabel(title) || isAdLabel(artist)) return true;
        String t = norm(title), a = norm(artist);
        if (isSpotify(pkg)) {
            if (t.equals("spotify") || a.equals("spotify")) return true;
            if (a.equals("sponsored message") || a.equals("message sponsorise")) return true;
        } else if (isDeezer(pkg)) {
            if (isAdLabel(album)) return true;
            if (t.equals("deezer") || a.equals("deezer")) return true;
        }
        if (notifTexts != null) {
            for (int i = 0; i < notifTexts.length; i++) {
                String x = notifTexts[i];
                if (isAdLabel(x)) return true;
                // titre (0) et texte (1) de la notification = titre et artiste affichés
                if (i < 2 && isSpotify(pkg) && norm(x).equals("spotify")) return true;
            }
        }
        return false;
    }

    private static final String PLACEHOLDER_CHARS = "-‐‑‒–—―−·•._…";

    /** Champ vide, ou juste un tiret comme « — » : ce que Spotify affiche quand ce n'est pas un vrai morceau (pub). */
    public static boolean isPlaceholder(String s) {
        if (s == null) return true;
        for (int i = 0; i < s.length(); i++) {
            char c = s.charAt(i);
            if (Character.isWhitespace(c)) continue;
            if (PLACEHOLDER_CHARS.indexOf(c) < 0) return false;
        }
        return true;
    }

    /** Durée maximale d'une pub pour la règle "pas d'artiste" (les pubs durent 15 à 60 s). */
    public static final long MAX_AD_DURATION_MS = 65_000;

    /**
     * Indice PROBABLE de pub (à confirmer par un court délai, voir AdMuteService) :
     * - l'appli joue mais n'affiche ni titre ni artiste (« — » ou vide) : une vraie chanson en a toujours
     *   (sauf si la notification de lecture montre, elle, un titre ET un artiste : c'est alors une chanson) ;
     * - Spotify : pas d'artiste et une durée de pub (65 s maximum).
     * @param durationMs durée annoncée du morceau (0 si inconnue)
     * @param notifTexts titre et texte de la notification de lecture (peut être null)
     */
    public static boolean isLikelyAd(String pkg, String title, String artist, long durationMs, String[] notifTexts) {
        if (!isTarget(pkg)) return false;
        boolean notificationShowsSong = notifTexts != null && notifTexts.length >= 2
                && !isPlaceholder(notifTexts[0]) && !isPlaceholder(notifTexts[1]);
        if (isPlaceholder(title) && isPlaceholder(artist)) return !notificationShowsSong;
        return isSpotify(pkg) && isPlaceholder(artist)
                && durationMs > 0 && durationMs <= MAX_AD_DURATION_MS;
    }
}
