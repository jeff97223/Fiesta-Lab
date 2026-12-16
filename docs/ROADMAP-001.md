# Fiesta Lab — Feuille de route stratégique (ROADMAP-001)

Adoptée le 3 décembre 2026 ; consolidée le 9 décembre. Objectif : un MMORPG NA2016 réellement jouable, fidèle aux comportements originaux, performant, stable, modifiable et évolutif. Le propriétaire décide explicitement des passages de phase. Architecture et plateformes : [ADR-001](ADR-001-architecture-performance.md). État courant : [STATUS](STATUS.md).

## P1 — Jouabilité réelle (ACTIVE)
Obtenir une tranche verticale jouable avec un client de version identifiée (région, empreinte, données et protocole correspondants), légalement disponible, dans notre environnement de test autorisé. Priorité au parcours Login → World → Zone et aux mécanismes nécessaires à ce parcours. Les solutions provisoires fonctionnelles, sûres et remplaçables sont acceptées ; réutiliser les acquis, raccorder plutôt que refaire, reporter les perfectionnements sans nécessité démontrée. Préserver les frontières domaine/protocole/persistance et éviter la surarchitecture.

Critères de sortie (preuves avec client réel, périmètre convenu ; pas seulement CI) :
- J01 : lancer le client, s'authentifier avec un compte de test, sélectionner un monde, créer/sélectionner un personnage.
- J02 : entrer en jeu, voir personnage et entités, se déplacer et franchir un portail simple.
- J03 : voir et cibler un monstre, attaquer, recevoir des dégâts, tuer ; mort/réapparition élémentaire.
- J04 : recevoir XP et butin, ramasser, équiper un objet, utiliser au moins une compétence de base.
- J05 : déconnexion/reconnexion avec progression et inventaire conservés, sans duplication ; transitions essentielles cohérentes.
- J06 : parcours reproductible, version/commit, scénario, résultat et limites documentés ; aucun blocage critique de sécurité, d'intégrité ou de stabilité dans ce périmètre.

La P1 n'exige pas toutes les classes, cartes, quêtes, KQ, guildes et systèmes économiques. Les adaptations du seuil sont décidées par le propriétaire. XTrap n'est pas un objectif autonome : rechercher l'interopérabilité autorisée, sans assimiler une simulation à une admission réelle. Les travaux de nouvelle décompilation PDB/Ghidra restent en standby : exception seulement pour un blocage P1 précis non résolu avec les ressources existantes. Documenter le blocage, la question, binaire/version et fonction visée si connus, résultat attendu et arrêt ; intervention minimale, retour en standby après résolution ou impasse. La lecture des exports déjà disponibles, des symboles et des binaires pertinents n'est pas une réactivation du chantier.

### Observabilité — décision du 15 décembre 2026
Après clôture technique de P1-25, dans P1 : deux lots courts approuvés par le propriétaire après audit indépendant, sans lancer P2 ni retarder la validation du client réel.
- OBS-1 : noyau FiestaLab.Diagnostics sans dépendance externe ; JSONL canonique + vue .log ; dossier Logs/<YYYY-MM-DD_HHmmssZ>_<runId>, events_0001.jsonl et server_0001.log ; Channel<T> borné, écritures hors chemin critique des acteurs 100 ms ; rotation 25 Mio, rétention 2 Gio / 14 jours, flush propre, pont loginDiagnostic avec masquage strict des secrets d'admission ; vue errors pour Warning/Error, modèle v1, compteur de pertes par catégorie et tolérance aux pannes. OBS-1 livré et validé le 15 décembre 2026 ; preuves et limites dans STATUS. OBS-2 livré et validé ; preuves et limites dans STATUS.
- OBS-2 : RX/TX (connection_id, session_id, local_port, opcode, payload_length), décisions acteur (map_tick, caster_handle, trace_id, outcome, reason_code), taxonomie des lacunes, run-summary.md et unsupported.csv à la fermeture, &mark <note> jeu/console. Livraison technique validée le 15 décembre 2026 (heure locale), révision 47d2795f ; index de 2814 opcodes natifs, preuves et limites dans STATUS. Prochaine priorité : validation client réel P1, sans ouverture P2.
- Hors périmètre : replay engine, comparateur binaire, SQLite et R&D lourde. Pas de changement de phase. Ne pas commencer l'implémentation OBS dans le commit de clôture P1-25.

## P2 — Fidélité gameplay (EN ATTENTE)
Entrée : critères P1 satisfaits et décision explicite du propriétaire. Étendre le périmètre gameplay et remplacer les approximations par des comportements vérifiés (dégâts, compétences, résistances, aggro, IA, déplacements, timings, récompenses, économie, quêtes/KQ, etc.). Réactiver PDB/Ghidra selon besoin. Tenir le registre FID et comparer à une référence autorisée de même version ; pseudo-code décompilé et port tiers ne prouvent pas seuls la parité. Le 1:1 concerne les résultats observables, pas l'identité du code, de la topologie historique ni de la consommation mémoire/CPU. Conserver toute solution interne plus simple, robuste ou performante dont le comportement est équivalent. Sortie : périmètre défini couvert, tests de référence, écarts restants documentés et décision du propriétaire.

## P3 — Innovations (EN ATTENTE)
Après P2 et décision explicite : améliorer volontairement IA, mécaniques, contenu, performances. Conserver le profil Original ; isoler les stratégies alternatives lorsque pertinent, sans dupliquer tout le moteur. Tracer les divergences volontaires.

## Principes de gameplay applicables à toutes les phases
NA2016 est la référence ; en cas de divergence démontrée, son comportement prime sur les ports tiers. Appliquer aussi cette comparaison aux chantiers récents, selon leur pertinence pour la phase ; ne pas effacer les acquis ni refaire un mécanisme équivalent. Préserver les données modifiables du jeu original : distinguer moteur, formats SHN/TXT/INI et autres, configuration technique, constantes de protocole et état persistant. Privilégier les formats/noms et cycles de chargement originaux, ou une représentation documentée modifiable sans recompilation. Les données d'origine sont des valeurs de référence, pas un verrou ; distinguer fixtures CI et installation réelle, maintenir la cohérence client/serveur. Tracer et externaliser les valeurs provisoires lors du chantier concerné, tester la modification sans recompilation ; ne pas imposer de rechargement à chaud ni modifier rétroactivement les personnages sans preuve ou décision.

Les décisions datées, clarifications et références antérieures sont conservées dans [la version avant consolidation](https://github.com/jeff97223/Fiesta-Lab/blob/88ca73a721762e5e60e03bb20a407ca0560668c0/docs/ROADMAP-001.md) et les rapports existants. Les règles de collaboration et d'exécution sont centralisées dans [AGENTS](../AGENTS.md).
