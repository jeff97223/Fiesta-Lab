# Fiesta Lab

Émulateur C#/.NET 10 expérimental de Fiesta Online NA2016. Priorité : obtenir un parcours réellement jouable, puis valider la fidélité et développer les améliorations. Le moteur, le protocole et la persistance sont en développement ; ce n'est pas un serveur de production.

## État
Composition locale de deux cartes (RouN, RouCos01), création/sélection, IA et combat élémentaire, XP, objets simples et sauvegarde JSON. Validation principalement synthétique ; une session à la fois. Compatibilité client réelle et admission non validées. Résultats actualisés : [STATUS](docs/STATUS.md). Objectifs : [ROADMAP-001](docs/ROADMAP-001.md).

## Diagnostics Windows
Le paquet préparé par GitHub Actions est autonome (win-x64). Avec les fichiers de données originaux autorisés déjà disponibles :
- `FiestaLab.ServerHost.exe --check-protocol` : vérification de la table réseau native intégrée.
- `FiestaLab.ServerHost.exe --check-roun "<dossier 9Data/Shine>"` : diagnostic hors ligne de la carte de départ.
- `FiestaLab.ServerHost.exe --check-world "<dossier 9Data/Shine>"` : diagnostic deux cartes, sauvegardes temporaires.
Le mode `--play <dossier 9Data/Shine>` existe pour le développement local mais n'est pas certifié compatible avec le client réel. Sauvegarde périodique JSON après tick : 30 secondes de gameplay actif par défaut ; variable d'environnement `FIESTALAB_AUTOSAVE_SECONDS` (entier positif en secondes) pour modifier l'intervalle avant le démarrage. La sauvegarde à la fermeture reste en place. Les données de jeu et le client ne sont pas distribués avec le paquet. L'archive Shine Engine n'est plus nécessaire au transport. Le LoginHost séparé est un outil de diagnostic.

**Admission réseau locale.** Sans plugin valide, `LoginHost --version-diagnostic` et
`ServerHost --play` refusent la session sans annoncer de monde ni émettre de ticket.
Pour configurer un fournisseur de confiance, attribuer à `FIESTALAB_ADMISSION_PLUGIN`
le chemin absolu de sa DLL externe. Elle doit exposer une seule classe publique concrète
implémentant `ISecurityAdmissionProvider`, avec un constructeur public sans argument.
Une instance est créée par connexion. Le protocole Login NA2016 exige aussi
`ILoginSecuritySession` pour produire son défi de session ; sans défi valable, Login
refuse. Aucun plugin d'admission réel n'est fourni. Le chargement n'est pas un bac à sable :
la DLL s'exécute avec les permissions du serveur. N'utiliser que du code vérifié, conservé
dans un emplacement non modifiable par les utilisateurs du service.

L'admission Zone exige une authentification indépendante ; en attendant, l'hôte
réseau la refuse, même après un Login validé. Les diagnostics hors ligne et les
tests automatisés de gameplay n'ont besoin d'aucun plugin externe.

## Développement
[Guide de travail](AGENTS.md), [sources](src), [contrôles](tests), [outils](tools) et [Actions](https://github.com/jeff97223/Fiesta-Lab/actions). Les révisions amont sont dans [upstream-lock.json](docs/upstream-lock.json). Les builds s'appuient sur les dépendances épinglées et les workflows ; les runners CI ne sont pas des serveurs de jeu. Respecter les licences et la provenance ; le dépôt public ne confère pas de droits sur les données du jeu. L'historique des missions est conservé dans [docs](docs) et Git.
