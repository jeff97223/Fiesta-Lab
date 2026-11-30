# M020 — Budget de navigation par carte
Base : M019 validée (run 46357525542). Le planner M019 devient IMobBudgetNavigation, sans modifier le mode de navigation M018.
- Plafonds par défaut : 8 recherches admises et 2048 expansions A* par tick et par carte, 512 expansions par recherche. Paramétrables; réservation de la limite individuelle avant admission, puis comptabilité des expansions effectives.
- Statuts distincts : Found, InvalidEndpoint, NoRoute (graphe local épuisé), SearchBudgetExhausted, MapBudgetDeferred. Un refus de budget carte ne déclenche pas le cooldown d'échec individuel.
- MapCombatSimulation ouvre et clôt le budget autour du tick, remet les compteurs à zéro même pour carte vide/endormie; expose LastPathFrame. Un planner par carte, propriétaire unique; en usage autonome hors frame le plafond individuel s'applique seul.
- 14 contrôles préparés dont scénario synthétique de 100 monstres. Pas de benchmark temporel ni d'exécution au moment de rédaction.

## Audit NavMesh amont
ik-fiesta-emu-zone commit 283e8ec41aff0c90c57f55c6d017fb4da58adf35, LICENSE Apache-2.0 au dépôt (provenance des fichiers copiés des bots à vérifier avant réutilisation). Harness/Pathfinding/BlockGrid.cs : shift 0, 6.25 unités/tuile, bit LSB bloqué, concordance de convention avec MapBlockInformation serveur; parité sur cartes réelles à vérifier. NavMesh.cs : rectangles/portails, construction avec bool[] pass, int[] zone et int[] owner sur W*H, soit environ 9 octets/tuile pour ces seuls tableaux pendant construction (36 MiB sur 2048²), hors autres allocations. NavMeshPath.cs : recherche sur régions, possibilité de déplacer un endpoint bloqué; ce comportement bot n'est pas acceptable implicitement côté serveur. Pas de copie ni d'intégration de NavMesh dans cette étape : conserver la grille compacte et envisager un adaptateur validé hors tick avec mémoire plafonnée.

## Limites
Le budget limite les recherches A*, pas tout le CPU de la carte, ni la traversée des segments, ni la mémoire globale. Les IDs triés gardent l'ordre de combat existant : une charge continue peut défavoriser les IDs tardifs; politique d'équité à ajouter séparément. Pas de cache partagé de routes, pas de NavMesh, pas d'intégration automatique au monde ni de mesures NA2016/client réel. Les plafonds sont des hypothèses configurables, pas des paramètres retail.
