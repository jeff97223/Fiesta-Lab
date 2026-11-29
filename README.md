# Fiesta Lab v0.1-alpha — M010-P0
29 novembre 2026. Prototype original C#/.NET 10, sans code ni données de jeu tiers. Non compilé : aucun SDK disponible dans le conteneur, DNS Microsoft inaccessible. GitHub Actions est préparé mais non exécuté. Aucune dépense engagée.

## Portée
Simulation monopropriétaire en mémoire : grille 32×32, obstacles ponctuels, un pas par commande, portée Manhattan, dégâts fixes, cooldown en ticks, XP unique, butin réservé au tueur, limite de sac, carte inactive sans joueur. Les constantes sont arbitraires pour tests synthétiques, pas des valeurs Fiesta. Pas d'authentification, réseau, IA, persistance, vrai SHN, respawn, multi-thread, vitesse réelle, expiration des drops ni compatibilité client. Les ID de mobs sont uniques durant la vie du monde; Leave perd l'état du joueur. Aucun usage en production.

## Validation cloud
Dépôt privé Fiesta-Lab, branche main. Garder les dépenses GitHub à zéro avec arrêt sur limite si applicable, vérifier quota disponible. Actions > Fiesta Lab - validation du noyau > Run workflow. Déclenchement manuel uniquement, Linux standard, timeout 10 min, permissions contents:read, pas de secrets personnalisés ni d'exécutables tiers. Les actions officielles sont référencées par version majeure : figer les SHA après vérification avant un usage durable. Le runner est éphémère, pas un hébergement de jeu. Si le workflow est absent de main, le bouton peut manquer. Aucun résultat de tests C# tant qu'un run n'a pas eu lieu.

## Validation locale facultative (SDK 10 déjà installé)
    dotnet run --project tests/FiestaLab.Checks/FiestaLab.Checks.csproj -c Release

## M009 — suites séparées (avant intégration)
Les révisions exactes et empreintes des trois archives originales sont dans docs/upstream-lock.json. Ne pas exécuter automatiquement du code tiers. Examiner les sources, tests, scripts et fichiers MSBuild, puis compiler sur un runner éphémère séparé sans accès aux secrets. Commencer par les trois projets de FiestaLib (Networking, Config, Shn) et src/Fiesta.Emu.Zone/Fiesta.Emu.Zone.csproj; exécuter le test de framing M009 et les suites Emu Zone après revue. Consigner échecs, ignorés et tests connus rouges. Collab ensuite (dépendances externes). Ne pas contourner le blocage de l'archive NA2016 ni la lancer.

## Suite
M010-P1 : valider ce noyau, définir interfaces domaine/protocole/persistance, choisir une seule version client après obtention légale et sûre, puis importer des données SHN contrôlées. Remplacer la logique synthétique seulement par des règles vérifiées. Les références de M008/M009 restent intactes.
