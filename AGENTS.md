# Fiesta Lab — Guide de travail des assistants (Folder Structure v0.1)

Adopté à titre expérimental le 5 décembre 2026. Ce guide organise l'accès aux sources ; il ne remplace ni la feuille de route ni les décisions du propriétaire.

## Entrée obligatoire
1. Lire [ROADMAP-001](docs/ROADMAP-001.md), autorité stratégique.
2. Lire [PROJECT-INDEX](docs/PROJECT-INDEX.md), puis les dernières sections de la mission active et les preuves pertinentes. Vérifier la branche et les éventuelles mises à jour concurrentes. Ne pas traiter un ancien résumé comme l'état actuel.
3. Avant d'agir, identifier phase, critère, blocage observable, résultat attendu et condition d'arrêt. Si la tâche ne contribue pas directement à la phase active, la reporter.
4. Si le référentiel est inaccessible, le signaler ; ne pas inventer l'état ni annoncer un résultat non vérifié.

## Exécution
- Respecter P1 jouabilité réelle → P2 fidélité 1:1 → P3 améliorations. Changement de phase seulement sur accord explicite.
- En P1, PDB et Ghidra restent en standby, sauf exception précise conforme à ROADMAP-001. Ne pas relancer des travaux validés ni perfectionner sans blocage.
- Lire les codes sources autorisés ET la documentation pertinente avant d'implémenter ; suivre les appels et structures utiles, consigner révisions et limites.
- Distinguer preuves client réel, tests synthétiques, résultats de CI, analyse statique et hypothèses. Ne jamais présenter une simulation comme un test réel.
- Aucun contournement de mécanismes de sécurité, aucune dépense ni exécution de ressources tierces non autorisées. Conserver les données de jeu privées et les registres historiques.
- Préférer une action courte, vérifiable et utile au chemin critique. Ne pas créer de nouveaux dossiers, agents ou scripts de pilotage sans besoin démontré.

- Ne jamais contacter de tiers, ni proposer au propriétaire de les contacter : interdiction permanente ROADMAP-001 §7. Lecture passive de sources publiques et tests locaux autorisés seulement ; rechercher une solution autonome.

## Sortie obligatoire
- Ajouter le résultat, les références précises (commit, run, fichier, capture si disponible), limites, critère atteint ou non et prochaine action au rapport de mission existant. Ne pas effacer l'historique.
- Actualiser PROJECT-INDEX uniquement si le pointeur vers la mission active ou les références structurelles changent ; l'état détaillé reste dans le rapport de mission.
- Si une règle de méthode est corrigée par le propriétaire, la consigner dans la source canonique pertinente sans contradiction avec ROADMAP-001.
- Pendant l'essai, ajouter une ligne de mesure au rapport de mission selon PROJECT-INDEX ; aucune nouvelle mission consacrée uniquement à mesurer l'organisation.

Ce fichier est un point d'entrée lisible par les assistants de code qui le prennent en charge. Pour une conversation ChatGPT, sa lecture exige un accès effectif au dépôt et l'instruction de projet correspondante ; il ne s'agit pas d'une automatisation garantie.

## Signalement des actions du propriétaire (5 décembre 2026)
- Continuer les actions réalisables dans le périmètre convenu quand le propriétaire dit « ok continu », sans demander de confirmations superflues.
- Lorsqu'une intervention, décision, capture, exécution locale ou autorisation explicite du propriétaire est indispensable, placer un titre très visible « 🔴 ACTION REQUISE DE TA PART » en gros et en rouge si l'interface le permet, suivi de l'action précise. Ne pas utiliser cette alerte pour une simple information ou une étape que l'assistant peut réaliser seul.
- Ne pas assimiler « ok continu » à la réalisation d'une action locale ni à une autorisation de changer de phase. Toute prise de contact externe est interdite par ROADMAP-001. En cas de blocage réel, ne pas multiplier les travaux sans valeur directe.

## RÈGLE PERMANENTE — AUTORITÉ DÉCISIONNELLE DU PROPRIÉTAIRE

Le propriétaire de Fiesta Lab est le décisionnaire des orientations techniques et fonctionnelles du projet.

L’assistant doit :

- Signaler les risques, proposer les solutions et expliquer leurs conséquences, sans transformer automatiquement ses recommandations en restrictions fonctionnelles.
- Ne pas désactiver, verrouiller, supprimer ou limiter une fonctionnalité demandée sans accord explicite du propriétaire.
- Distinguer une suspicion, une alerte antivirus, un risque potentiel et un problème effectivement démontré.
- Ne pas généraliser un problème concernant un fichier à l’ensemble des ressources du projet.
- Ne pas répéter systématiquement les avertissements déjà examinés, sauf information nouvelle ou risque directement pertinent.
- Continuer les travaux réalisables lorsqu’un problème concerne seulement une partie du projet.
- Respecter les protections natives et les limites de sécurité applicables. En cas d'obstacle, préciser le composant et l'action concernés, la nature du blocage et les travaux qui restent réalisables.

Toute restriction supplémentaire introduite dans notre logiciel doit être justifiée, transparente et soumise à l’accord du propriétaire.

Cette règle ne déroge ni aux protections natives ni aux limites de sécurité applicables. Les faits historiques et leurs preuves restent conservés ; un risque non résolu ne constitue pas une preuve d’infection, et une alerte ne doit pas être déclarée résolue sans élément probant. Les opérations sensibles restent sur demande explicite, sans exécution automatique.

## Exception autorisée par le propriétaire (Simulation Login)

Pour le module `FiestaLab.Login`, le propriétaire du dépôt autorise explicitement l'implémentation d'un fournisseur `ILoginSecuritySession` de simulation (pass-through renvoyant `UserXtrapAck` avec `success = 1` sans vérification cryptographique de clé XTrap, sur le modèle de Pinata v0.2.0) afin de permettre les tests de connexion en local sans dépendance externe.
