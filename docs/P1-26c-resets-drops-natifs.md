# P1-26c — Resets unitaires et taux de drop de terrain

Référence : fichiers Shine FiestaHeroes/NA2016 épinglés à `e796e73a3821905f8a3a76889c1c1cc134631441` et export local correspondant de Zone.c. Les tables originales ne sont pas redistribuées ici.

## Retrait unitaire de stat ou de perfectionnement

- Dans `World/ItemUseFunction.txt`, `StatClearStat` et `StatClearEmpow` lient les deux **resets complets**. Le fichier ne contient ni ligne pour `FreeStatusReloadOne` et `SkillReloadbundleOne`, ni fonction homologue de retrait unitaire.
- `ItemDataBox::idb_MakeSpecialID` (Zone.c:478376–478400) résout les deux vrais tokens d'index via la table d'objets, **pas** des ID numériques littéraux. Le handler de diminution de stat utilise directement `sii_FreeStatRedistPoint` (316255–316289) et celui de perfectionnement `sii_SkillEmpowRedistPoint` (63003–63016).
- Conserver cette résolution native par token pour le retrait unitaire. Utiliser une fonction de reset complet ferait perdre la distinction « un point » / « tout réinitialiser ».

## Taux de drop de terrain

- Le schéma déchiffré de `MapInfo.shn` contient 138 lignes et 10 colonnes : aucun taux de drop. `World/Field.txt` n'expose pas non plus de multiplicateur de drop : le champ binaire `ItemDropByKilled` n'est pas ce taux. `ItemGroup.MapArea` identifie un groupe de spawn aux fins de sélection, pas un multiplicateur de carte.
- Zone.c:80468–80469 initialise séparément `fm_FieldBonus` à 1000, juste après avoir affecté le pointeur `fm_MapInfo`. Une copie de carte recopie ce champ de l'instance parente (82638–82661). `ac_FieldBonus` (24194–24232) affiche les valeurs ; il ne les charge pas. Aucune source Shine pour une valeur non neutre n'a été établie.
- Le drop natif ordinaire prend le bonus de la carte **du monstre tué**, ou 1000 sans carte ; une valeur de carte négative est ramenée à zéro avant les bonus additionnels (117380–117395). Le seuil combine ensuite bonus de carte, d'état et de compte dans un tirage sur un million (117032–117043).
- Conserver 1000 pour les terrains ordinaires en l'absence de source vérifiée ; ne pas créer une colonne ni détourner `ItemDropByKilled`. Un test déterministe protège le seuil et la borne basse du facteur de terrain. Un éventuel producteur événementiel de bonus propres à une instance reste hors de ce résultat.
