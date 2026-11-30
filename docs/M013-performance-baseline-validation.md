# M013 — Première mesure, validée
29 novembre 2026 Martinique (30 novembre UTC). Run [46338583154](https://github.com/jeff97223/Fiesta-Lab/actions/runs/46338583154), job 141584593570, commit cfab94ff284d589168c681b5f8ada083224bd18c. 410 contrôles moteur, 826 cumulatifs avec amonts. Ubuntu 26.04.1 LTS, .NET 10.0.15, 2 CPU logiques, GC workstation, 5 warmups + 30 échantillons. Logs lus directement.
| Scénario | Médiane ms | p95 ms | max ms | CPU total ms | Allocation octets/cycle | RSS fin octets |
|---|---:|---:|---:|---:|---:|---:|
| sparse full |17.698|20.532|21.611|538.996|38556010|64970752|
| sparse indexed |2.272|2.875|3.183|71.265|620602|69988352|
| dense full |17.803|30.862|43.839|605.559|38556250|67043328|
| dense indexed |12.141|22.797|23.474|433.692|12788864|67469312|
| 1 map,100 mobs,20 players |0.508|0.680|16.204|31.534|251916|68190208|
| 8 maps,800 mobs,160 players |2.838|3.071|3.103|84.647|2022133|68706304|
| 70 maps,7000 mobs,0 players |8.383|20.695|30.627|540.150|11955914|76550144|
| 70 maps,7000 mobs,160 players |5.073|8.307|8.813|178.212|12673577|73494528|
| 70 maps,7000 mobs,1400 players |12.746|35.196|35.442|606.273|17631881|74752000|
| 1 map,1000 mobs,200 players |1.028|1.487|1.556|32.191|2853321|74199040|
Parité 500 requêtes par densité, 100000 candidats full contre 32 (dispersé) / 32477 (dense), 7 / 500 cibles, checksums 24120 / 1517010 identiques. Ratio médian 7.79x / 1.47x; allocation -98.39% / -66.83%. Charge 70 cartes sans joueur alloue 11.96 Mo/cycle inutilement en état stable; 70 actives 17.63 Mo/cycle. RSS processus, pas RAM par carte, pas pic; allocation n'est pas mémoire résidente. La médiane vide supérieure au scénario mixte n'établit pas une causalité: GC/JIT/runner, petit échantillon; comparer sur même run après optimisation. À 10 Hz le budget est 100 ms, p95 de la simulation seule 35.196 ms, pas une garantie production. Aucun réseau, données réelles, persistance, géométrie, compétences. Pas de nouvel oracle fonctionnel compté. Priorité: mise en veille prudente des cartes vides, puis réduction des allocations et mesures répétées.
