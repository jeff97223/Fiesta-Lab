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
