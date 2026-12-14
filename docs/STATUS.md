# Fiesta Lab — État opérationnel

**14 décembre 2026 — P1.** Critères J01–J06 : [ROADMAP-001](ROADMAP-001.md). Architecture : [ADR-001](ADR-001-architecture-performance.md). Aucun parcours J01–J06 intégralement validé en vrai client.

## Moteur
- Acquis : Login/World/Zone, création/sélection, entrée RouN rapportée par le propriétaire, navigation, IA, combat physique/magique, XP, inventaire et commerce partiels, persistance/reconnexion.
- Migration acteurs par carte : production --play avec listeners permanents, MultiSessionTcpHost et MapActorRuntime (timer 100 ms et commandes par carte), sans SharedSimulationScheduler, SerialSimulationClock ni verrou mono-session. Horloge continue même carte vide, transferts sous deux verrous ordonnés ; autosave disque synchrone.
- Comptes explicites FIESTALAB_TEST_ACCOUNTS, tickets World à usage unique ; profil labo historique seulement sans fichier explicite. Admission externe, refus par défaut ; IRoutedZoneAdmissionProvider requis pour plusieurs réservations Zone simultanées, ancien contrat compatible avec une seule réservation en attente. Aucun plugin opérateur multi-session validé.
- Visibilité des pairs : 1C07 (28 par lot), retrait 1C0E, déplacement 2018/201A et arrêt 2013, combat public pour pairs/cibles annoncés. Distinction marche/course inférée, à confirmer en vrai client ; données privées non diffusées.
- EchoCave : 105/469 placés, 364 minerais exclus, 0 non placés (CI 49274109334). Magie supportée sur toutes les cartes préparées pour profils validés ; effets inconnus non substitués.
- Bornes techniques ajustables : 1024 commandes/carte, tranche 64, 128 lots de sortie/session ; session lente annulée en saturation. Aucune promesse de débit. Tick global historique réservé aux diagnostics/tests.

## Dernières preuves disponibles
- Migration : [Controlled CI 49289304691](https://github.com/jeff97223/Fiesta-Lab/actions/runs/49289304691) réussie, 439 World ; [Windows 49289943999](https://github.com/jeff97223/Fiesta-Lab/actions/runs/49289943999) réussie sur 796d7a49553436c2c7a180fcbbd075eb48eedc21, 261 Host, publication et diagnostics.
- Scénario TCP maîtrisé : deux identités distinctes, connexions World/Zone inversées, apparition mutuelle, mouvement, impact public 2452, dépense SP unique, disparition, sauvegardes distinctes ; progression d'une carte malgré une commande bloquée sur l'autre.
- Sur main 433d4b3c : [Controlled CI 49290637108](https://github.com/jeff97223/Fiesta-Lab/actions/runs/49290637108) et [Windows 49290637307](https://github.com/jeff97223/Fiesta-Lab/actions/runs/49290637307) réussis (261 Host, 439 World). Test réel du propriétaire sur RouN/RouCos01 : mouvement, stats, &linkto, mort/résurrection 104E, combat et ramassage 3009 fonctionnels ; jet 3007 non traité et &makeitem InxName refusé. Pas encore d'essai réel à deux clients ni de plugin opérateur multi-session validé.
- Correctifs demandés après cet essai : 3007/3008, confirmation et transaction de jet, &makeitem par InxName/ID, consommation explicite de requêtes secondaires d'inventaire. Révision moteur 4eb08e496221ed937556c10c0010cb571d46d8f6 : [Controlled CI 49352256734](https://github.com/jeff97223/Fiesta-Lab/actions/runs/49352256734) success (Core, Network, World 441 ; smoke hors déclencheur), [Windows 49352256448](https://github.com/jeff97223/Fiesta-Lab/actions/runs/49352256448) success (273 Host), [artefact 16789797520](https://github.com/jeff97223/Fiesta-Lab/actions/runs/49352256448/artifacts/16789797520) 37 996 651 octets, SHA256 7385f2edd56e839e07cb3cdc56b15db7fcdb0c7b87523438d0f5dbc1411766af ; expiration 21 décembre 2026 17:50 UTC. Nouveau test client réel nécessaire.
- P1-14 : séparation de piles 300D/300E et relocation 300B/300C avec fusion complète/partielle et échange si destination pleine, pour les piles simples du sac selon MaxLot original ; sauvegarde avant réponse. Tests automatisés et build à vérifier ; essai client réel non encore effectué.
- Historique intégral des correctifs, CI, artefacts et limites : [STATUS avant consolidation](https://github.com/jeff97223/Fiesta-Lab/blob/7f6785cfcf6c0888db28e0036a0c51f2984e8958/docs/STATUS.md), [M026](M026-P1-client-transport.md), [FID](M022-fidelity-register.md).

## Priorités
1. Valider les correctifs 3007/InxName et leur non-régression sur le client réel ; poursuivre J01–J06.
2. Valider le routage/admission avec les fournisseurs autorisés et deux vrais clients ; traiter les divergences observées.
3. Poursuivre les lacunes P1 selon ROADMAP/ADR ; aucun passage P2 décidé. PDB/Ghidra : standby selon ROADMAP.
4. Chantier indépendant [GM Studio](GM-STUDIO-001.md) : usage privé, SQLite et lecture SHN client/serveur. Audit comparatif terminé sur le corpus V13.3 ; noyau C# lecture seule intégré (e55a52b), compilation et 25 contrôles synthétiques réussis ([CI 49354507222](https://github.com/jeff97223/Fiesta-Lab/actions/runs/49354507222)). Reste la comparaison C# sur les SHN originaux, puis import/index et interface Windows ; aucun exécutable applicatif validé.

## Maintenance
État courant uniquement : remplacer les constats dépassés, consigner chronologie et preuves dans les rapports existants. Historique Git intact. Évaluer les reprises sur trois missions ordinaires : références nécessaires, répétitions, preuves et durée si mesurable. Gain de temps et résolution des erreurs ChatGPT non démontrés.
