# Fiesta Lab — Index de reprise (Folder Structure v0.1)

Créé le 5 décembre 2026. Index de navigation, pas un deuxième journal ni une certification. Les fichiers d'origine restent les sources canoniques.

## Où commencer
| Besoin | Source de référence |
|---|---|
| Phase active, critères J01–J06, règles et exceptions | [ROADMAP-001](ROADMAP-001.md) |
| Mission active, dernier résultat, blocage et prochaine action | [M026 — Client et transport](M026-P1-client-transport.md) : lire les dernières entrées, puis remonter seulement si nécessaire |
| Provenance, divergences et identifiants FID | [M022 — Registre cumulatif de fidélité](M022-fidelity-register.md) ; compléter avec les rapports ultérieurs, sans interpréter les entrées historiques comme l'état actuel |
| Révisions des dépendances de référence | [upstream-lock.json](upstream-lock.json) |
| Architecture et performance | [ADR-001](ADR-001-architecture-performance.md), [M013](M013-performance-baseline.md), [validation M013](M013-performance-baseline-validation.md) |
| Rapports de mission et preuves de validation | [Dossier docs](./), [GitHub Actions](https://github.com/jeff97223/Fiesta-Lab/actions) |
| Code et tests actuels | [src](../src), [tests](../tests), [tools](../tools) |
| Préparation des données serveur en lecture seule | [FiestaLab.DataCheck](../src/FiestaLab.DataCheck), [workflow Windows](../.github/workflows/game-data-check.yml) |
| Composition du runtime et vérification RouN hors ligne | [FiestaLab.ServerHost](../src/FiestaLab.ServerHost), [contrôles isolés](../tests/FiestaLab.ServerHostChecks), [workflow Windows](../.github/workflows/server-host-build.yml) |
| Projet futur GM Studio : catalogue SHN, visuels et commandes GM (standby) | [GM-STUDIO-001](GM-STUDIO-001.md) |
| Vision futurs clients, lecture native et modernisation IA (standby) | [CLIENT-VISION-001](CLIENT-VISION-001.md) |
| Bibliothèque permanente privée (archives, journal, index de collecte) | [Google Drive](https://drive.google.com/drive/folders/1WklWARMGWPFyyFS6Hdlxp9umN6ULWFKm) ; vérifier l'accès et les métadonnées, ne pas publier les ressources privées |

## Repères techniques — consulter seulement selon le besoin
| Sujet | Rapports existants |
|---|---|
| Références amont et transport | M009-*, M026 |
| Noyau, transferts, données SHN, XP | M010-* |
| Monstres, ciblage, aggro, poursuite | M011-* |
| Combat, récompenses | M012-* |
| Veille des cartes et performance | M013-* |
| Population, respawn | M014-* |
| Persistance et catalogue monde | M015-* |
| Déplacements, portails, ressources NA2016 | M016-*, M017-* |
| Navigation, budgets, équité | M018-* à M021-* |
| Fidélité, audits de collecte | M022-* |
| Timings et impacts | M023-* à M025-* |

Ne pas relancer ces chantiers pour compléter l'index. Le détail reste dans les rapports existants. Le README racine contient un état historique ancien ; ne pas l'utiliser comme seul état courant.

## Repère initial de l'essai (non actualisé en continu)
À la lecture du rapport M026 le 5 décembre : P1 active ; vrai client NA2016 démarré, TCP local et contrôle de version observés ; J01/J02 non franchis de bout en bout. Dernier résultat consigné : réception Drive des distributions Astra (métadonnées, pas extraction), 71 contrôles World synthétiques validés, composition de 18 paquets Zone, CI de 75 contrôles attendus non confirmée dans cette entrée. Le rapport M026 et les journaux CI prévalent sur ce repère. PDB/Ghidra standby.

## Essai mesurable : trois prochaines missions P1 ordinaires
Aucune mission de test artificielle ou duplication du travail. Pour chaque prochaine mission, noter à la fin de son rapport :
- identifiant, contexte de départ (conversation neuve ou existante), résultat utile au critère P1 ;
- nombre de rappels/recadrages nécessaires du propriétaire, d'actions répétées sans justification, d'oublis importants constatés ;
- nombre d'accès aux sources nécessaires à la reprise, et durée de reprise uniquement si mesurable ; sinon N/D ;
- preuve et limites de validation, notamment client réel versus synthétique.

Comparer aux trois missions antérieures comparables uniquement si les données sont observables ; sinon indiquer N/D et utiliser l'essai comme première référence. Ne pas inventer de chiffres ni prétendre démontrer une causalité à partir de trois missions différentes. Critère pratique de conservation : reprise plus fiable, moins de rappels/répétitions, aucune régression de qualité ou de preuve, charge documentaire faible. Si l'index ajoute des doublons ou de la friction, le simplifier. Le propriétaire tranche après l'essai.

## Maintenance
AGENTS.md est le point d'entrée ; ROADMAP-001 est l'autorité ; la mission active est la source de l'état. Modifier ce fichier seulement quand les pointeurs changent. Toutes les corrections et résultats significatifs sont enregistrés dans les documents canoniques existants. Aucune modification du moteur, aucun changement de phase, aucun déplacement ou suppression d'archives dans cette mise en place.
