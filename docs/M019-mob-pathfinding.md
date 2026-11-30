# M019 — Pathfinding des monstres (prototype)
Base M018 validée : run 46354142989. Réutilise EmuZoneBlockNavigation, fichiers .shbd et test de segment existants. Pas de nouvelle source externe ni de bitmap décompressé.

- EmuZonePathNavigation : adaptateur optionnel IMobPathNavigation, A* à quatre voisins, Manhattan, ordre déterministe, 512 expansions maximum par recherche (configurable 1..4096), structures temporaires proportionnelles au budget.
- MobMotion : déplacement direct prioritaire, recherche seulement quand le pas direct est bloqué, cache individuel des waypoints, contrôle de chaque déplacement par CanTraverse, budget de vitesse existant. Nouvelle tentative au plus tous les cinq pas de mouvement continu, invalidation si la destination, le type de poursuite ou la cible change. Le retour au point d'origine utilise aussi ce mécanisme.
- Activation explicite : passer new EmuZonePathNavigation(terrain) comme IMobNavigation à CatalogCombatMap/MapCombatSimulation. Le mode M018 seul reste identique. AttackLine garde sa sémantique nullable et indépendante des collisions.
- 17 contrôles synthétiques préparés, plus reprise des suites historiques. Aucun résultat d'exécution au moment de rédaction.

Limites : aucune preuve du pathfinding retail exact. Pas de collision dynamique ni de pathfinding lorsque l'état de poursuite considère déjà la cible à portée d'attaque mais que la visibilité est bloquée. Recalcul si cible mobile change de coordonnées; un seul waypoint par tick (vitesse maximale respectée, vitesse effective potentiellement inférieure). Aucun budget global par carte ni benchmark de charge; limite par recherche et temporisation ne garantissent pas un coût CPU global. Aucun raccordement automatique à FieldPopulationSource.CreateWorld, aucun test client réel. Un échec sous budget ne démontre pas une impossibilité topologique.


## Audit comparatif complémentaire (30 novembre 2026)
Source : IkaronClaude/ik-fiesta-emu-zone, commit 283e8ec41aff0c90c57f55c6d017fb4da58adf35.
- Harness/Pathfinding/README.md : code repris de ik-fiesta-bots; rapporte 100 échecs sur 101 appels walkTo avec l'ancien A* plafonné à 20 000 expansions. Ce résultat n'est pas une mesure sur Fiesta Lab et ne justifie pas une transposition numérique directe.
- Harness/Pathfinding/PathFinder.cs : A* 8 directions sans coupe de coin, lissage, variantes pondérées, recherche hiérarchique et fallback coûteux.
- Harness/Pathfinding/CoarsePathFinder.cs : cellules de 16 tuiles, connectivité par franchissement de frontières, corridors progressivement élargis. Les mesures rapportées sur la grille complète montrent des blocages très longs; ne pas reprendre le fallback synchrone pour un serveur multi-monstres.
- Harness/TilePathFinder.cs : utilise NavMesh/NavMeshPath, construit une fois par grille, route et accessibilité distinctes.
- Mob/MobAction.cs : MoveToward et AdvanceRunTo sont explicitement des déplacements provisoires en ligne droite, pas le mouvement retail reconstitué.
- ik-fiesta-collab au commit eb69c9e9ff21a86942a6622d4223ba8abfa28a8d : inventaire des chemins de fichiers ne révèle pas de module nommé pathfinding/navigation; pas une preuve d'absence de toute logique de déplacement.

Décision proposée : conserver M019 comme référence locale bornée, sans la présenter comme solution finale. Comparer ensuite la NavMesh upstream à la géométrie serveur M018 (conventions client/bot vs serveur, notamment décalage des tuiles), vérifier la licence et les dépendances avant toute réutilisation de code, distinguer épuisement de budget et absence de route, mesurer le coût partagé par carte. Ne pas lancer une recherche longue non bornée dans le tick. L'intégration monde et les essais sur cartes réelles NA2016 restent à réaliser. Le workflow M019 n'a encore aucun run observé lors de cet audit.
