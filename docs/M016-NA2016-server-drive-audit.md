# M016 — Inventaire Drive NA2016 Server (contrôle de présence)
Référence : M007_INVENTAIRE_FIESTAHEROES.tsv, version NA2016/Server, 1784 fichiers et 458792518 octets décompressés. Nouveau dossier Drive https://drive.google.com/drive/folders/1xzqdezAYwxjrU29LaXXUBuUXtihYi3Gb. Listages paginés de métadonnées; aucun binaire téléchargé ou exécuté lors de ce contrôle. Dossier nommé NA2016-main, pas preuve de version 2026.

| Chemin relatif | Attendus | Visibles directs | Octets attendus/visibles quand mesurés |
|---|---:|---:|---|
| 9Data/Shine |201|197|23646928 / 11025929|
| 9Data/Shine/World |48|47|2488421 / 1115963|
| 9Data/Shine/MobRegen |88|88|1013408 / 1013408|
| 9Data/Shine/MobRegen/Instant |9|0| |
| 9Data/Shine/MobRegen/KingdomQuest |29|0| |
| 9Data/Shine/BlockInfo |301|256|167041877 / 64568952|
| 9Data/Shine/MobAttackSequence |297|0| |
| 9Data/Shine/AbState |11|0| |
| 9Data/Shine/MobRoam |28|0| |
| 9Data/Shine/Script |52|0| |
| 9Data/Shine/AreaBMP |53|18| |
| 9Data/Shine/NPCItemList |73|73| |
| 9Data/Shine/View |21|18| |
| Databases |7|0| |
| 9Data/ServerInfo |2|2|5353 / 5353|

Racine Shine : quatre fichiers non visibles après comparaison des noms, ActiveSkill.shn (1883771), ItemInfo.shn (5702864), QuestData.shn (2140480), QuestDialog.shn (2893884). World : ItemDropTable.txt (1372458) non visible. Recherche Drive par noms exacts : aucun de ces cinq fichiers renvoyé. ItemDropGroup.txt, NPC.txt, MapInfo.shn, MobInfo.shn, MobInfoServer.shn, MobWeapon.shn, ActiveSkillInfoServer.shn, ItemInfoServer.shn, AbState.shn, DefaultCharacterData.txt, Param*Server.txt, DamageByAngle.txt, DamageBySoul.txt et ExpRecalculation.txt visibles. Zone00..04, Login, Account, AccountLog, Character, GameLog, GamigoZR, WorldManager visibles, y compris plusieurs PDB. Les fichiers MapAttributes.txt, NormalMaps.txt, DungeonMaps.txt, KingdomQuestMaps.txt, GuildTournamentMaps.txt cités précédemment ne sont pas dans l'inventaire NA2016 Server : ne pas demander leur upload. Field.txt (https://drive.google.com/file/d/1ONtaVzBzkUHS5MXTl6KCs_LdKjSXk8pD/view) récupéré : 47304 octets, CRC 4c61d525, SHA256 ab274d0c5c565699e048f9b9d551969e023e38db37a64448e6360c69c953d2ab, CP949, tables FieldList, GuildTournamentMap, InstanceDungeon, TutorialMap, 174 directives #record. Source native pertinente pour la prochaine étape; à analyser avant mapping.
Les différences de nombre et de taille constituent des écarts de visibilité, pas preuve de suppression ou de corruption. Déficit net de 521 entrées sur les dossiers directs comparés ci-dessus, sans double comptage. Parcours récursif LuaScript/ScenarioBookShelf et autres sous-dossiers arrêté par la limite de requêtes : aucun total exhaustif ni contrôle CRC global. Ne pas relancer un upload global sans contrôle de synchronisation/visibilité. Les fichiers originaux restent sur Drive.

Workflow 46348534893 : échec de la nouvelle suite avant ses assertions, 617 régressions réussies. Correction de la fixture déjà présente au commit 345320ed17578f61521e4d200db656497d824dc8, voir docs/M016-npc-portal-first-run.md. Relancer le workflow sur main; aucun nouveau test validé.
