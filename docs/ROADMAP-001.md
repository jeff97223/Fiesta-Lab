# Fiesta Lab — Feuille de route stratégique (ROADMAP-001)
Adoptée le 3 décembre 2026. Phase active : P1 — JOUABILITÉ. Référentiel de pilotage commun à l'émulateur, à la rétro-ingénierie PDB et à la décompilation Ghidra. Ce document fixe les priorités, pas une certification technique. Il ne supprime ni les travaux antérieurs ni les registres de fidélité (FID).

## P1 — Jouabilité réelle (ACTIVE)
Objectif : une tranche verticale jouable avec un client Fiesta légalement disponible, de version précise, sur notre serveur de test autorisé. Les algorithmes provisoires sont acceptés si fonctionnels, sûrs et remplaçables. Pas de perfectionnement de fidélité ni d'optimisation avancée sans nécessité démontrée.
Priorité immédiate : identifier le client de référence (version/région/empreinte, données et protocole correspondants), établir le transport et les échanges nécessaires Login → World → Zone, puis obtenir un test réel avec le client. Ne pas supposer que la réussite des tests synthétiques prouve la compatibilité.
Critères de sortie P1 (preuves de tests réels client/serveur à consigner, pas seulement code ou CI) :
- J01 : lancer le client, s'authentifier avec un compte de test, sélectionner un monde, créer/sélectionner un personnage.
- J02 : entrer en jeu sur une carte, voir son personnage, les entités pertinentes et se déplacer ; changement de carte/portail simple.
- J03 : voir un monstre, le cibler, l'attaquer, recevoir des dégâts, le tuer ; cycle élémentaire de mort/réapparition.
- J04 : recevoir XP et butin, ramasser un objet, équiper un objet et utiliser au moins une compétence de base.
- J05 : se déconnecter et se reconnecter ; vérifier que la progression et l'inventaire sont conservés sans duplication et que les transitions essentielles fonctionnent.
- J06 : rejouer ce parcours de manière reproductible, consigner version/commit, scénario, résultat et limites ; pas de blocage critique de sécurité, d'intégrité ou de stabilité dans ce périmètre.
P1 ne signifie pas que toutes les classes, quêtes, KQ, guildes, cartes et systèmes économiques sont complets. La liste est un seuil proposé de jouabilité minimale, à confirmer/adapter explicitement avec le propriétaire.
Chantiers PDB et Ghidra : STANDBY. Exception uniquement si un blocage P1 précis ne peut raisonnablement être levé avec les sources, données et résultats déjà disponibles. Documenter le blocage observable, la question exacte, le binaire/version et la fonction ou famille visée si connus, le résultat attendu et le critère d'arrêt. Autoriser seulement l'intervention minimale nécessaire ; retourner en standby dès résolution ou constat d'impasse. Pas de décompilation exhaustive ni d'amélioration générale de l'outil au titre de P1.

## P2 — Fidélité gameplay (EN ATTENTE)
Entrée : critères P1 satisfaits et décision explicite du propriétaire. Réactiver PDB/Ghidra selon les besoins et exploiter l'ensemble du corpus déjà récupéré. Remplacer progressivement les règles provisoires par des règles vérifiées du jeu de référence : dégâts, compétences, résistances, aggro, IA, déplacements, timings, récompenses, économie, quêtes/KQ et autres comportements observables. Étendre le périmètre fonctionnel du jeu selon un registre de couverture. Comparer les résultats à une référence autorisée de la même version ; séparer code déduit, preuve statique et preuve d'exécution. Le pseudo-code décompilé n'est pas le code source original et ne certifie pas la parité.
Le 1:1 concerne les règles et comportements ayant un impact sur le gameplay, y compris les effets observables des timings. Il n'impose ni les services Windows originaux, ni leur topologie, ni leur consommation RAM/CPU, ni leurs fuites mémoire. Ne pas annoncer 100 % de fidélité sans référentiel et validation ; inventorier écarts, inconnues et choix acceptés.
Sortie : couverture du périmètre gameplay défini, tests de référence et divergences restantes documentées, décision explicite du propriétaire.

## P3 — Enhanced (EN ATTENTE)
Entrée : décision explicite après P2. Concevoir et tester les améliorations volontaires (IA, nouvelles mécaniques, contenu, performances). Conserver une référence Original ; préférer des stratégies/profils séparés et testables lorsque pertinent, sans dupliquer tout le moteur. Toute divergence volontaire est traçable.

## Règles transversales
1. Avant toute mission, lire cette feuille de route et les derniers résultats pertinents. Identifier la phase active, le critère J/FID concerné, le blocage concret ou la valeur directe, le livrable/test et la condition d'arrêt. Si aucun lien direct avec la phase active, reporter au backlog. Ne pas confondre quantité de travail et progression vers l'objectif.
2. En P1, réutiliser les fonctionnalités et connaissances acquises (dont M025) ; ne pas recommencer ni perfectionner combat/aggro/pathfinding/temporisations déjà suffisants sauf blocage de jouabilité, stabilité ou sécurité démontré. Garder les interfaces domaine/protocole/persistance séparées et les politiques de gameplay remplaçables, sans surarchitecture prématurée.
3. Distinguer provenance : règle locale provisoire / inspirée d'un émulateur / issue d'une analyse originale / validée contre le jeu de référence. Maintenir les identifiants FID et les anciennes preuves.
4. Après chaque mission, mettre à jour le journal ou document de mission : résultat, preuve, limites, critère franchi, prochain blocage. Pas de changement silencieux de phase ni de redéfinition des objectifs. Chat normal par défaut ; Work uniquement si obstacle technique avéré. Aucune dépense sans autorisation ; ressources autorisées, environnement de test isolé.
5. Les conversations sont séparées : ce fichier est la référence commune versionnée. Ajouter une instruction de projet demandant sa consultation. Si inaccessible, déclarer la limite et ne pas inventer son contenu. Les exceptions et changements de phase nécessitent un accord explicite du propriétaire ; les tâches de correction directement nécessaires à P1 peuvent être menées dans le périmètre convenu.

6. Analyse des références techniques : consulter la documentation ET lire les codes sources accessibles et autorisés des émulateurs et outils pertinents, suivre les appels et les structures de données jusqu'au comportement recherché. Ne pas s'arrêter à un README ou à une description si le code est disponible. Comparer les implémentations et les preuves, puis écrire notre propre solution C# adaptée à Fiesta Lab, en respectant les licences et sans copier de code non autorisé. Signaler les sources indisponibles, les hypothèses, les limites de sécurité et les écarts non validés. Cette méthode s'applique à toutes les phases dans leur périmètre, sans réactiver automatiquement PDB/Ghidra.

7. **Interdiction permanente de contacter des tiers (décision du propriétaire du 5 décembre 2026).** Ne jamais contacter de développeur, mainteneur, éditeur, ayant droit, forum, support ou autre personne au nom du projet. Aucun email, message privé, commentaire, ticket, issue ou demande externe, et ne pas proposer au propriétaire de le faire à notre place. Exploiter exclusivement les ressources déjà disponibles, les sources publiques accessibles et les tests locaux autorisés, sans contourner les protections ni présumer d'une autorisation absente. Si une ressource indispensable manque, rechercher une alternative autonome, puis consigner le blocage si aucune solution conforme n'est établie.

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

## Situation de départ
Le dernier workflow M025 vérifié a réussi le 2 décembre (https://github.com/jeff97223/Fiesta-Lab/actions/runs/46871289951) ; il valide des contrôles du prototype, pas une session avec le vrai client. Aucun critère J01–J06 n'est déclaré validé de bout en bout à cette date dans ce document. Prochaine action P1 : audit du chemin critique réseau/client et des ressources existantes, puis spécification et implémentation du minimum nécessaire au premier échange réel, avec test reproductible. Les trois chantiers conservent leurs acquis ; aucun travail n'est effacé.

## Point d'entrée opérationnel — essai Folder Structure v0.1 (5 décembre 2026)
Après lecture de cette feuille de route, consulter [AGENTS.md](../AGENTS.md) et [PROJECT-INDEX.md](PROJECT-INDEX.md) pour retrouver la mission active, les sources et les preuves, puis poursuivre le chemin critique P1. Essai sur les trois prochaines missions ordinaires, sans refonte ni tâche de benchmark séparée. ROADMAP-001 reste l'autorité ; aucune phase ni priorité modifiée.

## Clarification permanente — XTrap et interopérabilité NA2016 (7 décembre 2026)
Le propriétaire précise que son emploi antérieur du mot « neutraliser » désignait la recherche d'une compatibilité du client NA2016 avec son propre émulateur de test, et non la triche ou l'intervention sur les serveurs officiels Gamigo. Le but P1 est de pouvoir entrer réellement en jeu et tester les fonctionnalités déjà développées. XTrap n'est pas un objectif autonome de P1.
Le propriétaire a proposé un service provisoire de compatibilité (« mini-émulateur XTrap », analogie fonctionnelle avec GamigoZR), puis à terme un système de sécurité propre à Fiesta Lab. Consigner cette proposition comme intention et piste non validée, non comme spécification réalisable ou décision d'implémenter un substitut à une vérification anti-triche. Le rôle exact de GamigoZR et la possibilité d'utiliser NA2016 sans modification ne sont pas établis par cette clarification. Privilégier les interfaces documentées et autorisées, les clients compatibles et les composants maîtrisés ; ne pas falsifier de validations, contourner les protections natives ni reproduire des échanges de sécurité pour les éluder.
Méthode : distinguer la demande d'interopérabilité de la demande de contournement ; examiner les dépendances, sources accessibles, journaux et observations locales autorisées utiles au diagnostic et les échanges de gameplay pertinents. Si une opération précise n'est pas réalisable ou est hors périmètre, le signaler dès que possible, en expliquant la limite et les alternatives réalisables. Ne pas demander une longue collecte ou décompilation pour un résultat que l'assistant sait ne pas pouvoir fournir ; ne pas bloquer les analyses légitimes par association avec XTrap. Ne pas répéter les avertissements déjà examinés sans élément nouveau pertinent. La clarification ne modifie ni les limites de sécurité, ni les phases, ni le standby PDB/Ghidra hors exception P1 documentée. Aucun nouveau blocage ou résultat d'exécution n'est démontré par cet échange.
