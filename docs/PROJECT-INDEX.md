# Fiesta Lab — Index des références

| Besoin | Source |
|---|---|
| Règles de travail | [AGENTS](../AGENTS.md) |
| État courant | [STATUS](STATUS.md) |
| Objectifs et phases | [ROADMAP-001](ROADMAP-001.md) |
| Architecture et plateformes | [ADR-001](ADR-001-architecture-performance.md) |
| Mission active / preuves réseau | [M026](M026-P1-client-transport.md) |
| Fidélité, identifiants FID | [M022](M022-fidelity-register.md) |
| Dépendances épinglées | [upstream-lock.json](upstream-lock.json) |
| Code, contrôles, outils, CI | [src](../src), [tests](../tests), [tools](../tools), [workflows](../.github/workflows), [Actions](https://github.com/jeff97223/Fiesta-Lab/actions) |
| Préparation des données | [DataCheck](../src/FiestaLab.DataCheck), [build Windows](../.github/workflows/game-data-check.yml) |
| Hôte assemblé | [ServerHost](../src/FiestaLab.ServerHost), [contrôles](../tests/FiestaLab.ServerHostChecks), [build Windows](../.github/workflows/server-host-build.yml) |
| Projets différés | [GM Studio](GM-STUDIO-001.md), [Vision client](CLIENT-VISION-001.md) |

## Historique technique
M009 amonts ; M010 noyau, transferts, données, XP ; M011 IA ; M012 combat ; M013 performances/veille ; M014 population/respawn ; M015 persistance ; M016–M021 cartes, portails, navigation ; M022 collecte et fidélité ; M023–M025 timings et impacts. Rapports et validations conservés dans [docs](./).

Bibliothèque originale privée : utiliser les références autorisées du projet ChatGPT. Les localisateurs historiques restent dans [l'index avant consolidation](https://github.com/jeff97223/Fiesta-Lab/blob/88ca73a721762e5e60e03bb20a407ca0560668c0/docs/PROJECT-INDEX.md) et [l'ancienne feuille de route](https://github.com/jeff97223/Fiesta-Lab/blob/88ca73a721762e5e60e03bb20a407ca0560668c0/docs/ROADMAP-001.md). Les exports Zone.h/c sont ceux de notre Zone NA2016 (origine confirmée par le propriétaire le 9 décembre ; empreinte/build à vérifier si nécessaire). Aucun déplacement d'archive.

## Bibliothèque privée Google Drive
[Racine Fiesta Lab](https://drive.google.com/drive/folders/1WklWARMGWPFyyFS6Hdlxp9umN6ULWFKm) — classement vérifié le 14 décembre 2026. Utiliser les identifiants Drive, stables lors des déplacements observés, et les dossiers ciblés ; ne pas parcourir toute la bibliothèque par défaut.

| Catégorie | Dossier |
|---|---|
| 01 — Références officielles du jeu | [NA2016, CN2012, TW2008, Fiesta_Files](https://drive.google.com/drive/folders/1vMIyCSyj4P7QgIs0mpuOxhHvSIPzZQew) |
| 02 — Décompilations et reverse engineering | [C/H, index natif, archives RE](https://drive.google.com/drive/folders/1DrqNcaTuIMfmvVup7ef-j69tzpvk1xda) |
| 03 — Émulateurs et projets externes | [Astra, Shine Engine, Estrella, Zepheus, DragonFiesta](https://drive.google.com/drive/folders/10bdTk7SwzwJx0z-J4I9HIRDHEXkMASJp) |
| 04 — Données et catalogues | [Exports SHN](https://drive.google.com/drive/folders/1gb0nOaM0egPxwpOSIGRl3S41Z-PDULo1) |
| 05 — Outils techniques | [SHN Editor, Launchers, Shine Tools, utilitaires, scripts](https://drive.google.com/drive/folders/1NPHhXA7P-as7K2-Ycj6wd0P3S6ksHSvt) |
| 06 — Documentation et analyses | [Audits, documentation du jeu, protocole, registres](https://drive.google.com/drive/folders/1UmR5D0wZ7GrCq5emsnVoNBsxwnhzc-T_) |
| 07 — Développement Fiesta Lab | [Versions, livraisons, tests et validations](https://drive.google.com/drive/folders/1SP2TDnPamDU1O1PG1S1CJzxhmdodvzvx) |
| 08 — Archives historiques | [Collectes, missions, journaux, sauvegardes](https://drive.google.com/drive/folders/11CZURfTBZ2Id7sr-IrQ9CnIL3C4wCZ_r) |

### Données SHN (04)
[NA2016_SHN_Exports](https://drive.google.com/drive/folders/101PI_avv-PChTF6_1V4H02WlTRlAlD_M) : [Catalogue actuel](https://drive.google.com/drive/folders/1whIpwSBRbPAFhRAugbVQ1h9t7aLzhsMq) ([v13.3](https://drive.google.com/file/d/1l8GJPaISs7Mpcpl1GWcq-ahJyaU7fnn1/view)), [Exports CSV](https://drive.google.com/drive/folders/15gR98F61i3x7Sstk41QtxxW_-WNSr868) (28), [Audits](https://drive.google.com/drive/folders/117KXkGYaa1h7owynEuOEBte49cfgnVCa) (1), [Versions précédentes](https://drive.google.com/drive/folders/1WycvWjaNUdr2XF-mqIvuVjzdaqY10j9s) (16). Les 46 fichiers ont été retrouvés après déplacement ; leurs identifiants sont conservés. Le propriétaire a supprimé l'ancien dossier de captures d'écran, devenu inutile. Contrôle du classement, pas nouvel audit d'intégrité des contenus.

## Accès ciblé aux décompilations NA2016
Les originaux C/H restent dans la bibliothèque privée ; ne pas charger leur intégralité dans le contexte. Si montés localement, rechercher par nom de symbole avec rg ou un script, puis lire uniquement les plages utiles. Sinon utiliser la recherche exacte dans le fichier, puis lecture ciblée. Les localisateurs ci-dessous concernent les exports actuellement disponibles ; vérifier le symbole si les lignes divergent.

| Sujet | Client Fiesta2.bin | Zone | WorldManager |
|---|---|---|---|
| SHN : chiffrement | .c:658943 | .c:446653 | .c:71129 |
| SHN : lecture | .c:659014 | .c:447132 | .c:71264 |
| SHN : lecture versionnée | .c:659177 | .c:447295 | .c:71427 |
| SHN : types / modes | .h:2612–2650 | rechercher TYPE_LIST | .h:2027–2065 |
| SHN : HEAD / FIELD | .h:2657–2674 | .h:250401 (HEAD) | .h:2098–2121 |

Catalogue SQLite et exports historiques : [NA2016_SHN_Exports](https://drive.google.com/drive/folders/101PI_avv-PChTF6_1V4H02WlTRlAlD_M). Rechercher les données de jeu dans ce catalogue avant les décompilations. Pour les sources privées, respecter les autorisations existantes ; ne pas republier les fichiers originaux ni les index complets de symboles dans GitHub. Les localisateurs sont des aides de recherche, pas une validation des comportements.

### Index de symboles C/H (Drive privé)
[Index fiesta_native_index.tsv](https://drive.google.com/file/d/1YLc-CE7x2urdAwDR3ayi_oTFVm8XSN0B/view) — 9 770 313 octets, 87 449 entrées hors en-tête, colonnes `file`, `line`, `kind`, `symbol`. SHA-256 : `e3dbd68a6d3f1cadc80a437a1b5ddcf218bf9a7bb6ad5361728902ac742c81d8`. Accès Drive, récupération locale, empreinte et recherche `CDataReader::Read` vérifiés le 14 décembre 2026. Télécharger via le connecteur Drive, rechercher localement dans le TSV (ex. `grep -F 'CDataReader::Read(' fiesta_native_index.tsv`), puis ouvrir seulement les plages correspondantes du C/H original. Ne pas injecter tout le TSV dans la conversation. Index de signatures et déclarations, non exhaustif ; vérifier les références sur le code original. Conserver les originaux et leurs accès privés ; aucun changement de partage.

### Localisateurs Drive des originaux C/H
[Dossier de référence](https://drive.google.com/drive/folders/1GIjbjIYxOsCAiyNWHaCykZOYCVdRbTe0). Les huit fichiers indexés correspondent exactement aux exemplaires locaux (SHA-256 comparés le 14 décembre 2026). Le téléchargement brut de Zone.h (137 938 805 octets), son empreinte et la lecture ciblée de HEAD à la ligne 250401 ont également été vérifiés. Les autres fichiers sont accessibles en métadonnées ; leur téléchargement complet n'a pas été retesté lors de cette vérification. Login n'est pas encore inclus dans le TSV.

| Fichier | Lien direct Drive | Octets | SHA-256 vérifié |
|---|---|---:|---|
| Fiesta2.bin.c | [Fichier](https://drive.google.com/file/d/1GhuOm3MvCusOR2xktWUmZAjQ8XW_1JH7/view) | 37438623 | `06dd15d67f90ef47b2503df994ac30f3d27ab30de00bb21e27a57cb3f6ff017a` |
| Fiesta2.bin.h | [Fichier](https://drive.google.com/file/d/1z5bObIMfXXhZrkweml-APMBlXNbd9SZw/view) | 20260804 | `9cc2ab7b1f50a7311b444c35a676e71cbcd48ed5f297c2df9c69314cfbd2744a` |
| Zone.c | [Fichier](https://drive.google.com/file/d/1qVtPJc_RyxouUQrvHFvFdd8l8HBHiRw1/view) | 20978772 | `ddffae6e3705f14369b6ad2f1caa7f0fc7b65016408a9c0d1522150216cc41f3` |
| Zone.h | [Fichier](https://drive.google.com/file/d/1yT-QBj4MTy0dR-QqJxjHlw_WLasXJ03d/view) | 137938805 | `d8fb677b90871cbd16fca6f9d4503077c57e99e9a4b6471ae1fae23223d4eb49` |
| Character.c | [Fichier](https://drive.google.com/file/d/155fp-8ofrPxLt4e-pqlXS7zIr3QFrDKY/view) | 3808479 | `51beba9b38d2a7b7e9ee07a0a9daa1f1be26ff197e538706b7fbef65723e3eed` |
| Character.h | [Fichier](https://drive.google.com/file/d/1de7R2hmVAogc9_WQePPtNH1S12-GAoPk/view) | 220771 | `6df66f2d7022b4b97cfb89d37f21d94ce0fde1d09461c335d1b9149fed69c521` |
| WorldManager.c | [Fichier](https://drive.google.com/file/d/1ZuiQR34nN2N1C-d2FVMFNognNAyLqsie/view) | 3692781 | `5e1640c30ab47d2842d46613956ac90652238d893b4df7c4a5a7e20a4fbd27e3` |
| WorldManager.h | [Fichier](https://drive.google.com/file/d/1OaFvM3WSlajt9yIxYtCCGDATdQkb4mXx/view) | 3991755 | `7d2ecd5759f9866744d3d75396f2e45ff86709d20c33ef6432335e8486612df3` |
| Login.c | [Fichier](https://drive.google.com/file/d/1RLlna5utCa9NwBKHV_s1BIP2YJpsN79i/view) | 1055015 | Non comparé |
| Login.h | [Fichier](https://drive.google.com/file/d/10NhdcaQjU_jT96RlZRlbnEC817dreH6W/view) | 691238 | Non comparé |

[Dossier serveur NA2016](https://drive.google.com/drive/folders/13cf63d8TQmUw_2ZGE7mcwVjAitb0ZnHc) : également Account, AccountLog, GameLog, GamingoZR et XTrap4ServerDDL (contenus non inventoriés ici). [Dossier client](https://drive.google.com/drive/folders/15GPlKM50PSwsEqRNSxLsxqGfb-lgU0Rh). Utiliser l'index de symboles ou une recherche exacte, télécharger le seul original nécessaire, lire localement les lignes utiles. Ne pas injecter tout le fichier dans le contexte. Préserver les permissions Drive et l'historique ; aucun retrait des sources ChatGPT effectué par cette mise à jour.
