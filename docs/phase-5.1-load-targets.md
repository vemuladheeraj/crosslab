# Load targets (written before the test run)

Fixed on 2026-12-21 before any load was generated. Results are in [phase-5.1-report.md](phase-5.1-report.md).

**Assumptions.** One Windows 11 machine runs everything: Docker Desktop with 18 CPUs and about 11.7 GB of
memory, shared with another CrossLab installation. All traffic goes through Caddy (TLS), nginx, the API and
the node's pinned TLS gateway. A browser reserves 2 GB, so memory is the limit. The intended beta user is a
team of up to about 20 people with one to three nodes.

| # | What | Load | Target |
|---|---|---|---|
| 1 | Session start, normal load | 3 Chrome sessions at a time, 9 in total | median under 15 s, slowest under 30 s, none failed |
| 2 | More requests than capacity | 16 Chrome sessions requested at once, each works for about 5 s | all complete, none fails or times out in the queue (limit 120 s) |
| 3 | No oversubscription | sampled during 2 | reserved CPU and memory never above what the node has; no more running sessions than the limits allow |
| 4 | Fairness | one person queues 8, another then queues 3 | the second person's first session starts before the first person's fifth |
| 5 | API latency under load | 30 clients, 100 requests a second, during running sessions | 95% under 250 ms, no errors |
| 6 | Evidence transfer | 4 parallel uploads and downloads of 60 MB, encrypted | at least 20 MB/s in each direction; API memory grows by less than 150 MB; hashes match |
| 7 | Android start | one emulator, no snapshot | ready in under 120 s |
| 8 | Recovery | loss of node, API, database, agent, client | no session stuck, nothing left behind, service back within 60 s after the cause is gone (a lost node is noticed after 60 s) |

Not measured here: more than one physical host, more than one real emulator at a time (memory), and
sustained load over days.
