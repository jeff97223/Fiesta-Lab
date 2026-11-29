# M011 — Première campagne sur données originales autorisées
Inventaire M007_INVENTAIRE_FIESTAHEROES.tsv : les trois tables sont recensées dans les versions TW2008, CN2012 et NA2016. Cible provisoire NA2016 uniquement, ne pas mélanger les versions. Les fichiers ne sont pas présents dans les ZIP locaux consultés; srvhook-2016 contient seulement sept SHN de configuration Hook. L'inventaire n'est pas une vérification des octets actuels. L'archive NA2016 précédemment signalée par Drive n'est pas à contourner. Demander les données seules, provenant d'une copie saine et dont l'utilisation est autorisée, sans exécutables ni scripts.
Chemins recensés sous Server/9Data/Shine :
- MobInfo.shn : 317472 octets, CRC32 cbc8d048
- MobInfoServer.shn : 489178 octets, CRC32 08096468
- MobWeapon.shn : 896794 octets, CRC32 f1899acc
Total attendu 1703444 octets (taille non compressée, référence inventaire uniquement).
Puis si disponibles : MapInfo.shn, World/Field.txt, MobRegen/Rou.txt (exemple de fichier recensé), DefaultCharacterData.txt. Ces derniers sont secondaires pour le premier test de catalogue. Conserver les données séparément du dépôt GitHub, contrôler provenance, intégrité, schéma et limites du parseur avant usage. Aucun téléchargement de nouvelles données, aucun ancien binaire exécuté dans cette étape.
