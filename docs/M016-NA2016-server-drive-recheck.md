# M016 — Second contrôle Drive après renvoi du serveur NA2016
29 novembre 2026 (Martinique), dossier Server https://drive.google.com/drive/folders/1xzqdezAYwxjrU29LaXXUBuUXtihYi3Gb. Référence exacte M007_INVENTAIRE_FIESTAHEROES.tsv relue : 1784 fichiers Server, 458792518 octets. Conserver le rapport antérieur M016-NA2016-server-drive-audit.md sans modification.

## Dossiers du premier contrôle
| Dossier (Shine et ServerInfo sous 9Data) | Avant | Maintenant / attendu | Octets actuels |
|---|---:|---:|---:|
| Shine | 197 | 201/201 | 23646928 |
| Shine/World | 47 | 48/48 | 2488421 |
| Shine/MobRegen | 88 | 88/88 | 1013408 |
| Shine/MobRegen/Instant | 0 | 9/9 | 115374 |
| Shine/MobRegen/KingdomQuest | 0 | 29/29 | 211405 |
| Shine/BlockInfo | 256 | 301/301 | 167041877 |
| Shine/MobAttackSequence | 0 | 297/297 | 194072 |
| Databases | 0 | 7/7 | 33579008 |
| Shine/AbState | 0 | 11/11 | 24036 |
| Shine/MobRoam | 0 | 28/28 | 16732 |
| Shine/Script | 0 | 52/52 | 757020 |
| Shine/AreaBMP | 18 | 53/53 | 35184128 |
| Shine/View | 18 | 21/21 | 17323138 |
| Shine/NPCItemList | 73 | 73/73 | 680437 |
| ServerInfo | 2 | 2/2 | 5353 |

Déficit net antérieur 521 désormais résorbé sur ce périmètre; tous ces nombres et sommes de tailles concordent avec l'inventaire. Les cinq fichiers auparavant invisibles sont présents par nom et taille : ActiveSkill.shn 1883771, ItemInfo.shn 5702864, QuestData.shn 2140480, QuestDialog.shn 2893884, World/ItemDropTable.txt 1372458 octets. Pas de nouvelle copie des originaux dans GitHub.

## Dossiers supplémentaires contrôlés
| Dossier sous 9Data | Fichiers directs présents / attendus | Octets présents |
|---|---:|---:|
| Shine/LuaScript | 1/1 | 1425 |
| Shine/LuaScript/AIScript | 23/23 | 490979 |
| Shine/LuaScript/PetSystem | 8/8 | 95782 |
| Shine/LuaScript/Tutorial | 2/2 | 20481 |
| Shine/MobSetting/Action | 57/57 | 106032 |
| Shine/MobBehaviorDescript/KQ | 7/7 | 67274 |
| Shine/ScenarioBookShelf/Guild | 2/2 | 24727 |
| Shine/ScenarioBookShelf/Quest | 9/9 | 75319 |
| Shine/ScenarioBookShelf/KQ | 18/18 | 139991 |
| Shine/ScenarioBookShelf/ID | 2/2 | 24709 |
| Shine/ScenarioBookShelf/Map | 5/5 | 5541 |
| Shine/ScenarioBookShelf/Promote | 2/2 | 20134 |
| Shine/ScenarioBookShelf/Wedding | 1/1 | 4855 |

Sous-total vérifié par nombre et taille agrégée : 1357 fichiers, 283358586 octets sur 28 dossiers directs distincts. Les 24 sous-dossiers d'instances LuaScript/ID et les 18 sous-dossiers de LuaScript/KQ sont visibles; l'erreur 404 initiale sur KQ a disparu après relecture du parent. Descendants profonds non tous parcourus; pas de conclusion 1784/1784 ni vérification CRC individuelle. Aucun exécutable ni BAK téléchargé ou exécuté. Pas de besoin immédiat de nouvel upload. Priorité : exploiter Field.txt puis données réelles avec importeurs validés. Les 23 scripts AIScript et 297 séquences d'attaque sont particulièrement utiles pour comparer les mécaniques de combat.
