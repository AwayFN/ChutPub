// ChutPub - règles de détection des publicités (Spotify / Deezer).
// Ce fichier ne dépend de rien : il est testé par windows/tests/Tests.cs.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ChutPub
{
    public enum Player { Spotify, Deezer }

    public static class AdRules
    {
        // Mots utilisés par les applis de musique comme "titre" d'une pub, dans de nombreuses langues.
        // On compare le champ ENTIER (ou le début du champ suivi d'un séparateur), jamais un simple
        // "contient", pour ne pas couper une vraie chanson qui contiendrait ces lettres.
        static readonly string[] AdWordsRaw = {
            "Advertisement", "Advertising", "Sponsored message", "Sponsored session",
            "Publicité", "Publicités", "Message sponsorisé", "Annonce sponsorisée",
            "Werbung", "Anzeige", "Anuncio", "Anúncio", "Anunci", "Publicidad", "Publicidade",
            "Pubblicità", "Annuncio", "Advertentie", "Reclame", "Reclamă", "Reklama", "Reklam", "Reklame",
            "Annons", "Annonse", "Mainos", "Hirdetés", "Oglas", "Διαφήμιση", "Реклама", "Оголошення",
            "広告", "광고", "广告", "廣告", "إعلان", "פרסומת", "विज्ञापन", "Iklan", "Quảng cáo", "โฆษณา"
        };

        static readonly string[] Separators = { " - ", " – ", " — ", " · ", " • ", " | ", ": " };

        static readonly HashSet<string> AdWords = BuildAdWords();

        static HashSet<string> BuildAdWords()
        {
            var set = new HashSet<string>();
            foreach (string w in AdWordsRaw) set.Add(Norm(w));
            return set;
        }

        /// <summary>Minuscules, sans accents, sans espaces autour.</summary>
        public static string Norm(string s)
        {
            if (s == null) return "";
            s = s.Trim();
            if (s.Length == 0) return "";
            string d = s.Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(d.Length);
            foreach (char c in d)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
            }
            return sb.ToString().Normalize(NormalizationForm.FormC).ToLowerInvariant();
        }

        /// <summary>Vrai si le texte est "Publicité" (ou équivalent) seul, ou "Publicité · Marque".</summary>
        public static bool IsAdLabel(string text)
        {
            string n = Norm(text);
            if (n.Length == 0) return false;
            if (AdWords.Contains(n)) return true;
            foreach (string sep in Separators)
            {
                int i = n.IndexOf(sep, StringComparison.Ordinal);
                if (i > 0 && AdWords.Contains(n.Substring(0, i).Trim())) return true;
            }
            return false;
        }

        /// <summary>Pub Spotify d'après les infos média de Windows (titre / artiste).</summary>
        public static bool IsSpotifyAdMedia(string title, string artist)
        {
            if (IsAdLabel(title) || IsAdLabel(artist)) return true;
            string t = Norm(title), a = Norm(artist);
            // Pendant une pub, Spotify affiche souvent "Spotify" comme titre ou comme artiste.
            if (t == "spotify" || a == "spotify") return true;
            if (a == "sponsored message" || a == "message sponsorise") return true;
            return false;
        }

        /// <summary>Le titre de la fenêtre Spotify annonce clairement une pub ("Advertisement", "Publicité"...).</summary>
        public static bool IsSpotifyAdWindowLabel(string windowTitle)
        {
            return IsAdLabel(windowTitle);
        }

        /// <summary>La fenêtre Spotify s'appelle juste "Spotify" : c'est une pub SI de l'audio joue.</summary>
        public static bool IsSpotifyBareWindowTitle(string windowTitle)
        {
            return Norm(windowTitle) == "spotify";
        }

        /// <summary>Pub Deezer d'après les infos média (titre / artiste / album).</summary>
        public static bool IsDeezerAdMedia(string title, string artist, string album)
        {
            if (IsAdLabel(title) || IsAdLabel(artist) || IsAdLabel(album)) return true;
            string t = Norm(title), a = Norm(artist);
            if (t == "deezer" || a == "deezer") return true;
            return false;
        }

        /// <summary>Identifiant d'une pub (sert à ne pas recouper une pub que l'utilisateur a voulu entendre).</summary>
        public static string AdKey(Player p, string title, string artist)
        {
            return p + "|" + Norm(title) + "|" + Norm(artist);
        }

        const string PlaceholderChars = "-‐‑‒–—―−·•._…";

        /// <summary>Champ vide, ou juste un tiret comme « — » : ce que Spotify affiche quand il n'y a pas de vrai morceau (pub).</summary>
        public static bool IsPlaceholder(string s)
        {
            if (s == null) return true;
            foreach (char c in s)
            {
                if (char.IsWhiteSpace(c)) continue;
                if (PlaceholderChars.IndexOf(c) < 0) return false;
            }
            return true;
        }

        /// <summary>Fenêtre Spotify qui ne montre aucun morceau : "Spotify", "Spotify Free", "Spotify Premium", « — » ou vide.</summary>
        public static bool IsSpotifyIdleWindowTitle(string windowTitle)
        {
            string n = Norm(windowTitle);
            return n == "spotify" || n == "spotify free" || n == "spotify premium" || IsPlaceholder(windowTitle);
        }

        /// <summary>Titre de fenêtre Spotify d'une chanson : "Artiste - Titre" (deux vraies parties).</summary>
        public static bool IsSongWindowTitle(string windowTitle)
        {
            if (windowTitle == null) return false;
            int i = windowTitle.IndexOf(" - ", StringComparison.Ordinal);
            if (i <= 0) return false;
            return !IsPlaceholder(windowTitle.Substring(0, i)) && !IsPlaceholder(windowTitle.Substring(i + 3))
                && !IsSpotifyAdWindowLabel(windowTitle);
        }
    }

    /// <summary>
    /// Décide si Spotify ou Deezer passe une pub, à partir de ce que Windows montre.
    /// - Indices sûrs (pub tout de suite) : "Advertisement", "Publicité"... dans le titre, l'artiste ou la fenêtre.
    /// - Indices probables (pub s'ils durent un court instant) : l'appli joue mais n'affiche ni titre ni artiste
    ///   (par exemple « — »), ou la fenêtre Spotify ne montre aucun morceau alors que du son sort.
    ///   Une vraie chanson a toujours un titre et un artiste ; le court délai évite de confondre avec
    ///   le passage d'une chanson à la suivante. Une fois la pub repérée, ces indices suffisent sans délai.
    /// Ne dépend de rien : testé par windows/tests/Tests.cs.
    /// </summary>
    public sealed class AdDetector
    {
        public static readonly TimeSpan SpotifyEmptyDelay = TimeSpan.FromMilliseconds(500);
        public static readonly TimeSpan DeezerEmptyDelay = TimeSpan.FromMilliseconds(1000);
        public static readonly TimeSpan IdleWindowDelay = TimeSpan.FromSeconds(1);

        readonly Player player;
        DateTime emptySince = DateTime.MinValue, idleSince = DateTime.MinValue;
        bool lastAd;

        /// <summary>Pourquoi c'est une pub (pour le journal), vide sinon.</summary>
        public string Reason = "";

        public AdDetector(Player player) { this.player = player; }

        /// <param name="media">Windows donne les infos média de l'appli (titre, artiste, lecture)</param>
        /// <param name="window">titre de la fenêtre Spotify (null si inconnu ; ignoré pour Deezer)</param>
        /// <param name="playing">l'appli est en lecture (ou du son en sort)</param>
        public bool Update(DateTime now, bool media, string title, string artist, string album, string window, bool playing)
        {
            Reason = "";
            bool strong;
            if (player == Player.Spotify)
            {
                strong = (media && AdRules.IsSpotifyAdMedia(title, artist)) || (window != null && AdRules.IsSpotifyAdWindowLabel(window));
            }
            else
            {
                strong = media && AdRules.IsDeezerAdMedia(title, artist, album);
                window = null;
            }

            // Sécurité : si la fenêtre Spotify affiche "Artiste - Titre", c'est une chanson, même sans infos média.
            bool emptyMedia = media && AdRules.IsPlaceholder(title) && AdRules.IsPlaceholder(artist)
                && !(window != null && AdRules.IsSongWindowTitle(window));
            bool songShown = media && !AdRules.IsPlaceholder(title) && !AdRules.IsPlaceholder(artist);
            bool idleWindow = playing && window != null &&
                (AdRules.IsSpotifyBareWindowTitle(window) || (!songShown && AdRules.IsSpotifyIdleWindowTitle(window)));

            if (emptyMedia) { if (emptySince == DateTime.MinValue) emptySince = now; }
            else emptySince = DateTime.MinValue;
            if (idleWindow) { if (idleSince == DateTime.MinValue) idleSince = now; }
            else idleSince = DateTime.MinValue;

            TimeSpan emptyDelay = player == Player.Spotify ? SpotifyEmptyDelay : DeezerEmptyDelay;
            bool emptyConfirmed = emptyMedia && (lastAd || now - emptySince >= emptyDelay);
            bool idleConfirmed = idleWindow && (lastAd || now - idleSince >= IdleWindowDelay);

            if (strong) Reason = "mot « pub » affiché";
            else if (emptyConfirmed) Reason = "aucun titre ni artiste";
            else if (idleConfirmed) Reason = "fenêtre sans morceau";

            lastAd = strong || emptyConfirmed || idleConfirmed;
            return lastAd;
        }
    }
}
