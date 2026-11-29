# M011 — Aggro générée par les soins
29 novembre 2026. Observation du propriétaire du projet : les Guardians pouvaient récupérer l'aggro en soignant, notamment avec des soins de zone.
## Éléments concordants
- https://fiestaonlineeu.fandom.com/wiki/Cleric : guide communautaire historique décrivant les monstres qui se tournent vers le soigneur.
- https://usfiesta.fandom.com/wiki/Cleric : guide communautaire décrivant l'utilisation du soin sur soi pour attirer les monstres pendant une quête.
- https://usfiesta.fandom.com/wiki/Cleric_(Skills) : Recover/Awaken soignent plusieurs membres du groupe, Invigorate applique des soins périodiques.
- https://fiesta.gamigo.com/us/cleric/ : rôle de soin et spécialisation Guardian confirmés par l'éditeur.
Ces témoignages corroborent l'existence de menace liée au soin, pas la formule ni une règle de distribution précise pour NA2016. La recherche de mentions heal/recover/restore dans docs/AGGRO.md d'Emu Zone (révision 283e8ec41aff0c90c57f55c6d017fb4da58adf35) ne donne pas de formule de menace des soins. Ne pas appliquer automatiquement le coefficient des dégâts.
## Questions ouvertes
Soins effectifs vs théoriques (overheal), soin sur soi, soins de zone et cumuls par monstre, soins périodiques, membres non groupés, liste de monstres concernée et rayon, coefficients par compétence, interaction avec taunt et actualisation de CutNonAT. Vérifier les tables ActiveSkill/ActiveSkillServer et effets de statut, puis comparer aux sources et traces autorisées. Prévoir une menace de soin distincte de la contribution aux dégâts/XP/butin. Préférer un routage par relations de combat déjà connues à un scan de tous les monstres, sous réserve de fidélité. Aucune implémentation ni valeur arbitraire ajoutée; aucun nouveau test exécuté.
