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
    }
}
