# Fiesta Lab — Essais client P1 (J01–J06)

Le build et les diagnostics hors ligne ne remplacent pas une session réelle. Utiliser uniquement le client NA2016 et les données de serveur déjà validés localement, avec la configuration d'admission autorisée existante. Ne pas modifier les protections ni remplacer les données par les fixtures CI.

## Préparation
- Extraire le paquet dans un dossier distinct ; conserver BUILD.txt et les VALIDATION*.txt.
- Arrêter l'ancien serveur et sauvegarder le dossier save ainsi que la configuration locale avant remplacement. Ne pas supprimer les anciennes sauvegardes.
- Depuis PowerShell dans le dossier du nouvel exécutable, lancer :
```powershell
.\FiestaLab.ServerHost.exe --check-play-data "C:\chemin\9Data\Shine"
```
- Remplacer le chemin par celui de l'installation serveur. Le diagnostic utilise un dossier de sauvegarde temporaire, pas les personnages existants. Vérifier les cartes préparées, les exclusions et les erreurs. Puis, avec les paramètres locaux déjà fonctionnels :
```powershell
.\FiestaLab.ServerHost.exe --play "C:\chemin\9Data\Shine"
```
- Réutiliser la configuration d'admission autorisée ; sans elle le serveur refuse l'entrée. Ne pas exposer les listeners locaux à Internet.

## Parcours de validation
| Critère | Action sur le client | Résultat attendu / preuve |
|---|---|---|
| J01 | Connexion, monde, création ou sélection d'un personnage de test | Entrée stable ; identité et commit notés |
| J02 | Marche/course, ciblage, portail Roumen → forêt puis retour | Aucun décrochage ; carte/position et entités cohérentes |
| J03 | Attaque normale sur monstre accessible, dégâts reçus, mort et résurrection | HP et états cohérents ; respawn ; aucune duplication |
| J04 | XP, ramassage, équipement/déséquipement, compétence, points libres, achat/vente, potion et pierre HP/SP | Quantités, argent et ressources cohérents ; cooldowns observés |
| J05 | Déconnexion/reconnexion après progression et changement de carte | Inventaire, équipement, XP, points, pierres, argent et destination conservés |
| J06 | Refaire le parcours et signaler toute erreur | Commit, étape, action, résultat attendu/réel, extrait du journal sans secret |

Tester d'abord RouN/RouCos01 ; RouCos02 et Echo Cave sont une extension optionnelle selon les fichiers disponibles. Les ressources récoltables, familles et certains monstres magiques restent exclus ; les systèmes avancés ne sont pas déclarés opérationnels. Les tests de portails démarrent au portail, pas après un trajet réel. Les animations multi-joueurs et la fidélité complète restent à confirmer.

Ne pas publier mot de passe, données privées ou jetons. En cas d'échec, conserver le premier journal utile et arrêter le scénario concerné, sans supprimer les sauvegardes. Une réussite ne déclenche pas automatiquement la phase P2 : décision explicite du propriétaire après preuve J01–J06.
