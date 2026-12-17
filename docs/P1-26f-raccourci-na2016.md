# P1-26f — Raccourci NA2016 de 11 octets sur World

## Reproduction et source native

Sur 26e, le run réel `36254a69-7c93-4f8d-b340-4041f19f99fc` a reçu `0x7037` (11 octets) sur World 9110 après l'entrée en Zone, puis `NoHandler` et `GameplayEnded / UnsupportedWorldPacket`. La trace `Framing` désigne la lecture du paquet, pas une preuve que la boucle initiale de chargement en était encore propriétaire. Les deux transports utilisaient le même parseur, qui n'admettait que la forme compacte de huit octets pour une ligne.

- `Fiesta.c:383640–383652, 383708` (`FUN_00614eb0`) : le compteur est un octet, les lignes commencent juste après et avancent de 7 octets. L'envoi utilise `4 + 7*n`, d'où 11 octets pour une ligne.
- `WorldManager.c:15778–15809` : le serveur lit le compteur et copie les `7*n` octets dès l'octet suivant ; il n'interprète pas les trois octets terminaux. L'implémentation accepte les longueurs exactes `1+7*n` et `4+7*n`, puis ne stocke que les lignes.
- Requêtes améliorées : `7037` raccourcis, `7039` touches, `703B` options. `7038/703A/703C` sont des réponses serveur de deux octets après CharDB (`WorldManager.c:7937–8055`), pas des demandes client. Aucun succès CharDB n'est fabriqué pour des écritures en mémoire.
- `7006/700E` sont des lectures vides (vidéo/touches), `7010` une écriture ancienne de raccourcis (1024 octets). Pas d'acceptation générale par préfixe : commandes mal formées, inconnues ou sur le mauvais canal ne deviennent pas des requêtes UI valides.

## Contrôles et limites

Le test TCP attend l'entrée effective en Zone, envoie sur World `0x7037` avec une ligne de compétence en 11 octets, reçoit la réponse au heartbeat World et vérifie ensuite le lancement du même sort sur Zone, son impact vu par deux clients de test et le débit unique de SP. Le chargement initial et les écritures tardives au lobby testent aussi cette longueur. Les tests de format couvrent la taille incohérente, l'absence de lignes, la forme compacte et l'exclusion des trois octets de la projection. Le stockage est limité au personnage actif dans sa session World ; les écritures tardives sans personnage actif sont consommées sans réaffectation.

Le bouton de barre, la persistance réelle des options, et les deux clients Fiesta.bin ne sont pas validés par les sockets de test. Sur le ZIP 26f : entrer à Roumen, glisser une compétence déjà apprise, puis lancer cette compétence via le raccourci. Si le test échoue, relever le premier événement dans `run-summary.md` et `unsupported.csv` après Ctrl+C.
