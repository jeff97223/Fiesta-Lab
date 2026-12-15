# M022 — Registre cumulatif de fidélité
Date : 30 novembre 2026. Base validée M021 (run 46424419259). Ce registre ne certifie pas la fidélité au retail : il sépare provenance, preuve d'exécution et divergence observable. Identifiants FID stables; ajouter les lignes et tracer les révisions, ne pas effacer l'historique. Aucun changement de gameplay dans M022.

Légende : D = donnée originale NA2016 auditée (Python, sauf mention); E = module amont épinglé, port/reconstitution et non oracle indépendant; L = choix local Fiesta Lab; A = absent/non raccordé. Risque F/M/H = faible/moyen/élevé, appréciation qualitative de divergence, non score de fidélité. Tous les contrôles C# moteur actuels sont synthétiques sauf preuve explicitement consignée. Les révisions exactes sont dans upstream-lock.json.

| ID | Mécanisme | Origine | Risque | État, divergence, validation à obtenir | Preuve / référence interne |
|---|---|---|---|---|---|
| FID-001 | Données MobInfo/MobInfoServer/MobWeapon | D+E | F | 2878/2878/5815 lignes originales auditées; jointures vérifiées Python; import C# complet réel non démontré. | M011-NA2016-audit; M010-P5 |
| FID-002 | Dégâts physiques | E+L | H | Calcul physique amont, coup supposé touché, profils/roll hôte; valider profils, miss/critique, angle, plafonds, défense. | M010-P4; M011-mob-strikes |
| FID-003 | Détection / sélection cible | E+L | M | Codes 0/1/2; 3/4/5 exclus; filtrage sessions et ordre des égalités à comparer. | M011-mob-targeting |
| FID-004 | Aggro / menace | E+L | M | Saturation, points initiaux, timestamps et soins incomplets; taunt/famille non intégrés. | M011-aggro-lifecycle |
| FID-005 | Poursuite / retour | E+L | H | Champs FollowCha, WalkChase, ResetInterval, Return2Regen; ordre des états, interruption du retour et perte de cible incomplets. | M011-mob-pursuit |
| FID-006 | Vitesse / mouvement mobs | L | H | Budgets entiers par tick, pas de conversion WalkSpeed/RunSpeed; un waypoint par tick. | M011-mob-movement; M019 |
| FID-007 | Cadence attaques mobs | L+E | H | Windup/période hôte, annulation locale; AtkSpd/AtkDly/HitTime/SwingTime non convertis; consulter MobAttackTiming et NormalAttackDamageDelay. | M011-mob-strikes |
| FID-008 | Attaque joueur | E+L | H | Impact immédiat, roll déterministe et portées/délais hôte, pas de jet complet. | M012-player-attacks |
| FID-009 | XP / attribution | D+L | H | MonEXP de base; dernier coup, groupe/contribution/bonus/courbe non reproduits. | M010-P6; M012-map-rewards |
| FID-010 | Butin / inventaire | L+A | H | Jetons synthétiques, capacité 10; vraies tables et objets absents. | M012-map-rewards |
| FID-011 | Population / respawn | D+E+L | H | MobRegen, sampler upstream; RegStandard seul, RegMin/Max/Delta non appliqués, famille/attaques non supportées exclues. Six fichiers audités : 1817 déclarés, 1484 candidats physiques, 215 non-combat, 118 attaques non supportées. | M014-regen-population; M017-field-population |
| FID-012 | Collision statique | D+E+L | M | Point-test port amont, 6.25 unités/tuile, LSB; DDA segment local conservateur. Trois .shbd réels analysés Python; parité C# synthétique. Attaque .shab séparée, fallback inconnu. | M018-block-navigation |
| FID-013 | Placement navigable | L+E | H | 32 essais défaut; slot omis si épuisé; politique retail inconnue, pas de raccordement automatique à CreateWorld. | M018-navigable-population |
| FID-014 | Pathfinding | L | H | A* 4 voisins; pas de NavMesh ni preuve du comportement original; cible à portée mais derrière obstacle non gérée. | M019 |
| FID-015 | Budget / équité navigation | L | H | 512 expansions par recherche, 8 recherches et 2048 expansions/tick par carte par défaut; FIFO; retards observables. 300 mobs/75 ticks validés sur fixture à 4 places garanties. | M020; M021-validation |
| FID-016 | Index spatial / fast-path | L+E | F | Parité synthétique comparée, maintenir oracle non optimisé et tests différentiels. | M013-performance-baseline-validation; M013-targeting-fast-path |
| FID-017 | Veille cartes | L | M | Cartes vides quiescentes seulement; respawn traite échéances; pas de déchargement RAM, futurs scripts/timers à vérifier. | M013-map-sleep; M014 |
| FID-018 | Cartes / instances | D+L | H | 153 FieldList, 87 ordinaires résolues, variantes et KQ non instanciées; ID runtime Serial+1 non réseau. | M017-field-catalogue |
| FID-019 | Portails | D+L+comparaison | M | NPC Gate et confirmation observés Estrella/Zepheus, Shine transfert; rayon/délai/revalidation et groupe hôte locaux. | M016-portal-interaction |
| FID-020 | Mouvement joueur | L | H | Un pas/tick, budget hôte, pas de protocole/interpolation/effets. | M016-player-movement |
| FID-021 | Persistance / sessions | L | H | JSON v2, transfert avec génération, sauvegarde locale; pas de SQL historique ni transactions globales. | M015-combat-persistence; M015-catalogue-world |
| FID-022 | Réseau / client | E+A | H | FiestaLib corrigée 19/19 framing synthétique; non raccordé à serveur jouable; aucune compatibilité client démontrée. | M009-fiestaLib-results; upstream-lock |
| FID-023 | Skills / buffs / debuffs / magie | A+E candidat | H | Emu Zone contient SkillCatalog, SkillDataBox, ActiveSkillInfo, MultiHit, SkillBlastCascade, AbstateEffect, DotDamage, MobAttackTiming. Inventaire de noms ne prouve pas complétude, relire avant intégration. | arbre amont épinglé; M017 réception NA2016 |
| FID-024 | Quêtes / KQ / scripts / économie | A | H | Ressources LuaScript et tables NA2016 repérées; pas de système jouable intégré. | M017-NA2016-server-reception |

## Comparaison des projets : preuve et limites
Les rapports historiques de M016/M017 documentent les handlers portail et carte d'Estrella HEAD 5657ab2bd69c4bb6150e60f5b8f195f2ed4abe0f, Zepheus HEAD 127f9d37a435718d6b8c6a734918a58cc4632e22 et Shine Engine 525a05cc333f. Pas de nouvelle réouverture des archives dans cette étape; ne pas généraliser à tout le gameplay. DragonFiesta et Shine Core : pas d'audit nouveau de leurs sources, pas de classement global défendable. Emu Zone : révision 283e8ec41aff0c90c57f55c6d017fb4da58adf35, 369 contrôles sélectionnés validés M009; le harness NavMesh bot n'est pas le déplacement retail. Collab : 28 tests format sélectionnés. FiestaLib : 19 tests framing corrigés. Les suites sont différentes, donc aucun classement quantitatif des émulateurs ni comparaison CPU directe.

## Direction M023 proposée
1. Examiner et intégrer d'abord les données et le timing des attaques normales (FID-007), comparer aux ports existants; ne pas inventer de conversion.
2. Préparer une chaîne de validation sur fixtures NA2016 autorisées et privées, notamment cartes et mobs (FID-001/011/012). Ne pas publier les fichiers originaux.
3. Définir version client cible et intégrer le framing/protocole dans un premier parcours authentifié local/test (FID-022); pas de revendication compatibilité actuelle.
4. Mettre les règles locales derrière politiques explicites lorsque nécessaire; conserver un chemin de référence pour les optimisations. Tester le retard de poursuite, cible mobile et visibilité (FID-014/015). Ne pas multiplier les optimisations avant preuves.
5. Pour chaque future mission, indiquer IDs affectés, preuves nouvelles, différences conservées et test de parité manquant. Toute règle retail inconnue reste inconnue.

Audit fondé sur rapports GitHub M009–M021 rouverts et arbre amont, non sur exécution du serveur officiel. Aucun fichier original nouvellement lu ou publié. Aucun résultat de performance comparatif nouveau.

## Révisions cumulatives — M023 à M025
- FID-006 : M023 expose les trois vitesses SHN brutes; conversion temporelle non validée (risque H inchangé).
- FID-007 : M023 cadence normale issue du calcul amont, 18 tests validés (44/44 étapes); M024 impact engagé optionnel, 13 tests validés (45/45 étapes); M025 file bornée optionnelle et quatre profils réaudités Python, 19 nouveaux contrôles en attente de CI. Modes historiques préservés, pas de parité retail démontrée (risque H inchangé). Voir rapports M023/M024/M025 et leurs validations.
- FID-008 : attaque joueur inchangée.

- FID-022 / FID-023 — P1-25e.4a (15 décembre 2026) : inspection directe du serveur Zone et du client Fiesta2. Zone.h 1676855–1676866 (2441 : skill, X, Y), 3966131–3966252 (2450/2451 : skill, X, Y, index, préfixe caster pour les pairs). Zone.c 305163–305216 et Fiesta2.bin.c 161086–161167 confirment les offsets et la séquence ; 2443 est le chemin trap (Zone.c 310372–310387), à ne pas confondre. Zone.c 42987–43094 émet 2452 même sans cible ; format NA2016 à 5 octets pour le résultat vide, format client ultérieur à 9 octets distinct (Fiesta2.bin.c 161185–161240), validation client réel restante. Zone.c 307830–307941 contrôle la collision attaque puis la distance depuis la position du lanceur, taille du lanceur + Range corrigé (312688–312699), tolérance 25 % plafonnée à 60 ; 311000–311047 centre la sélection sur les coordonnées réservées à l'impact, Area >> 1 en absence d'AreaSkillInfo, tri et TargetNumber. TS_LIVE=0, TS_CORPSE=1, TS_NONE=2 (Zone.h 226707–226711). Les primitives isolées sont implémentées avec trois assertions supplémentaires ; aucun cast field admis, aucune compétence débloquée, pas de test client. Taille du joueur, sélection de données et collisions restent à raccorder. CI en attente.

- FID-023 — P1-25e.4b.1 : Zone.c 307830–307941 confirme la collision attaque puis portée au point, 310953–311047 confirme débit avant sélection, centre XY, Area >> 1 en absence d'AreaSkillInfo, tri et cap, 303736–303794 confirme vérifications de cible ennemie, 158623–158628 confirme comparaison de distance. Ajout d'une réservation de swing indépendante des cibles et d'une sélection sur l'état courant de la carte. Réutilisation des impacts unitaires testée, pas de producteur ni d'ouverture de compétence. Le filtre Fightable/capacités est local et ne prétend pas reproduire tous les contrôles ennemis natifs. Taille lanceur non déduite des seules implémentations Mob/Pet/Mover ; aucune valeur arbitraire injectée. DDA .shab existant conservateur, ordre par ID en égalité local. CI en attente (35 MapCombat).

- FID-023 — P1-25e.4b.2 : relecture directe Zone.c 305680–305782 (smo_SkillBash_Blast Loc, shift +3 si non moving), 307930–307973 (portée, admission casting avec objet null et XY), 43948–43961 (sbe_BlastLocate puis sds_Finish), 310957–311047 (débit premier impact puis sélection même vide). Cycle interne commun et résultat FieldHits distinct, pas d'ouverture client, ni de nouvelle capacité catalogue. Test synthetic single-step, caster size 50 uniquement fixture, pas une preuve pour ShinePlayer. CI à vérifier.
- P1-25e.4b.2 correctif compilation : CI 49661032688 (core/world) signale deux collisions de portée C# CS0136 ; renommage local uniquement, aucun changement de fidélité.
