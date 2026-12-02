# M025 — Impacts engagés multiples (FID-007)
Référence : Emu Zone 283e8ec41aff0c90c57f55c6d017fb4da58adf35, Mob/NormalAttackDamageDelay.cs relu. FIFO par échéance, montant et cible capturés; le port ne démontre pas à lui seul la parité retail.
## Audit privé
Relecture Python des trois SHN locaux NA2016 (empreintes SHA256 identiques M023/M011, longueurs de colonnes, enregistrements et fin de fichier vérifiés). 1630 candidats physiques selon filtres type/HP/niveau/NPC/détection 0..2, première arme sans skill, HitType 0, MinWC<=MaxWC, MinMA<=MaxMA, HitTime<=SwingTime. Taux 1000, calcul entier amont. 4 candidats impact>=intervalle, aucun intervalle nul, maximum ceil(impact/intervalle)=2 sur ces candidats.
| Nom index | Impact dixièmes | Période dixièmes |
|---|---:|---:|
| KQ_U_BabyDragon |25|23|
| KQ_H_SmallProck |6|5|
| KQ_H_KissLips |7|5|
| Job1_Fighter-f |14|10|
Ces profils sont désormais représentables arithmétiquement; aucun test C# sur tables privées complètes ni spawn de ces quatre mobs réalisé.
## Implémentation
Option explicite MobImpactPolicy.QueuedCommitted sur le chemin existant CatalogCombatMap/AddMob/ReplaceDeadMob; défaut Revalidate et Committed M024 inchangés. MobTimingProfiles.Create(...,allowOverlappingImpacts:true) sélectionné par CatalogCombatMap uniquement avec ce mode. Période strictement positive, délai >=0, ratio borné à 64 impacts en attente par mob (contrainte locale, rejet explicite). File FIFO allouée au premier lancement non instantané; calendrier fixe, lancement au plus un par tick, pas de rattrapage des lancements après saut d'horloge. Traite toutes les échéances dues avant le nouveau lancement; dégâts et admission capturés. Vérification vivante au moment de l'impact (cible absente/morte/inéligible/admission différente => annulation); mort attaquant vide la file. Inéligibilité transitoire entre deux échéances non observée, politique locale. Pas de modification des règles historiques, du pathfinding ni du client. Events expose événements ordonnés (Started, Impact, Cancelled), les quatre champs historiques de MobStrikeTick reflètent le premier événement seulement en mode file, ne pas compter deux fois. Pas de changement du format persistant. PendingCount et IsQuiescent tiennent compte de la file. Aucun changement de code d'Emu Zone.
## Validation
19 contrôles synthétiques préparés, y compris quatre couples calculés, égalité, chevauchement, plusieurs impacts dans un tick, identité, mort, capacité 64, carte. Pas de résultat CI à la rédaction. M024 préalablement validée 45/45 étapes. La file est une première implémentation bornée, pas de benchmark CPU/RAM, pas de gestion vitesse d'attaque dynamique, annulation sur mort/transfert non certifiée retail. Pas de dépendance à Ghidra ni à l'ordinateur du propriétaire. Prochaine priorité FID-006 : mouvement temporel, après validation M025.
