# GM-STUDIO-001 — Fiesta GM Studio
Créé le 6 décembre 2026 à la demande du propriétaire. Nom de travail provisoire : Fiesta GM Studio. Statut : RÉFÉRENCÉ / STANDBY. Aucun prototype, développement, test ou déploiement autorisé dans cette étape. Reprise sur décision explicite du propriétaire dans le cadre de ROADMAP-001 ; priorité active P1 et captures du vrai client inchangées.

## 1. Vision et séparation des outils
Créer une encyclopédie interactive et un outil GM/administrateur rapide, bien plus pratique qu'un lecteur SHN traditionnel. Application indépendante du Control Center (CC), distribuable aux GM sans leur donner accès à SQL Server, aux services Windows, à la configuration ou aux identifiants d'administration technique.
- CC : administration technique, supervision, SQL, services, sauvegardes. À terme accès distant privé et authentifié pour les personnes autorisées, pas ouverture à tous les GM. VPN proposé, modalités à décider ultérieurement.
- GM Studio : consultation du catalogue local, recherche, génération et copie de commandes GM. Exécution dans le jeu soumise aux permissions GM réelles du personnage ; pas d'élévation des droits ni de connexion directe à SQL Server de production nécessaire à la consultation.

## 2. Fonctionnalités envisagées
Recherche instantanée par nom en jeu (langue/version à distinguer), nom interne/InxName, ID, texte partiel, filtres combinables, tri alphabétique et sur les colonnes, classement par thèmes, favoris, recherches récentes, sélection multiple et fiches détaillées. Conserver les champs techniques d'origine ainsi que les libellés lisibles ; ne pas inventer les significations des champs inconnus.
| Domaine | Critères et informations proposés |
|---|---|
| Objets | ID, nom, classe, WhoEquip et champs de classe/équipement associés selon version, niveau, rareté, emplacement |
| Équipements | Dégâts, défense, critique, amélioration, bonus |
| Costumes | Apparence, durée, bonus, emplacement |
| Monstres | Niveau, HP, dégâts, cartes, boss, butins |
| PNJ | Nom, emplacement, fonction, boutique |
| Compétences | Classe, niveau, effets, dégâts, cooldown |
| Cartes | Nom, ID, portails, monstres présents, plans |
| Quêtes | Niveau, PNJ, objectifs, récompenses |

Copie presse-papiers à la demande : ID seul, nom interne seul, commande GM standard, commande avec paramètres (quantité, niveau d'amélioration, coordonnées et autres arguments réellement disponibles), éventuellement plusieurs commandes pour un ensemble d'objets. Référentiel de syntaxe par version, arguments et permissions à vérifier dans les ressources et en jeu ; pas de syntaxe inventée. Exemple historique ShortBow, ID 1250, dégâts de base 3–6, amélioration maximale +10, commande illustrative `&makeitem ShortBow -u10` à valider selon version.

## 3. Données et représentations graphiques
Exploiter les fichiers client et serveur autorisés, rapprochements par identifiants vérifiés plutôt que noms supposés identiques, conserver provenance, schéma, empreintes et version des sources. Distinguer données de présentation du client, données de gameplay du serveur, divergences et données non résolues. Importer à l'installation/mise à jour, pas à chaque recherche. Prévoir miniatures originales des objets, aperçus costumes/équipements, monstres/PNJ, images/plans des cartes ; formats graphiques, liens SHN-vers-ressources et droits de distribution à vérifier. Préparer les miniatures à l'avance, cache graphique, chargement à la demande. Vision 3D rotative et animations facultatives ultérieurement ; ne pas rendre cette fonction obligatoire ni prétendre que le rendu est déjà disponible.

## 4. Architecture recommandée (non arrêtée définitivement)
Client + serveur → importateur/indexeur hors ligne → catalogue SQLite indexé + cache graphique → application portable. Préférence initiale Windows C#, données séparées de l'exécutable plutôt que recompilation ou DLL de données à chaque mise à jour. FTS5 à envisager pour recherche textuelle, index sur ID, InxName, nom et filtres, pagination/virtualisation des listes. Comparer les solutions par mesures réelles ; aucun besoin de serveur SQL distant, pas de requête au serveur de jeu pour les recherches locales. Générer un catalogue par version et langues disponibles, import depuis les dossiers locaux ou catalogue préparé par l'administrateur à partir de ressources autorisées. Prévoir mises à jour reproductibles et contrôle d'intégrité ; ne pas publier les ressources privées ni distribuer inutilement les données serveur confidentielles. Une version web indépendante peut être étudiée ultérieurement : mise à jour centralisée vs réseau, hébergement, gestion d'accès et coût ; aucun choix web imposé maintenant.
Objectifs proposés, non mesurés : recherche courante <50 ms sur catalogue indexé (préciser matériel, volume, cache froid/chaud et latence UI), démarrage 1–3 s, consultation hors connexion, zéro sollicitation du serveur de jeu par le catalogue local. Évaluer CPU/RAM, taille du catalogue et cache, temps d'import, exactitude des résultats et images. Aucune dépense sans autorisation.

## 5. Extensions à envisager
Comparateur d'équipements ; créateur de sets avec copie groupée de commandes ; générateur de commandes GM ; catalogue de butins bidirectionnel ; gestion multiversion NA2016/CN2012/TW2008 et autres versions identifiées ; détection des incohérences client/serveur ; fiches techniques complètes ; atelier d'édition et export SHN pour administrateurs à terme, distinct des usages de consultation GM, avec sauvegardes, validation et retour arrière. Aucun changement automatique des fichiers du jeu ou du serveur envisagé à cette étape. Permissions, format d'échange et périmètre d'édition à préciser avec le propriétaire.

## 6. Acquis et références
Réutiliser les travaux consignés dans [M026](M026-P1-client-transport.md), notamment les trois SHN ItemInfo, ItemInfoServer et ItemServerEquipTypeInfo : 14 999 / 14 999 / 34 lignes (30 032 enregistrements), 57 / 17 / 26 colonnes, export CSV UTF-8 BOM et SQLite avec manifeste ; intégrité SQLite vérifiée dans l'étape historique. Il s'agit de deux tables liées de 14 999 lignes et d'une table de 34 lignes, pas de 30 032 objets distincts. [Dossier privé des exports](https://drive.google.com/drive/folders/101PI_avv-PChTF6_1V4H02WlTRlAlD_M), [archive CSV/SQLite/manifeste](https://drive.google.com/file/d/11aYa5iROyEP1GVgoVS-tBB7hdl4NJ5DS/view?usp=drivesdk), [sources serveur Shine](https://drive.google.com/drive/folders/1aiguQH22RTfQkuHIuRcfBF0MxHq_1VER). Inventaire historique : 199 SHN sur 215 entrées directes ; toutes les tables n'ont pas été converties. Exploiter les sources du lecteur SHN déjà étudiées, notamment skeleten/SHN-Editor, et les ressources client/serveur existantes ; vérifier formats, correspondances et licences avant toute implémentation. Liens repris du rapport historique, non revérifiés dans Drive lors de cet enregistrement.

## 7. Reprise future
À l'ouverture du chantier, relire ROADMAP-001, AGENTS.md et cette fiche ; confirmer le périmètre initial et la technologie avec le propriétaire. Proposition de premier périmètre futur : catalogue d'objets NA2016 local, filtres et tris, miniature vérifiée, copie de commandes, benchmark sur données réelles ; élargir ensuite selon besoins. Aucun prototype ni chantier actif aujourd'hui. Les propositions d'architecture, extensions et cibles de performance sont des orientations, non des résultats validés. PDB/Ghidra restent standby conformément à ROADMAP-001.
