# Sonos Presence

Compagnon Windows pour afficher la musique Sonos dans Discord. (English: see README.md.) Version 1.3.0, .NET Framework 4.8, sans dépendance supplémentaire à installer sur ce PC.

## Utilisation

Lancer `SonosPresence.exe`. L'application peut rester dans la zone de notification près de l'horloge. Un double-clic sur son icône ouvre la fenêtre : à gauche, un aperçu de la fiche telle que tes amis la voient sur Discord (pochette, titre, artiste, album, progression, bouton, et la ligne sous ton pseudo) ; à droite, les réglages. L'infobulle de l'icône affiche le morceau en cours. Fermer la fenêtre la réduit dans cette zone ; pour arrêter le partage et fermer réellement le programme, clic droit sur l'icône → **Quitter et retirer l'activité**. Ce même clic droit affiche le morceau en cours et permet de couper le partage ou de changer de pièce sans ouvrir les réglages.

Les réglages permettent de choisir :

- La pièce à suivre, ou **Automatique** : le compagnon suit la dernière pièce qui a lancé une lecture, et la garde tant qu'elle reste active. Des pièces peuvent être ignorées en mode automatique (par exemple la TV du salon).
- La pièce, ou le groupe (« Chambre + Salon »), au survol de la petite icône sur la pochette Discord : 🔊 en lecture, 📻 pour une radio, ⏸ en pause.
- Le titre, l'artiste ou les deux pour la ligne sous le pseudo Discord.
- La conservation de la fiche en pause, avec pochette, icône ⏸ et « En pause » au survol, sans barre de progression.
- Les pochettes conservées en cache local, avec recherche d'une URL déjà publique pour Discord. Aucun envoi d'image.
- Le bouton « Écouter sur Apple Music / Spotify / Deezer » sur la fiche Discord, activé par défaut. Discord n'affiche ce bouton qu'aux autres, pas sur ton propre profil.
- Le démarrage avec Windows, désactivé par défaut.

Les réglages s'appliquent dès qu'on les change ; pour les champs texte, en quittant le champ ou avec Entrée. L'IP d'une enceinte peut être renseignée si la découverte ne fonctionne pas. Le bouton **Rechercher** relance la découverte. L'application essaie toutes les interfaces IPv4 actives, ce qui permet de découvrir le réseau local même lorsqu'un VPN est présent ; un VPN ou pare-feu peut néanmoins bloquer la communication.

Le compagnon récupère les informations sur les enceintes du réseau local plutôt que dans le texte de la fenêtre Sonos. La lecture affichée correspond à la pièce choisie dans le compagnon. Changer de pièce dans Sonos Windows ne change pas automatiquement le choix dans Sonos Presence. Sonos Windows n'a pas besoin de rester ouvert.

## Fonctionnement et limites

L'application utilise uniquement les lectures Sonos `GetZoneGroupState`, `GetTransportInfo`, `GetPositionInfo` et `GetMediaInfo` (nom des radios), un abonnement aux événements de lecture (`SUBSCRIBE` sur AVTransport), ainsi que le téléchargement de la pochette. Elle ne modifie ni le volume, ni la file d'attente, ni la lecture, ni les groupes.

Les pièces groupées sont suivies via leur coordinateur, et les satellites invisibles ne sont pas proposés comme pièces séparées. Les enceintes préviennent le compagnon à chaque lecture, pause ou changement de morceau : la fiche Discord suit presque instantanément. Pour recevoir ces notifications, le compagnon ouvre un petit port local ; au premier lancement, Windows peut demander d'autoriser Sonos Presence sur les réseaux privés. Sans cette autorisation, il revient à une lecture toutes les 2 secondes (5 secondes à l'arrêt). Avec les notifications, une vérification de secours a lieu toutes les 10 secondes (30 secondes à l'arrêt). La topologie est relue toutes les 30 secondes. Discord est mis à jour dès qu'une information change, puis attend au moins 4,5 secondes avant la commande suivante. Au changement de morceau, la fiche attend jusqu'à 3 secondes que la pochette publique soit trouvée, pour que titre et pochette arrivent ensemble. Quitter retire la fiche Discord avant de fermer. Le journal précédent est gardé dans `presence.old.log`.

La fiche utilise le type **Écoute**, le titre, l'artiste, l'album et les horodatages. L'album est transmis via `large_text` pour le rendu musical du client Discord. Pour les modes Titre et Artiste, l'en-tête reste « Sonos » ; pour Titre + artiste, Discord peut aussi reprendre le texte combiné dans cet en-tête. Les textes longs peuvent être tronqués par Discord.

Pour les radios, la durée peut être inconnue : aucune progression fictive n'est affichée. Le nom de la station s'affiche sur la ligne album, ou comme titre quand la station ne fournit pas le morceau. Les métadonnées radio sont prises en charge lorsqu'elles sont fournies par Sonos. Les sources TV/entrée ligne sans métadonnées musicales ne sont pas publiées comme un faux morceau. Une enceinte inaccessible retire l'activité et affiche une erreur dans le compagnon.

Discord desktop doit être ouvert et autoriser le partage des activités. La version navigateur seule ne suffit pas. Aucun token Discord, secret Sonos, mot de passe ou compte de développeur Sonos n'est utilisé.

## Pochettes

Les pochettes de Sonos sont souvent servies depuis une adresse privée. Elles sont téléchargées et conservées **uniquement sur ce PC** pour l'aperçu du compagnon. Discord ne peut pas accéder à ce cache local : pour son activité, le programme utilise donc une URL HTTPS déjà publique.

Si Sonos fournit directement une URL publique, elle est utilisée. Pour Spotify, la pochette publique est demandée à l'oEmbed public de Spotify à partir de l'identifiant du morceau ; pour Deezer, à l'API publique Deezer. Sinon, pour Apple Music, le programme extrait l'identifiant numérique du morceau et utilise l'API publique iTunes pour retrouver sa pochette. Le titre, l'artiste et l'album doivent correspondre. En dernier recours, il recherche un album avec le même artiste et le même nom, sans ignorer les mentions d'édition Deluxe ou remasterisée. Une correspondance manquante laisse la fiche Discord sans pochette ; elle n'est pas remplacée par une image approximative.

**Aucune image ni aucun audio n'est envoyé à Litterbox, TmpFiles ou un autre hébergeur.** Seuls l'identifiant public du morceau, ou l'artiste et le nom de l'album pour une recherche, sont envoyés à Spotify, Deezer ou Apple selon le service. Ils voient aussi l'adresse IP de la requête. Discord reçoit l'URL publique de la pochette et la télécharge pour son propre affichage.

Les images Sonos et les références publiques sont mises en cache dans `%LOCALAPPDATA%\SonosPresence\cache`. Les images sont réutilisées pendant sept jours, avec au plus 200 images Sonos conservées. Une recherche sans résultat est mise en cache dix minutes. Le journal ne contient ni titres des morceaux, ni liens de média avec paramètres de compte.

L'icône de pause utilise Twemoji de jdecked (CC-BY 4.0), via jsDelivr : https://github.com/jdecked/twemoji.

## Vérifications

- 38 contrôles Discord/pochette et 40 contrôles Sonos : métadonnées et caractères spéciaux, état de pause, arrêt, durée inconnue, radios, groupes, coordinateurs, satellites, XML, protocole IPC, erreurs, reconnexion, validation des URL, identifiants Apple, Spotify et Deezer, rejet d’une autre édition d’album, nom des radios, notifications Sonos, bouton et pièces au survol.

## Retrait

Quitter depuis l'icône près de l'horloge. Si le démarrage automatique a été activé, le décocher avant de quitter. Le dossier installé peut ensuite être supprimé.

## Références

- Implémentation de référence du protocole Sonos local : https://github.com/SoCo/SoCo
- Documentation officielle Sonos sur les informations de lecture : https://docs.sonos.com/docs/playback-on-sonos
- IPC Discord : https://github.com/discord/discord-api-docs/blob/main/developers/topics/rpc.mdx
- API publique Apple : https://developer.apple.com/library/archive/documentation/AudioVideo/Conceptual/iTuneSearchAPI/Searching.html

Les sources sont dans `src/`, avec le script `build.ps1` à la racine. Le protocole de lecture Sonos local est distinct de l'API cloud officielle Sonos et sa disponibilité peut évoluer avec le firmware.
