# M013 — Validation du raccourci de ciblage
29 novembre 2026 Martinique (30 novembre UTC), run [46339744117](https://github.com/jeff97223/Fiesta-Lab/actions/runs/46339744117), job 141588326604, commit 7479426613e9218dcf7a24ac84199006980e2010. Logs lus directement : 429 régressions + 14 nouveaux contrôles, 443/443, total cumulatif 859 (443+369+19+28). 2000 comparaisons déterministes de sélecteur, aucune divergence; checksums dégâts et travail exact vérifiés.
| Scénario | p50 ms | p95 ms | CPU total ms | octets alloués/cycle | RSS fin octets | checksum |
|---|---:|---:|---:|---:|---:|---:|
| 8 actives sans veille |9.499|11.686|361.996|12528761|73781248|132720|
| 8 actives veille |0.529|0.636|16.150|1994995|74346496|132720|
| 8 actives veille + fast |0.461|0.570|14.115|1499682|78020608|132720|
| 70 actives veille |4.905|8.672|218.163|17540926|75259904|1227028|
| 70 actives veille + fast |4.357|7.622|194.926|13352906|75509760|1227028|
Médiane -12.85% et -11.17%, allocations -24.83% et -23.88%. Gain cumulé 20.60x dans le scénario mixte de ce run, non extrapolable. Ubuntu 26.04.1, .NET 10.0.15, 2 CPU logiques, GC workstation; 5 warmups + 30 échantillons. Variance JIT/GC, ordre des scénarios, RSS non isolé. Pas de réseau, données originales ou persistance. Décision : activer les deux options dans CatalogCombatMap au prochain jalon tout en conservant le comportement de référence accessible.
