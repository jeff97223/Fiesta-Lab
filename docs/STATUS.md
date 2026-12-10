# Fiesta Lab — État opérationnel

**9 décembre 2026 — P1, jouabilité réelle.** Critères J01–J06 : [ROADMAP-001](ROADMAP-001.md). Aucun parcours complet avec le vrai client n'est encore validé.

## Dernière version moteur vérifiée
Commit 883e5fb215e5afc584a3d3f49d6c9c9fe483df32. [CI World](https://github.com/jeff97223/Fiesta-Lab/actions/runs/48461300779) : 341 contrôles réussis, autres jobs ignorés selon demande. [Windows ServerHost](https://github.com/jeff97223/Fiesta-Lab/actions/runs/48461300635) : 54 contrôles et diagnostics empaquetés réussis. Table réseau native intégrée, archive Shine non requise. Diagnostics hors ligne : --check-protocol, --check-roun et --check-world.

Acquis : chaîne de session synthétique, création/sélection, deux cartes RouN/RouCos01, IA, combat, XP, compétences élémentaires, inventaire simple, commerce limité, sauvegarde JSON et reconnexion. RouCos01 : 660/760 monstres placés, 100 exclus. Hôte mono-session ; admission réelle non établie. Tests synthétiques et résultats de compilation ne prouvent pas J01–J06.

## Prochaines actions P1
1. Nettoyage documentaire effectué (7067edf) ; remplacement des instructions ChatGPT confirmé par le propriétaire.
2. Correction runtime validée : annulation locale distincte de l'arrêt serveur, horloge monotone à lecture sans effet, reprise sans double tick. 54 contrôles ServerHost réussis. Horloge active et propriétaire unique ; ordonnanceur permanent, I/O lente et gestion multi-session restent à traiter.
3. Autosave raccordé au stockage existant après tick, intervalle opérationnel provisoire 30 s de gameplay actif configurable ; 58 contrôles ServerHost attendus, validation CI en attente. Écriture synchrone, aucune garantie de perte maximale en cas de crash/échec disque. Prochain raccordement : pathfinding ; puis cycle de vie du butin selon les références natives.
4. Diagnostics hors ligne sur les données du propriétaire, essai réel autorisé et validation J01–J06 dès que possible ; corriger les blocages observés. Préparer l'architecture multi-session et confirmer le passage au chantier multijoueur avec le propriétaire.

Audit V4.3 : révision 88ca73a721762e5e60e03bb20a407ca0560668c0, rapport Markdown remis dans le projet ChatGPT (9 décembre). Revue ciblée, pas de certification exhaustive ni de nouvelle compilation. Constats antérieurs et preuves : [M026](M026-P1-client-transport.md) ; [FID](M022-fidelity-register.md). Impacts M024/M025 optionnels non activés : pertinence à vérifier, pas une régression démontrée. Investigation complète des données et mesures de charge à poursuivre selon les besoins. PDB/Ghidra : standby conformément à ROADMAP.

## Vérification de l'organisation
Évaluer la nouvelle reprise sur trois missions ordinaires : fichiers consultés, recadrages, répétitions, oublis, preuves et durée si mesurable ; pas de mission artificielle. Historique de l'essai initial dans l'ancienne version de PROJECT-INDEX. Le propriétaire décide des ajustements. Gain de volume documentaire vérifiable ; gain de temps pas encore démontré.
