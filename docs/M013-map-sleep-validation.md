# M013 — Validation de la veille
29 novembre 2026 Martinique (30 novembre UTC), run [46339146883](https://github.com/jeff97223/Fiesta-Lab/actions/runs/46339146883), job 141586407553, commit 68b01694ecc6c558fe2deb63df688eb1df5fa4a5. Logs lus directement : 410 régressions + 19 nouveaux contrôles, 429/429, total cumulatif 845 (429+369+19+28). Ubuntu 26.04.1, .NET 10.0.15, 2 CPU logiques, GC workstation, 5 warmups + 30 mesures. 
| Scénario | p50 ms | p95 ms | max ms | CPU total ms | octets alloués/cycle | RSS fin octets | checksum |
|---|---:|---:|---:|---:|---:|---:|---:|
| 70 vides sans veille |9.967|22.244|28.411|513.729|11951776|141590528|0|
| 70 vides veille |0.010|0.012|0.022|0.336|3370|143122432|0|
| 8 actives sur 70 sans veille |6.234|7.271|7.333|203.634|12673815|145403904|132720|
| 8 actives sur 70 veille |1.122|1.209|1.221|33.332|1994428|142753792|132720|
| 70 actives sans veille |10.766|19.305|26.161|528.952|17726514|146808832|1227028|
| 70 actives veille |6.908|10.623|10.992|366.513|17535986|143319040|1227028|
Médiane vide -99.90%, mixte -82.00% (5.56x); allocations -99.97% et -84.26%. Contrôle exact des acteurs/index traités, checksum des dégâts identique; test de 50 ticks compare les résultats de combat entre réveils et sommeils. Cas 70 actives: aucun acteur sauté, donc ne pas attribuer l'écart de temps à la veille; ordre/JIT/GC/runner. RSS fin de processus non isolé par scénario, ne prouve pas de gain de RAM et varie fortement entre runs. Les cartes demeurent chargées. Autres mesures : sparse full/index p50 31.552/1.986 ms, alloc 38556438/620602, parité 32/100000 candidats; dense 16.584/10.239 ms, alloc 38556010/12788863, parité 32477/100000. 1 carte 100 mobs p50 0.307, 8 cartes 800 mobs 2.560, 1 carte 1000 mobs 0.924. Avertissement Node non bloquant. Pas de réseau, données réelles, pathfinding ou persistance. Veille optionnelle et pas encore activée dans CatalogCombatMap. 
