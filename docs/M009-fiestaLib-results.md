# M009 — Résultat de référence et correctif proposé
29 novembre 2026. [Run de référence](https://github.com/jeff97223/Fiesta-Lab/actions/runs/46309563188), job 141492656089, commit Fiesta Lab e84be799b4806fbf4ec8bab4f865fb06ad59b10b.
Révision amont 06f1fe8a553d9d3d75f4e8233ad5ba1cc85c98ca, licence Apache-2.0.
Les trois bibliothèques compilent : Networking (1 avertissement, 0 erreur), Config et Shn (0 avertissement, 0 erreur). 13/19 tests réussis.
## Échecs exacts
- ToBytes -> reader (255): EndOfStreamException
- ToBytes -> reader (256): InvalidDataException, frame too short: 1
- ToBytes -> reader (511): EndOfStreamException
- ToBytes -> reader (512): payload mismatch
- ToBytes rejects oversized 65536: oversized frame accepted
- Connection rejects oversized 65536: oversized frame accepted
Les tailles 257 et 65535 passent avec ToBytes par symétrie des octets, ce qui ne réfute pas l'inversion.
## Correctif
Script versionné tools/patch_fiestalib_framing.py : vérifie révision et deux blobs d'origine, puis aligne ToBytes sur le contrat de FiestaConnection (255 inclus en préfixe court, longueur étendue little-endian) et refuse les payloads > 65533 avant allocation, écriture ou modification de l'état du chiffrement. La longueur inclut les deux octets d'opcode. Les chemins sync/async de Connection utilisent la même méthode BuildWireBytes. Aucun changement du code amont, ni du noyau Fiesta Lab.
Le workflow manuel fiestalib-corrected.yml repart du même commit amont puis applique le correctif et relance les mêmes 19 tests. Aucun résultat de ce workflow à ce stade. Vérifier le quota gratuit avant lancement. La comparaison ne valide que le contrat interne, sans client réel, sans réseau, sans chiffrement ni test async spécifique. Le choix de la convention de framing doit être confirmé par des données autorisées du client cible. Une suite complémentaire et une revue des avertissements seront nécessaires avant intégration.
