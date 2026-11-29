# M010 — Validation du noyau v0.1-alpha
Date : 29 novembre 2026. Journaux GitHub Actions lus directement, commit testé a806b4dd6d115c0c076c7b27a90561b55f14660c.

| Run | Job | Compilation | Avertissements | Erreurs | Vérifications |
|---|---|---:|---:|---:|---:|
| [#1](https://github.com/jeff97223/Fiesta-Lab/actions/runs/46308807486) | 141490248564 | 2,45 s | 0 | 0 | 19/19 |
| [#2](https://github.com/jeff97223/Fiesta-Lab/actions/runs/46308998192) | 141490840341 | 3,39 s | 0 | 0 | 19/19 |

Les deux jobs synthetic-tests et chacune de leurs étapes ont conclu success. Les 19 lignes PASS et le total 19 checks passed sont présents dans les deux journaux. Le second run est du même commit : reproduction, non augmentation de couverture.

## Vérifications (libellés exacts)
- idle map not advanced
- map active
- map boundary
- blocked cell
- reject teleport
- attack range
- walk
- first attack
- cooldown
- cooldown at tick one
- kill
- reward and drop
- no duplicate XP
- loot ownership
- loot awarded
- no duplicate item
- second mob killed
- full bag preserves drop
- deactivation

## Limites
Simulation originale synthétique en mémoire, sans données Fiesta, réseau, client graphique, persistance, IA réelle ni benchmark de charge. Pas de validation des sources tierces M009. Le chronométrage est celui du build, pas celui de la simulation. Aucun hébergement permanent ni coût vérifié.

## Suite
M009 : revue et tests séparés de FiestaLib et Emu Zone aux révisions figées, sans lancement de binaires historiques, puis intégration ciblée et test du protocole avec un client autorisé.
