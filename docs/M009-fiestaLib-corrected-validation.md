# M009 — Validation du correctif FiestaLib
29 novembre 2026. [Run corrigé](https://github.com/jeff97223/Fiesta-Lab/actions/runs/46310012088), job 141494048468, commit Fiesta Lab 5eda551910e87282a5fe9e7142c7eedfb8723d99. Journaux GitHub Actions consultés directement. Job terminé success.
Révision amont inchangée : 06f1fe8a553d9d3d75f4e8233ad5ba1cc85c98ca.
Référence originale : [run 46309563188](https://github.com/jeff97223/Fiesta-Lab/actions/runs/46309563188), 13/19.
Correctif appliqué avec succès ; Networking, Config, Shn compilés, zéro erreur. Networking conserve un avertissement CS8981, SharedTypes.cs:5950, type tm en minuscules ASCII ; non bloquant, à traiter séparément.
## Résultats
Les 19 tests passent. Les six échecs de référence sont devenus PASS : ToBytes 255, 256, 511, 512 ; ToBytes et Connection refusent 65536. Les 13 autres tests restent PASS. Le journal indique exactement "19 passed, 0 failed".
## Décision
Correctif de framing validé dans le périmètre synthétique. Conserver sources amont immuables, appliquer le patch versionné. Pas encore de preuve d'interopérabilité client NA2016, de chiffrement, de trafic réel, ni de couverture asynchrone spécifique. Pas de mesure de performance. Ne pas intégrer les binaires historiques.
## Suite
Revue des tests complémentaires de framing et des contrats réseau, puis validation isolée Emu Zone, données SHN/Collab et intégration progressive. Ne pas confondre les 19 tests réseau et les 19 tests du noyau avec un serveur jouable.
