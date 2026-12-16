# P1-26d · Raccordements et limites de cpl_RecalcParam (NA2016)

## Ce que le moteur exécute

- **Maîtrises d'armes.** `Zone.c:54435–54524,55047–55102` sélectionne l'objet du slot 12, sinon du slot 10. Les colonnes plates et en taux se résolvent par `WeaponType` et le bit bas de `TwoHand`. Bâton et baguette alimentent la voie magique, les autres la voie physique. L'occupation du slot 12 ne permet pas de se rabattre sur le slot 10 même si la maîtrise vaut zéro pour l'objet de droite. Les champs sont indépendants : dernière affectation non nulle par champ dans le bitset de possession 0–999. Le producteur ne modifie ni TH, ni critique, ni vitesse au titre de cette maîtrise.
- **Puissance WC/MA.** `Zone.c:55165–55169` affecte `1000 + WCRateUp`/`MARateUp` aux bornes de la voie correspondante. Ces taux généraux ne sont pas les taux de maîtrise d'une arme. Les champs sont lus dans les SHN, transmis aux couches du calculateur (coup normal et impacts de compétence) et aux valeurs WC/MA du différentiel `0x1035`. Les coefficients de maîtrise ne sont pas appliqués au prix de l'objet, au TH ou aux dégâts d'autres acteurs. L'échange de cellules (équipement, déséquipement, retrait de l'objet porté) compare les projections des deux inventaires autoritaires.
- **Soin et durée.** Le serveur charge `ActiveSkillGroup.shn` (**2 151** liaisons, blob `b6ecbbe8c40ae0627e8da7b0095beeff9ab7f0b0`), jointure par `InxName` (`Zone.c:312873–312895`). Groupe 98 : ajoute `tronc(soin × HealUPRate / 1000)` au soin direct avant plafonnement des HP et résultat réseau (`309194–309253`). Groupe 99 : ajoute le pourcentage `KeepTimeBuffUPRate` à la durée du buff plus son renforcement de durée, avec arrondi en secondes avant multiplication à partir d'une heure (`39143–39214`). Le bonus ne s'applique pas au soin périodique ni aux autres groupes. Une installation sans cette table n'infère pas d'appartenance par nom.
- **Récupération périodique de type 29.** Le soin de type SE_HEALING sans montant initial n'est recevable que s'il applique un unique état de récupération positive pris en charge sur une cible alliée vivante et hors zone. Aucun soin direct fabriqué. Le jet natif d'enchantement vaut 0 à 999 et est comparé au seuil brut : une valeur SHN supérieure à 1000 réussit toujours (`312739–312772` puis `39135–39142`). Les états non pris en charge ou rattachés à des états de groupe ne sont pas activés par cette règle.
- Les passifs conditionnels `PSkillSetAbstate`, de seuil HP et de déplacement restent séparés. Pas de MaxHP ou AC/MR inconditionnels inventés.

## Champs lus mais non exécutés

| Champ | Donnée originale / blocage de fidélité |
| --- | --- |
| CastingTime | 469 lignes à 1000 et 34 à zéro. Le chemin natif de préparation des sorts lit le CastTime de la compétence et les états, pas cette valeur de passif (`Zone.c:305282–305336` et appels `307962,308313,308749,308902`). Pas de conversion de ces zéros en incantations instantanées. |
| MACriRate | 503 lignes à zéro. Le champ natif est `MagCriDamRate`, non une chance de critique. |
| CriDmgUpRate | Quatre valeurs positives (100/150/200/250). Le bonus concerne un coup déjà critique. Le chemin FiestaLab ne résout pas encore les vrais critiques de manière complète : taux/jet, résistances et projection du coup. Pas de bonus sur les coups ordinaires. |
| DMG_MinusRate | Trois valeurs positives, 200/300/300. `so_ply_DecreaseDmgPassiveSkill` (`287534–287610`) exige une attaque de monstre à portée de `SingleData.DMG_MinusArea` (300) et un écart de direction natif strictement supérieur à 45. La direction de spawn ne suffit pas : la cible, la trajectoire et la rotation natives doivent alimenter un cap autoritaire au moment de l'impact. Pas de mitigation permanente ni de cap approché. |
| SPRecover | 40 lignes à 1000 ; l'affectation est prouvée, pas un consommateur de récupération SP universelle. Les noms `SenSPRecover_*` renvoient à la récupération LP du Sentinel et ne sont pas un substitut à la récupération SP classique. |
| MaxLP | Cinq valeurs positives (40/80/120/160/200). Consommateur Sentinel dédié (`284039–284068`), sans ressource LP équivalente dans FiestaLab. Pas de réemploi du SP. |

Une archive Windows validée automatiquement ne constitue pas un essai du client NA2016. La phase P1 reste active et P2 n'est pas ouverte.

Les maîtrises sont vérifiées sur des armes simples. Le moteur conserve l'agrégat d'équipement P1 pour les bracelets et grades, alors que le natif place les bonus de bracelet dans `Upgrade.Plus` (`Zone.c:165939–165965`), séparément de `Item.Plus` (`165821–165828`). La composition exacte maîtrise + bracelet/grade n'est donc pas revendiquée.
