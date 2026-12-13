# ADR 0002: Nodes reconcile sessions by polling

- **Status:** Accepted
- **Date:** 2026-12-13

## Context

The control plane must get browsers started and stopped on nodes. It must survive restarts on either side, tolerate repeated requests, and never leave containers behind.

## Decision

The agent keeps using outbound HTTP, as for heartbeats. Every two seconds it posts reports to `sessions/sync` and receives the desired state of every session assigned to it. It creates what is missing and removes anything not listed. There is no command queue.

## Consequences

- Lost messages repair themselves on the next sync; stop requests are naturally idempotent.
- State lives in PostgreSQL and in Docker labels, so neither process needs to remember anything.
- Reaction time is a couple of seconds. Each sync is a small query per node, fine for a handful of nodes.
- No Redis or message broker.
