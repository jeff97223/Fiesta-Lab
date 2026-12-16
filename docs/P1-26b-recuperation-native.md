# P1-26b — Récupération passive HP/SP : constat sur Zone.exe NA2016

**Décision : ne pas ajouter de boucle de régénération ordinaire dans MapActorRuntime.**
Le code natif examiné ne donne pas de régénération périodique universelle au
personnage à l'arrêt, en stance normale ou en stance combat. Les routines
d'effet périodique, de mini-maison, de monture, de soulstone et de régénération
des monstres sont des producteurs distincts, pas une règle d'inactivité.

## Chaîne native vérifiée

- **Construction du joueur** : Zone.c:271703–271711 initialise `sp_RecoverPoint`,
  les deux callbacks de pierres et le callback de monture à
  `ShineObject::so_Gamble_ChangeCoin`. Malgré son nom dans cet export, la
  fonction de la classe de base est vide (Zone.c:18229–18233), sans écriture
  HP/SP. La routine du joueur appelle séparément ces quatre callbacks
  (Zone.c:293200–293203).
- **Stances ordinaires** : `sp_NC_ACT_CHANGEMODE_REQ`, Zone.c:69510–69619, admet
  les modes 1/2, actualise la stance et projette 0x2009. Elle n'installe
  aucun callback de récupération. Ne pas traiter une stance comme un état
  de repos ou déduire une récupération du simple nom d'une statistique.
- **Autres écritures du callback** : Zone.c:165741 sélectionne le recalcul
  ponctuel après équipement (292047–292112 : plafonne les valeurs courantes,
  puis réinstalle le callback vide). La mort et les sorties de mini-maison
  réinstallent le callback vide (40789, 69831, 278518).
- **Mini-maison** : le chemin de pose sélectionne `sp_RecoverPoint_House`
  (69710). La pose réussie passe en mode 4 et initialise deux horloges
  au tick courant (69720–69754). Le profil de peau fournit `HPTick`,
  `SPTick` convertis par `ms × 10 / 1000`, `HPRecovery` et
  `SPRecovery` (248262–248277). Le fallback natif sans peau valide
  initialise des intervalles de 60 000 ticks et des contributions de
  peau nulles ; ce n'est pas un profil de régénération ordinaire.
- **Routine mini-maison** : Zone.c:292160–292188 exige le mode 4, utilise
  des échéances HP/SP distinctes testées avec `dernier + intervalle < tick`
  (strict), puis actualise séparément chaque horloge au tick courant.
  La formule de récupération utilise les paramètres du personnage et de
  la peau : HP = `floor(param[0x19a0] × floor(HPRecovery × HPMax / 1000) / 1000)`;
  SP = `floor(param[0x1740] × SPTick / 1000) + floor(SPRecovery × SPMax / 1000)`
  en régime normal non négatif. Les noms et producteurs des deux paramètres
  internes n'ont pas été établis ici. Les accesseurs de récupération bornent
  ensuite la valeur au maximum (35527–35559).
- **Projection** : après changement HP **ou** SP, House passe par
  `so_AllOfRange` / `so_ply_Send2WhoTargetMe` (292190–292205), dont
  le callback est un appel virtuel (290394–290424). Ce chemin ne suffit
  pas à prouver une émission de 0x240E/0x240F réservée au propriétaire.
  Ne pas inventer de projection de mini-maison avant d'établir la cible
  virtuelle, le format et les destinataires.

Dans Fiesta Lab, les tables MiniHouse sont référencées dans l'intégrité
mais aucun état de mini-maison mode 4 faisant autorité n'a été retrouvé
dans le chemin gameplay de cette révision. La pose 0x2027 est différée.
Il ne faut donc ni ouvrir la pose ni démarrer la récupération par effet
collatéral de P1-26b. Les producteurs de récupération déjà implémentés
restent indépendants.
