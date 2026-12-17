# P1-26g — Inventaire natif et continuité de jeu

## Point de départ

Le run client NA2016 `fe3912e5-11f6-40d6-ad58-d5bd30bb3d84`, cité dans la demande, signale la coupure sur `0x2444` après entrée en Zone. Ce paquet demande l'annulation d'une incantation ; ce n'est pas le `0x2437` déjà pris en charge.

- `Zone.c:305352–305405` : `2444` sans corps, résultat `2445` sur deux octets. Le serveur réutilise la cancellation existante, qui ne retire qu'une préparation non lancée. Le moteur ne débite rien pour une incantation abandonnée ; un impact déjà lancé n'est pas annulé. En retard, réponse privée sans diffusion d'une fausse coupure. Seuls les états jouables modélisés sont couverts (pas le mode natif 6).
- `Fiesta.c:128450–128457`, `Zone.c:71796–71885` : saut `2024 → 2025` déjà couvert. `2004/2006` sont des **sorties** de marche/course, et `2005` est une demande de course.
- `Zone.c:70408–70678` : émote `2020 → 2021`, arrêt `2022 → 2023`. Reprise de l'identifiant/action et de la trame d'arrêt ; l'identifiant acteur est détenu par le serveur. Filtrage via `ActionViewInfo.shn` (`nIndex`, `eActionType`), diffusion aux joueurs qui voient l'acteur. L'état de l'émote pour un observateur arrivant plus tard, les scripts Lua et les familiers dansants ne sont pas implémentés.
- `Zone.c:230472–230570, 285976–286159` : `304A` lance réellement un tri à verrous et étapes sur le natif. Ici, `304B/30AA` répond « non disponible » ; pas de tri ni de faux démarrage `30A8`. Le lot ne reproduit pas l'ordonnanceur de tri et ses déplacements de cellules. `2027/202A` répondent également par un refus natif de tente indisponible, sans modifier la posture ni l'inventaire.
- World : après admission et avec personnage sélectionné, `107C` (1 octet, info style) et `3854` (3 octets, recherche de groupe) sont consommés sans mutation ni résultat simulé. Preuve client : `Fiesta.c:400739–400750 et 131825–131832`. Les formes déjà reconnues côté Zone (stockage, menu et lecture de quête) restent inertes.

## Couverture et frontières

Le [CSV natif exhaustif](P1-26g-na2016-client-ingress.csv) recense les **412 inscriptions entrantes**, avec fichier/ligne et catégorie de couverture. Sources : `Zone.c:173183–173677` et parseur client `205983–206070` ; `WorldManager.c:27258–27622` et parseur client `19783+`. Le [générateur](../tools/audit_native_client_ingress.py) vérifie les empreintes des exports et les nombres uniques. Les tables de communication avec les services internes sont exclues. Une inscription ne confirme ni la forme, ni la phase, ni une action utilisable dans FiestaLab. Les entrées non couvertes ne sont **pas** automatiquement acceptées.

Contrôles stables : tests sur client TCP de chargement, raccourci de 11 octets, saut, émote/arrêt entre deux personnages visibles, annulation de sort avant impact et réponse tardive, continuité sur les formes optionnelles attestées, refus des tailles non valides. Une forme attestée pour une action différée ne confère aucun droit, ne revient pas à implémenter l'action, et n'est pas admise au Login ni en contournant la sélection. Pas de garantie générale « plus aucune déconnexion ». Le replay sur le client Fiesta.bin reste ouvert après publication.

## Journaux

Le journal humain ne répète plus les succès d'écriture du déplacement des monstres (marche, course, arrêt, pas ceux des joueurs). Les événements structurés et les compteurs restent présents. Les états connus du chargement Zone restent lisibles ; un champ hors schéma ou une donnée privée inconnue reste masqué.
