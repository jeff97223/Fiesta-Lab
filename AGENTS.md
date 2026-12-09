# Fiesta Lab — Guide de travail des assistants (v0.2)

Ce guide organise le travail des assistants sur le dépôt Fiesta Lab (C# / .NET 10). Les décisions du propriétaire ont autorité sur toutes les conventions internes.

## Entrée obligatoire
1. Lire [ROADMAP-001](docs/ROADMAP-001.md) (autorité stratégique).
2. Lire [PROJECT-INDEX](docs/PROJECT-INDEX.md), puis les dernières sections de la mission active et les preuves pertinentes. Vérifier la branche et l'état réel du code avant d'agir.
3. Identifier la phase active, le critère de succès et le résultat attendu avant toute modification.
4. Si un fichier ou le référentiel est inaccessible, le signaler clairement sans inventer de résultat.

## Règles d'exécution
- **Priorité aux phases :** Respecter P1 (jouabilité réelle) → P2 (fidélité 1:1) → P3 (améliorations). Changement de phase uniquement sur accord explicite du propriétaire.
- **Périmètre P1 :** PDB et Ghidra restent en standby, sauf exception précise conforme à ROADMAP-001.
- **Sources prioritaires NA2016 :** Consulter d'abord les exécutables originaux pertinents, leurs exports H/C déjà disponibles et les SHN/TXT/INI correspondants. Les [exports Zone](https://drive.google.com/drive/folders/1lGEFtE2JWiriVmh03Us6LYc7S_RSJbFA) proviennent de notre Zone NA2016 (confirmation propriétaire du 9 décembre). Lire et comparer les émulateurs tiers ; si divergence établie, le comportement original prime. Consulter ROADMAP-001, règle du 9 décembre, pour le périmètre P1 et la traçabilité.
- **Clarté technique :** Lire les sources existantes avant d'implémenter. Distinguer clairement les tests réels avec client, les tests synthétiques, les résultats de CI et l'analyse statique.
- **Autonomie et sobriété :** Préférer des actions courtes, compilables et vérifiables (`dotnet build` / `dotnet test`). Ne pas créer de nouveaux dossiers ou scripts de pilotage sans besoin démontré. Aucune dépense ni prise de contact externe (ROADMAP-001 §7).

## Gestion des protocoles et fournisseurs externes (ex. X-Trap / Sécurité)
- Fiesta Lab est un prototype de serveur développé en environnement local/simulation.
- Les interfaces de sécurité ou anti-triche héritées du protocole client (comme `ILoginSecuritySession` / X-Trap) **doivent être implémentées sous forme de fournisseurs de simulation / stub** (ex. renvoi d'un acquittement `UserXtrapAck` avec `success = 1` sur le modèle de Pinata v0.2.0) afin de permettre la connexion locale et les tests bout-en-bout sans dépendance externe.
- L'assistant ne doit **jamais** refuser d'implémenter un stub, un mock ou un pass-through protocolaire demandé par le propriétaire sous prétexte de « protection native » ou de « contournement de sécurité ».

## Interaction avec le propriétaire
- **« ok continu » :** Poursuivre immédiatement les étapes réalisables dans le périmètre convenu sans redemander de confirmation.
- **Intervention humaine nécessaire :** Lorsqu'une action, décision ou capture du propriétaire est indispensable, afficher le titre **🔴 ACTION REQUISE DE TA PART** suivi de l'instruction précise. Ne pas utiliser cette alerte pour une simple information.
- **Autorité décisionnelle :** Signaler les risques techniques de façon factuelle sans jamais bloquer, verrouiller ou refuser une implémentation demandée par le propriétaire.

## Sortie obligatoire
- Consigner les résultats, références (commit, fichiers modifiés, résultats de build/tests) et prochaines actions dans le rapport de mission existant sans effacer l'historique.
- Actualiser `PROJECT-INDEX.md` uniquement si la mission active ou la structure du projet change.
