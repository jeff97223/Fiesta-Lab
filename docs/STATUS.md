# Fiesta Lab — État opérationnel

**9 décembre 2026 — P1, jouabilité réelle.** Critères J01–J06 : [ROADMAP-001](ROADMAP-001.md). Aucun parcours complet avec le vrai client n'est encore validé.

## Dernière version moteur vérifiée
Commit 53c6e11d1d0768a7515e6caac9f36d00f827f775. [CI contrôlée](https://github.com/jeff97223/Fiesta-Lab/actions/runs/48439256274) : core/network/world réussis (19 framing, 49 transport, 341 world). [Windows ServerHost](https://github.com/jeff97223/Fiesta-Lab/actions/runs/48439256186) : 45 contrôles et diagnostics empaquetés réussis. Table réseau native intégrée, archive Shine non requise. [Paquet Windows](https://github.com/jeff97223/Fiesta-Lab/actions/runs/48439256186/artifacts/16351535598) (expiration 16 décembre, 20:25 Martinique). Diagnostics hors ligne : --check-protocol, --check-roun et --check-world.

Acquis : chaîne de session synthétique, création/sélection, deux cartes RouN/RouCos01, IA, combat, XP, compétences élémentaires, inventaire simple, commerce limité, sauvegarde JSON et reconnexion. RouCos01 : 660/760 monstres placés, 100 exclus. Hôte mono-session ; admission réelle non établie. Tests synthétiques et résultats de compilation ne prouvent pas J01–J06.

## Prochaines actions P1
1. Nettoyage documentaire effectué (7067edf) ; remplacement des instructions ChatGPT confirmé par le propriétaire.
2. Première correction runtime : distinguer annulation de session et arrêt serveur, horloge monotone à lecture sans effet, reprise sans double tick. 9 nouveaux contrôles préparés (54 attendus ServerHost), CI en attente. L'horloge conserve le temps actif et le propriétaire unique ; ordonnanceur permanent, I/O lente et gestion multi-session restent à traiter.
3. Raccorder autosave et pathfinding existants ; traiter le cycle de vie du butin selon les références natives, puis les autres besoins du parcours.
4. Diagnostics hors ligne sur les données du propriétaire, essai réel autorisé et validation J01–J06 dès que possible ; corriger les blocages observés. Préparer l'architecture multi-session et confirmer le passage au chantier multijoueur avec le propriétaire.

Audit V4.3 : révision 88ca73a721762e5e60e03bb20a407ca0560668c0, rapport Markdown remis dans le projet ChatGPT (9 décembre). Revue ciblée, pas de certification exhaustive ni de nouvelle compilation. Constats antérieurs et preuves : [M026](M026-P1-client-transport.md) ; [FID](M022-fidelity-register.md). Impacts M024/M025 optionnels non activés : pertinence à vérifier, pas une régression démontrée. Investigation complète des données et mesures de charge à poursuivre selon les besoins. PDB/Ghidra : standby conformément à ROADMAP.

## Vérification de l'organisation
Évaluer la nouvelle reprise sur trois missions ordinaires : fichiers consultés, recadrages, répétitions, oublis, preuves et durée si mesurable ; pas de mission artificielle. Historique de l'essai initial dans l'ancienne version de PROJECT-INDEX. Le propriétaire décide des ajustements. Gain de volume documentaire vérifiable ; gain de temps pas encore démontré.
