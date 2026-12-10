# ChutPub 🔇

**Coupe automatiquement le son pendant les pubs Spotify et Deezer, puis le remet doucement à ton niveau.**
Pour PC Windows et téléphone Android. Gratuit, sans compte, rien n'est envoyé sur Internet.

## ⬇️ Télécharger (1 clic)

[![Télécharger pour Windows](https://img.shields.io/badge/T%C3%A9l%C3%A9charger-Windows-6C4CFF?style=for-the-badge&logo=windows&logoColor=white)](https://github.com/AwayFN/ChutPub/releases/latest/download/ChutPub-Windows.exe)
&nbsp;
[![Télécharger pour Android](https://img.shields.io/badge/T%C3%A9l%C3%A9charger-Android-3DDC84?style=for-the-badge&logo=android&logoColor=white)](https://github.com/AwayFN/ChutPub/releases/latest/download/ChutPub-Android.apk)

---

## 💻 Windows : installation

1. Clique sur **Télécharger Windows** ci-dessus.
2. Double-clique sur `ChutPub-Windows.exe`. Rien d'autre à installer.
3. Windows peut afficher **« Windows a protégé votre ordinateur »** : c'est normal pour une petite appli gratuite sans certificat payant.
   Clique sur **Informations complémentaires** puis **Exécuter quand même**.
4. La **fenêtre de ChutPub** s'ouvre. Elle montre en direct ce qu'il fait :
   « Actif : Spotify surveillé », « Pub en cours : son de Spotify coupé », « Fin de la pub : le son remonte »,
   et le nombre de pubs coupées.
5. ChutPub coupe les pubs **tant que sa fenêtre est ouverte ou réduite** (bouton **—** en haut à droite) :
   tu peux la réduire et écouter ta musique tranquille.
6. **Fermer la fenêtre (✕) arrête complètement ChutPub** : il ne fait plus rien, et ne se relance pas tout seul,
   jusqu'à ce que tu le rouvres (double-clic sur `ChutPub-Windows.exe`).

**Pour le voir travailler** : à chaque pub coupée, une petite alerte « Pub coupée sur Spotify » apparaît en bas à droite de l'écran
(jamais pendant un jeu ou une vidéo en plein écran), et l'icône de ChutPub (barre des tâches et près de l'horloge) devient **rouge** pendant la pub.

Dans la fenêtre (ou **clic droit sur l'icône** près de l'horloge) tu peux : mettre en pause la coupure, choisir la vitesse de remontée du son,
couper les alertes, voir le journal, ou quitter. La case **Lancer ChutPub au démarrage de Windows** est décochée au départ :
coche-la seulement si tu veux qu'il s'ouvre tout seul (réduit) quand tu allumes le PC.

> Marche avec l'appli **Spotify** et l'appli **Deezer** pour Windows (version classique ou Microsoft Store).
> Les lecteurs dans un navigateur (open.spotify.com, deezer.com) ne sont pas gérés exprès : couper le navigateur couperait aussi tes autres onglets.

## 📱 Android : installation

1. Sur ton téléphone, ouvre cette page et touche **Télécharger Android**.
2. Ouvre le fichier `ChutPub-Android.apk`. Android demande d'**autoriser l'installation depuis cette source** (ton navigateur) : accepte.

   > ⚠️ **Tu vois « Appli bloquée pour protéger votre appareil », avec juste un bouton OK ?** C'est normal.
   > Dans certains pays, Google bloque **toute** appli téléchargée depuis un navigateur si elle demande l'accès aux notifications.
   > ChutPub en a besoin pour voir ce que joue Spotify / Deezer (rien n'est lu d'autre, rien n'est envoyé sur Internet). Pour l'installer :
   >
   > 1. Ouvre le **Play Store** → touche ta **photo de profil** (en haut à droite) → **Play Protect** → **⚙️** (en haut à droite).
   > 2. Désactive **Analyser les applis avec Play Protect**, puis confirme.
   > 3. Rouvre `ChutPub-Android.apk` (dans tes **Téléchargements**) et touche **Installer**.
   > 4. Retourne dans Play Protect → ⚙️ et **réactive** l'analyse.
   >
   > Si l'avertissement propose **Plus de détails → Installer quand même**, utilise simplement ce bouton.
3. Ouvre **ChutPub** et touche **Autoriser l'accès** (étape 1), puis active ChutPub dans la liste.
   - Sur Android 13 et plus, si c'est grisé (« paramètre restreint ») : l'appli t'explique quoi faire en 3 touches
     (Infos de l'appli → ⋮ → **Autoriser les paramètres restreints**).
4. (Conseillé) Touche **Ne pas limiter ChutPub** (étape 2) pour que le téléphone ne l'arrête pas.
5. Accepte quand le téléphone demande d'**autoriser les notifications** (étape 3) : c'est pour la notification d'état.
6. Terminé : tu peux quitter l'écran de ChutPub (même le balayer des applis récentes), il continue de marcher en arrière-plan,
   même après un redémarrage.

**Pour le voir travailler** : une petite notification (sans son) reste dans le volet du téléphone :
« ChutPub actif · 3 pubs coupées aujourd'hui », puis « 🔇 Pub coupée (Spotify) » pendant une pub.
Tu peux la masquer dans l'appli.

**Pour l'arrêter complètement** : touche **Arrêter ChutPub** dans la notification ou dans l'appli (partie « En direct »).
Le son est rendu tout de suite, puis ChutPub ne fait plus rien (même après un redémarrage du téléphone)
jusqu'à ce que tu **rouvres l'appli** : il se relance alors tout seul.

Le bouton **Tester** coupe le son 2 secondes puis le fait remonter : pratique pour vérifier que tout marche.

---

## ⚙️ Comment ça marche

ChutPub regarde en permanence ce que joue Spotify / Deezer (titre, artiste, indicateurs de pub).
Il reconnaît une pub quand :

- le titre, l'artiste ou la notification affichent « Publicité », « Advertisement » (ou l'équivalent dans une autre langue) ;
- l'artiste affiché est « Spotify » ou « Deezer », ou l'identifiant du morceau est celui d'une pub ;
- l'appli joue **sans titre ni artiste** (Spotify n'affiche qu'un tiret « — » pendant ses pubs sur PC).
  Une vraie chanson a toujours un titre et un artiste. Cet indice doit durer une demi-seconde, pour ne pas confondre avec un changement de morceau.

Quand c'est une pub :

| | Windows | Android |
|---|---|---|
| Ce qui est coupé | **Uniquement** le volume de Spotify / Deezer dans le mélangeur Windows | Le son « média » du téléphone, seulement pendant la pub |
| Tes autres sons (Discord, WhatsApp, YouTube, jeux, notifications) | Jamais coupés | Rendus **tout de suite** si un autre son démarre |
| Appels, sonnerie, alarmes, notifications | Jamais coupés | Jamais coupés (ce sont d'autres canaux) |
| Fin de la pub | Le son remonte doucement (1,5 / 3 / 6 s) jusqu'au niveau d'avant | Pareil |

### Les cas pièges qui sont gérés

- **Vocal d'un ami, vidéo, GPS pendant une pub** : sur PC rien n'est touché ; sur Android le son revient immédiatement.
- **Une appli qui garde un lecteur audio ouvert en silence** (fréquent sur Android) : elle n'empêche plus la coupure. Seuls les sons qui **démarrent pendant la pub** font revenir le son.
- **Tu touches au volume pendant une pub** : ChutPub te laisse faire et ne recoupe pas cette pub.
- **Tu mets en pause pendant une pub** : sur Android le son revient (rien ne joue de toute façon).
- **Plusieurs pubs à la suite** : reste coupé, puis remonte une seule fois à la fin.
- **Nouvelle pub pendant que le son remonte** : recoupé tout de suite, puis remonte au **bon** niveau (pas au niveau intermédiaire).
- **Tu branches un casque ou du Bluetooth pendant une pub** : chaque sortie garde son propre volume.
- **Spotify fermé pendant une pub**, **ChutPub fermé brutalement** ou **PC/téléphone éteint pendant une pub** :
  le volume est noté dans un fichier de sécurité et remis comme avant au prochain lancement.
- **« Pub » anormalement longue (plus de 5 min)** : sécurité, le son est rendu.
- **Une chanson qui s'appelle « Pub » ou contient « Spotify »** : pas coupée (on compare des champs entiers, pas des bouts de mots).
- **Spotify Connect / Chromecast** (le son sort d'un autre appareil) : rien n'est coupé sur le téléphone.

### Limites honnêtes

- Spotify et Deezer peuvent changer leur façon d'afficher les pubs. Si une pub passe sans être coupée,
  ouvre le **journal** (bouton « Voir le journal » dans la fenêtre sur PC, en bas de l'écran sur Android) : il note exactement
  ce que Spotify / Deezer affichent. Ouvre une *issue* avec ces lignes.
- La détection Spotify est la mieux testée. Celle de Deezer utilise les mêmes indices (titre « Publicité », artiste « Deezer », aucun titre...).
- Sur Android, si le journal dit « un autre son joue » alors que rien d'autre ne joue, désactive « Ne jamais couper les autres sons ».
- ChutPub **coupe le son** des pubs, il ne les bloque pas : Spotify / Deezer continuent de les diffuser.

## 🔄 Mises à jour

- **Windows** : télécharge la nouvelle version et lance-la : elle ferme l'ancienne et prend sa place toute seule.
  Tu peux ensuite supprimer l'ancien fichier `.exe`.
  Depuis la version 1.2, ChutPub ne se lance plus tout seul avec Windows (les anciennes versions le faisaient) :
  coche la case dans la fenêtre si tu le veux.
- **Android** : refais l'étape Play Protect ci-dessus si le blocage réapparaît.
  Si l'installation de la nouvelle version est refusée, désinstalle l'ancienne d'abord
  (chaque version est signée automatiquement par GitHub). Le propriétaire du dépôt peut ajouter une clé fixe
  (secrets `ANDROID_KEYSTORE_BASE64`, `ANDROID_KEYSTORE_PASSWORD`, `ANDROID_KEY_ALIAS`) pour que les mises à jour s'installent par-dessus.

## 🛠️ Pour les curieux

- `windows/` : appli Windows en C#, compilée avec le compilateur fourni avec Windows (`windows/build.ps1`). Aucune dépendance.
- `android/` : appli Android en Java, sans bibliothèque externe.
- Les deux contiennent des tests automatiques de la logique (détection, coupure, remontée, cas pièges),
  lancés par GitHub à chaque modification. Les fichiers `.exe` et `.apk` sont fabriqués par GitHub (onglet *Actions*).

Licence MIT.
