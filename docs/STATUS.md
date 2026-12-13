# Fiesta Lab — État opérationnel

**9 décembre 2026 — P1, jouabilité réelle.** Critères J01–J06 : [ROADMAP-001](ROADMAP-001.md). Aucun parcours complet avec le vrai client n'est encore validé.

## Dernière version moteur vérifiée
Commit 1089c24394ad6079be50a55cb9d4ccabc4427006 : [CI complète](https://github.com/jeff97223/Fiesta-Lab/actions/runs/48918050898) réussie (66 Transport, 353 World, Core), [ServerHost Windows](https://github.com/jeff97223/Fiesta-Lab/actions/runs/48918050810) réussi (63 Host, diagnostics et publication), [LoginHost Windows](https://github.com/jeff97223/Fiesta-Lab/actions/runs/48918050842) réussi (66 Transport, diagnostics et publication). [Artefact ServerHost](https://github.com/jeff97223/Fiesta-Lab/actions/runs/48918050810/artifacts/16591896797), [artefact LoginHost](https://github.com/jeff97223/Fiesta-Lab/actions/runs/48918050842/artifacts/16591849157). Fixture minuscule et refus de la variante majuscule validés en CI ; résolution du rejet local non confirmée.

### Référence diagnostic Login du 11 décembre
Commit 9e38691849e5d8a9d915da5517021e8384f517eb : [CI complète](https://github.com/jeff97223/Fiesta-Lab/actions/runs/48915391602) réussie (66 Transport, Core/Network/World), [ServerHost Windows](https://github.com/jeff97223/Fiesta-Lab/actions/runs/48915391736) réussi (63 Host, diagnostics et publication), [LoginHost Windows](https://github.com/jeff97223/Fiesta-Lab/actions/runs/48915391619) réussi (66 Transport, diagnostics et publication). [Artefact ServerHost](https://github.com/jeff97223/Fiesta-Lab/actions/runs/48915391736/artifacts/16589779736), [artefact LoginHost](https://github.com/jeff97223/Fiesta-Lab/actions/runs/48915391619/artifacts/16589224076). Diagnostic de rejet facultatif et expurgé validé sur fixtures ; essai local propriétaire restant.

### Référence Tab08 du 11 décembre
Commit 65ab9a4c8f851f762a7e99016f164cbbc523891b : [CI complète](https://github.com/jeff97223/Fiesta-Lab/actions/runs/48910498607) réussie (353 World, Core/Network), [Windows ServerHost](https://github.com/jeff97223/Fiesta-Lab/actions/runs/48910498696) réussi (63 Host, diagnostics hors ligne et publication). [Artefact Windows](https://github.com/jeff97223/Fiesta-Lab/actions/runs/48910498696/artifacts/16588008021) disponible jusqu'au 19 décembre 2026 01:07 UTC. Correctif Tab08 validé sur les 14 listes de référence ; essai local propriétaire encore nécessaire.

### Référence historique du 9 décembre
Commit 2fb7040f78db65807bb20f2f9f59262bda60ae81. [CI complète](https://github.com/jeff97223/Fiesta-Lab/actions/runs/48464190165) : core/network/world réussis (17 pathfinding, 14 budget, 11 équité, 341 world, 49 transport, 19 framing). [Windows ServerHost](https://github.com/jeff97223/Fiesta-Lab/actions/runs/48464190125) : 60 contrôles et diagnostics réussis. Navigation réelle des données : 88 cadres actifs, 0 recherche demandée dans ce scénario ; détours prouvés en synthétique. Table réseau native intégrée, archive Shine non requise. Diagnostics hors ligne : --check-protocol, --check-roun et --check-world.

Acquis : chaîne de session synthétique, création/sélection, deux cartes RouN/RouCos01, IA, combat, XP, compétences élémentaires, inventaire simple, commerce limité, sauvegarde JSON et reconnexion. RouCos01 : 660/760 monstres placés, 100 exclus. Hôte mono-session ; admission réelle non établie. Tests synthétiques et résultats de compilation ne prouvent pas J01–J06.

Admission locale : le fournisseur permissif des exécutables est supprimé. Login
charge un fournisseur de confiance externe sur configuration explicite, sinon
refuse sans ticket. Zone refuse tant que son authentification indépendante n’est
pas raccordée. Les tests de gameplay restent indépendants de tout plugin réel.

## Prochaines actions P1
1. Nettoyage documentaire effectué (7067edf) ; remplacement des instructions ChatGPT confirmé par le propriétaire.
2. Correction runtime validée : annulation locale distincte de l'arrêt serveur, horloge monotone à lecture sans effet, reprise sans double tick. 54 contrôles ServerHost réussis. Horloge active et propriétaire unique ; ordonnanceur permanent, I/O lente et gestion multi-session restent à traiter.
3. Autosave raccordé et validé (58 contrôles). Intervalle provisoire 30 s de gameplay actif configurable ; écriture synchrone, aucune garantie de perte maximale en cas de crash/échec disque. Pathfinding M019–M021 raccordé et CI validée. Cycle de vie du butin solo : délais natifs par objet lus dans ItemInfoServer.shn ; réservation libérée, expiration et récupération des handles, même sur carte endormie lorsque le temps monde avance. CI complète demandée (37 Reward, 343 World, 61 ServerHost attendus). Échéances hors gameplay toujours suspendues ; identité de session avant libération, groupe/raid/quêtes et comportement exact du rafraîchissement client restent à vérifier.
4. Diagnostics hors ligne sur les données du propriétaire, essai réel autorisé et validation J01–J06 dès que possible ; corriger les blocages observés. Préparer l'architecture multi-session et confirmer le passage au chantier multijoueur avec le propriétaire.

Audit V4.3 : révision 88ca73a721762e5e60e03bb20a407ca0560668c0, rapport Markdown remis dans le projet ChatGPT (9 décembre). Revue ciblée, pas de certification exhaustive ni de nouvelle compilation. Constats antérieurs et preuves : [M026](M026-P1-client-transport.md) ; [FID](M022-fidelity-register.md). Impacts M024/M025 optionnels non activés : pertinence à vérifier, pas une régression démontrée. Investigation complète des données et mesures de charge à poursuivre selon les besoins. PDB/Ghidra : standby conformément à ROADMAP.

## Vérification de l'organisation
Évaluer la nouvelle reprise sur trois missions ordinaires : fichiers consultés, recadrages, répétitions, oublis, preuves et durée si mesurable ; pas de mission artificielle. Historique de l'essai initial dans l'ancienne version de PROJECT-INDEX. Le propriétaire décide des ajustements. Gain de volume documentaire vérifiable ; gain de temps pas encore démontré.

## Correctif de démarrage signalé le 11 décembre 2026
`Invalid merchant row Tab08` lors de `--play` sur les données du propriétaire. Le parseur initial acceptait déjà Tab08 et les onglets contigus jusqu'à Tab255 ; l'exception désigne le nombre de champs ou la numérotation Rec, pas la borne d'onglet. Correctif : indexer les onglets et lignes par clés numériques, conserver les positions Rec*6+col, accepter les trous et l'ordre physique différent, refuser doublons, schéma/ligne incomplets et dépassements de représentation. Diagnostic enrichi avec nom du fichier, onglet et cause. 14 listes marchands Skill du référentiel public NA2016 épinglé, jusqu'à Tab12, revues sans reproduire l'exception ; toutes ajoutées à la préparation CI. CI-full et build ServerHost demandés, 351 World/62 Host attendus ; validation avec le fichier exact du propriétaire encore nécessaire. Aucun changement de sécurité, de protocole ou de données installées.

### Suite du 11 décembre — cause reproduite
CI complète [48905908132](https://github.com/jeff97223/Fiesta-Lab/actions/runs/48905908132) réussie ; [Windows 48905908206](https://github.com/jeff97223/Fiesta-Lab/actions/runs/48905908206) échec après compilation : HednisSkillGrunt.txt contient deux blocs physiques Tab08, fusionnés par le lecteur amont. L'export Zone.c montre une recherche native du premier bloc. Correctif ciblé : préserver les déclarations, ne sélectionner que le premier onglet du même nom, maintenir les validations à l'intérieur des blocs et les positions numériques. 14 fixtures réexaminées, seul HednisSkillGrunt présente un onglet répété. Aucun fichier de jeu modifié. CI-full et build hôte redemandés, 353 World/63 Host attendus ; résultats et nouvel exécutable à confirmer avant essai sur données du propriétaire. Détails et limites : [M026](M026-P1-client-transport.md).

### Validation fonctionnelle et compteurs
Sur e787ce9, [CI 48909999688](https://github.com/jeff97223/Fiesta-Lab/actions/runs/48909999688) : Core/Network réussis, 353 World PASS ; [Windows 48909999419](https://github.com/jeff97223/Fiesta-Lab/actions/runs/48909999419) : 63 Host PASS, dont les 14 listes marchands et HednisSkillGrunt. Les deux suites échouent uniquement sur les anciens compteurs attendus (351/62). Seuils corrigés à 353/63, aucune assertion fonctionnelle supprimée, CI-full et Windows redemandés. Publication et diagnostics empaquetés restent à confirmer.

### Clôture CI du correctif Tab08
Les deux workflows du commit 65ab9a4 sont réussis ; 353 World et 63 Host, 14 marchands chargés, premier Tab08 Hednis vérifié, diagnostics empaquetés réussis. Nouvel exécutable publié dans l'artefact ci-dessus. Aucun essai réel du propriétaire encore confirmé. Détails et empreinte de l'archive dans M026.

### Diagnostic du rejet Login (11 décembre)
Le propriétaire rapporte que son fournisseur valide la session puis LoginRejected. Diagnostic local facultatif, FIESTALAB_LOGIN_DIAGNOSTICS=1, ajouté aux deux hôtes pour signaler uniquement la forme du champ mot de passe reçu (longueur, ASCII, profil hexadécimal, remplissage). Aucun octet ni identifiant exposé, aucune modification du contrôle d'admission ou du vérificateur. Quatre contrôles Transport, 66 attendus ; résultats CI et essai local à confirmer. Voir M026.

### Clôture CI du diagnostic Login
Les trois workflows du commit 9e38691 réussissent ; les quatre nouveaux contrôles Transport passent sur Linux et Windows. Artefacts publiés, diagnostics empaquetés réussis. L'origine du rejet local n'est pas encore confirmée ; aucune admission réelle validée par ces tests. Voir M026 pour preuves et limites.

### Alignement de la casse de la fixture Login (11 décembre)
Le propriétaire observe un champ de 36 octets, 32 caractères ASCII imprimables hexadécimaux minuscules avant NUL, remplissage zéro. Les deux hôtes configuraient la fixture en majuscules ; sur demande, passage de cette seule valeur de laboratoire en minuscules. Assertions Transport renforcées (format et correspondance exacte, refus de la variante majuscule) ; 66 contrôles attendus, diagnostic des deux casses conservé. Aucun changement du vérificateur ni de l'admission. CI et builds Windows demandés ; résolution du rejet à confirmer sur l'installation du propriétaire. Voir M026.

### Clôture CI de l'alignement de casse
Les trois workflows du commit 1089c24 réussissent, les assertions exactes de casse passent sur Linux et Windows, les artefacts sont publiés. Aucun changement de contrôle d'admission ni essai réel du propriétaire attesté. Détails et empreintes dans M026.

### Observation locale et audit de la sélection du monde
Le propriétaire rapporte l'acceptation du compte laboratoire et l'affichage de la liste des mondes après 1089c24. Nouvelle déconnexion à l'attente ou à la sélection ; cause non établie. Audit : boucle Login restrictive (2 requêtes reconnues, 16 maximum, délai global 30 s), fermeture volontaire après transfert réussi, endpoint World local cohérent. Motifs détaillés non journalisés, admission World réelle non attestée. Voir M026 ; aucune modification du moteur dans cet audit.

### Diagnostic de fin de sélection Login et transition World
FIESTALAB_LOGIN_DIAGNOSTICS=1 active un journal expurgé du motif de fin LoginSelection et des transitions GameSession vers World. Aucun contenu de paquet, ticket ni identifiant ajouté ; aucune modification des délais, opcodes acceptés ou décisions d'admission. 73 Transport et 67 Host attendus ; validation CI et essai local à confirmer. Voir M026.

### Observation locale World et diagnostic d'entrée/lobby
Le propriétaire rapporte que le transfert Login est envoyé et que le TCP World est accepté, avant LocalCancellation. Audit : délai d'entrée 15 s en plus des 60 s du lobby, et 15 s par traitement création/sélection. Pas de handshake World envoyé dans le code actuel ; cause exacte inconnue. Diagnostic facultatif de phase, réception expurgée et motif ajouté dans WorldEntry et WorldLobby ; aucun changement de protocole ou d'admission. CI complète précédente 48921688728 et builds 48921688751/48921688916 réussis. Nouveaux contrôles : 358 World, 67 Host, 73 Transport attendus ; résultats et essai local à confirmer. Voir M026.

### Initialisation du transport World
Observation propriétaire : connexion World acceptée, expiration de la première lecture après 15 s. En-tête WorldManager.h et code Pinata corroborent l'initialisation seed avant requête ; ordre natif réel non encore observé. Ajout du seed de transport existant avant lecture, diagnostic SeedSent, ticket obligatoire inchangé. CI et build précédents 48922818081/48922817995 réussis ; nouveaux contrôles 360 World, 71 Host, 73 Transport attendus. Validation et essai local à confirmer. Voir M026.

### Requête heure du serveur après entrée World (12 décembre)
Observation propriétaire sur 17cfc04 : handshake et admission World réussis, liste envoyée, lobby brièvement affiché puis rejet 0x080D vide. CI précédente 48924185228 et Windows 48924185191 réussies. En-tête WorldManager.h et code Pinata corroborent GAMETIME_REQ/ACK (réponse heure locale sur trois octets). Traitement ajouté uniquement au lobby admis, contrôle de longueur stricte, journal GameTimeSent ; délais et admission inchangés. 364 World, 75 Host, 73 Transport attendus. CI et essai réel du nouveau correctif à confirmer ; aucun parcours Zone réel attesté. Voir M026.

### Correction de compilation GAMETIME et progression locale (12 décembre)
Build ServerHost 48928940979 réussi (75 contrôles, artefact 16596991617) ; CI 48928940961 Core/Network réussis, World échoue uniquement à la compilation CS0136. Renommage local du test server vers timeServer et référence associée ; moteur inchangé. Le propriétaire rapporte lobby stable, création et persistance, sélection et tutoriel jusqu'à ZoneUnavailable. Aucun fournisseur Zone configurable par environnement dans ServerHost ; l'admission indépendante demeure non raccordée. Nouvelle CI demandée, 364 World attendus ; entrée réelle RouN non validée. Voir M026.

### Chargeur externe d'admission Zone (12 décembre)
CI 48931616302 de 8a1625e réussie. Ajout demandé de FIESTALAB_ZONE_ADMISSION_PLUGIN : contrat IZoneAdmissionProvider distinct et contexte immuable, chargeur DLL de confiance, refus par défaut et en cas d'erreur ; aucun mécanisme d'authentification fourni, contrôles GameSessionHost inchangés. Tests avec fixture séparée uniquement de refus et scénarios d'échec, 107 Host attendus (364 World, 73 Transport inchangés). Nouvelle CI/build et essai réel à confirmer. Voir M026.

### Diagnostic structurel entrée Zone (12 décembre)
CI 48932616390 et Windows 48932616354 du chargeur Zone réussies. Le propriétaire rapporte retour du transport externe après envoi du seed puis ZoneRejected ; authentification indépendante effective non établie par ce journal. WorldEntry reçoit son transport de l'hôte, le seed World et la configuration du transport proviennent de la même valeur. ZoneRejected regroupe les refus de format, cohérence réservation/personnage, intégrité et entrée domaine. Diagnostic facultatif des phases Provider, MapLoginRead, MapLoginValidation, InitialLoad : opcode/longueur seuls, refus agrégé, délai/annulation/erreurs structurelles. Aucun contrôle individuel ni valeur sensible exposé, aucun changement de protocole ou d'admission. Assertions des sept scénarios Host mises à jour (107 attendus), 364 World/73 Transport inchangés. Nouvelle CI/build et essai réel à confirmer. Voir M026.

### Diagnostic du délai de chargement initial (12 décembre)
CI 48942542329 et Windows 48942542333 réussies. Le propriétaire rapporte MapLoginValidation Completed puis InitialLoad OperationCancelled ; le journal ne démontre ni l'authentification indépendante du pair ni la cause exacte. Waiting précède l'appel de chargement, dont le délai propre est de 15 s, distinct des 30 s d'admission/lecture. Diagnostic de durée configurée et remontée du délai local expiré ajoutés ; refus, durée et nettoyage inchangés. Aucun détail de séquence ni trace par paquet supplémentaire. Assertions Host existantes actualisées, 107 Host/364 World/73 Transport attendus. Branche d'expiration non encore exercée par un nouveau test dédié. Nouvelle CI/build à confirmer. Voir M026.

### Diagnostic par phase interne du chargement initial (12 décembre)
CI 48979043862 et Windows 48979043848 réussies sur 6f542b8. Ajout de traces structurelles facultatives de préparation, écriture, attente de lecture et finalisation, avec motif agrégé de fin ; aucun détail par paquet, durée et admission inchangées. Assertions de réussite Host actualisées ; 107 Host/364 World/73 Transport attendus. CI/build et chemins d'erreur internes à confirmer. Voir M026.

### Test synthétique d'expiration en lecture InitialLoad (12 décembre)
CI 48981667299 et Windows 48981667374 réussies sur df3c233. Le propriétaire rapporte Read/DeadlineExpired ; les écritures sont achevées avant cette phase, mais interprétation client non attestée. Ajout d'un scénario hôte synthétique de silence jusqu'au délai de production, vérifiant traces de fin, absence de gameplay, fermeture et identité conservée, puis reconnexion valide. Aucun changement moteur, admission ou trace individuelle ; 115 Host attendus, 364 World/73 Transport inchangés. CI/build à confirmer. Voir M026.

### Audit de longueur du chargement (12 décembre)
CI 48988749828 et Windows 48988749898 réussies sur 78008ae. Les exports Zone.h et Zone.c confirment que la longueur native 244 inclut l'opcode, contrairement à la longueur du corps du codec C# (242). L'ajout proposé de deux octets de padding n'est pas corroboré ; conserver le codec et la montée de niveau inchangés. Preuve et réserves consignées dans M026 ; cause du délai réel non résolue. Mise à jour documentaire seulement.

### Contrôle de non-régression des paramètres de progression (12 décembre)
Lecture des structures natives et de la projection partagée : paramètres P1 incomplets, statistiques de base et HP/SP issus des tables de classe modifiables. Deux assertions ajoutées au scénario de progression hors admission (six statistiques, bornes XP, maxima HP/SP), 366 World attendus ; 115 Host et 73 Transport inchangés. Aucun changement moteur ou résolution du délai client démontrée. CI à confirmer. Voir M026.

### Audit des données de classe (13 décembre)
CI 49047827200 de 5aa16a3 réussie (366 World attendus). Inventaire de 27 tables originales, en-têtes et début de cinq tables de classes effectivement lus : catalogue actuel projette 10 des 33 colonnes communes. Pierres, résistances et autres paramètres de classe non chargés par ce catalogue ; impact sur InitialLoad non démontré. Analyse exhaustive des 27 tables non achevée (limite d'appels). Aucun changement moteur ou protocole ; voir M026.

### Options d'interface World et diagnostic de lecture Zone (13 décembre)
Sources WorldManager.c/h examinées. Six options UI par défaut après sélection World réussie (trois nouvelles, raccourcis en format natif fixe 309 octets) ; réponse PrisonInfo uniquement dans le lobby sans personnage actif ; aucune réponse de sanction pour un personnage sélectionné ou via Zone. Trace opcode/longueur de la première trame reçue pendant InitialLoad:Read, séquence et délai inchangés. Pas de lecture World après transfert ajoutée, pas de validation client réel. 367 World/123 Host/73 Transport attendus ; CI et build à confirmer. Voir M026.

### Lecture World durant le chargement Zone (13 décembre)
Base 539e2a7 ; ses deux CI réussies. Ajout lecteur World borné après sélection jusqu'au gameplay, journal opcode/longueur, traitement requêtes options et PrisonInfo du personnage local sur World et Zone. Handoff sans perte de trame partielle via patch de lecture asynchrone ; statut de prison local persistant facultatif et projection BASE_CMD, sans gestion des sanctions/expiration. Tests adaptés et étendus ; 368 World/125 Host/75 Transport attendus, CI/build à confirmer. Aucun changement de la validation d'admission ni délai initial. Voir M026.

### Première apparition réelle rapportée et heartbeat World (13 décembre)
Base 8a20b37 : trois workflows précédents réussis. Le propriétaire rapporte JTaiM visible sur RouN avec le client réel, suivi d'une coupure sur ACK heartbeat 0805 vide pendant WorldLoading. Contrat natif vérifié : ACK 0805 sans réponse ; REQ 0804 avec ACK vide. Traitement partagé dans World loading et gameplay ; tests TCP avant et après 1803, aucune modification admission/format/délai. 129 Host/368 World/75 Transport attendus. Nouvelle CI/build et maintien de session client réel à confirmer. P1 continue. Voir M026.

### Rafraîchissement KQ World après heartbeat (13 décembre)
Base 8cb777e ; le propriétaire rapporte réception de 1803 et démarrage FinalWrite, annulé après 581B vide sur World. WorldManager.h/c identifient NC_KQ_LIST_REFRESH_REQ, pas une guilde. Réponse 581C native time32 + tm (40 octets corps) uniquement au premier rafraîchissement par session ; ensuite aucun delta lorsque le calendrier P1 est vide. État partagé loading/gameplay, aucune KQ active inventée, aucune modification admission ou délai. Tests TCP avant 1803 et après handoff/reconnexion, refus des corps non vides et opcodes inconnus conservé. 133 Host attendus, 368 World/75 Transport inchangés ; CI/build et essai réel à confirmer. Voir M026.

### Entrée gameplay réelle rapportée et premier paquet ACT_CHAT (13 décembre)
Base 5cf0426 : CI 49115045949 et Windows 49115045903 réussies (133 Host) ; artefact 16677105315. Le propriétaire rapporte FinalWrite Completed, InitialLoad Completed puis UnsupportedZonePacket 2001 et fermeture propre. Zone.h/c identifient NC_ACT_CHAT_REQ (pas NC_MISC), corps variable ; réponse native SOMEONECHAT 2002. Projection locale P1 du chat ordinaire avec handle serveur et couleurs par défaut ; variantes non mutantes refusées sans coupure, commandes & et liens d'objets non exécutés/non relayés. Heartbeat Zone 0804/0805 traité et traces opt-in opcode/longueur/disposition ; 2003/2005 raccordés à l'adaptateur de déplacement P1 existant, garde position inchangée. Aucun autre opcode accepté arbitrairement, ni changement admission. 141 Host attendus, 368 World/75 Transport inchangés. CI et essai réel à confirmer ; entrée gameplay observée, déplacement/combat et stabilité client réel non attestés. Voir M026.

### Initialisation automatique Zone et inventaire récompenses (13 décembre)
Base 5f7144e : CI 49157906579 et Windows 49157906596 réussies (141 Host). Clarification propriétaire : aucune action manuelle ; client envoie automatiquement 2001 (13 octets, DroppedCommand), trois 200B vides puis 302C (2 octets) avant UnsupportedZonePacket. 302C est NC_ITEM_REWARDINVENOPEN_REQ, ushort page, 24 entrées par page. Projection P1 302D vide (count=0 et octet supplémentaire zéro, longueur native déduite du calcul C), aucun stockage de récompenses implémenté ou modifié. Requêtes secondaires identifiées 201C/3020/3028/4416 de longueur native ignorées et journalisées, sans réponse ni action ; inconnues, tailles invalides et chemins critiques restent stricts. Tests TCP rafale automatique synthétique, pages 0/1, quatre requêtes secondaires, heartbeat et chat après rafale, journal ; 147 Host attendus, 368 World/75 Transport inchangés. CI/build et nouvel essai réel à confirmer. Voir M026.
