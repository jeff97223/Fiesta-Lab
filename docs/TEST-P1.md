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

## Essai à deux clients — acteurs par carte

Le moteur --play accepte des connexions TCP indépendantes ; chaque carte préparée avance à 10 Hz même vide. Pour deux comptes légitimes distincts, créer hors dépôt et protéger un fichier JSON local avec des IDs positifs et uniques, noms uniques et la valeur ASCII exacte du champ mot de passe attendu par le vérificateur de laboratoire existant. Ne pas utiliser les valeurs d'exemple comme véritables secrets :

```json
[
  {"Id":1,"Name":"compteA","Password":"REMPLACER_PAR_VALEUR_A"},
  {"Id":2,"Name":"compteB","Password":"REMPLACER_PAR_VALEUR_B"}
]
```

```powershell
$env:FIESTALAB_TEST_ACCOUNTS = "C:\chemin-prive\comptes-test.json"
```

Conserver des IDs cohérents avec les personnages existants. Un fichier invalide est refusé ; sans cette variable, le compte laboratoire historique reste disponible sous les mêmes contrôles externes qu'avant. Ce fichier n'est pas un système de gestion de comptes de production.

Le fournisseur Login externe reste obligatoire. Pour plusieurs réservations Zone simultanées, le fournisseur externe Zone doit implémenter `IRoutedZoneAdmissionProvider` (extension de `IZoneAdmissionProvider`, voir `src/FiestaLab.WorldManager/ZoneAdmission.cs`). `AuthenticateRoutedAsync` authentifie indépendamment le socket et renvoie `RoutedZoneAdmission` avec l'identité vérifiée (compte, monde, personnage, carte) et le transport déjà authentifié, sans consommer la requête map-login qui suit. Le serveur vérifie ensuite la réservation exacte et les validations Zone existantes. Un fournisseur ancien reste utilisable quand une seule réservation attend ; en présence de plusieurs réservations en attente le serveur ne devine jamais l'identité. Ne pas substituer une fixture de test ou une authentification fondée sur des champs non vérifiés. Le plugin réel de l'opérateur n'est pas fourni par ce build.

Après connexion des deux clients : vérifier l'apparition mutuelle, déplacement et arrêt visibles, combat public sans modification des ressources de l'observateur, départ du premier (disparition), continuité du second, sauvegardes et reconnexion indépendantes. Le scénario TCP synthétique CI vérifie ces échanges au niveau du serveur et ne constitue pas un essai du vrai client.
