# ADR 0001: Start as a modular monolith

- **Status:** Accepted
- **Date:** 2026-12-13

## Context

CrossLab needs a control plane that manages nodes, sessions, runtimes and test evidence. The team is small and development is AI-assisted on a single Windows machine. Requirements will change quickly while we learn how Selenium Grid, Playwright and the Android Emulator behave under orchestration.

## Decision

Build the control plane as one ASP.NET Core application split into `Domain`, `Application`, `Infrastructure`, `Contracts` and `Api` projects with a strict dependency direction. Run node-side work in a separate `NodeAgent` process, because it must run on many machines.

## Consequences

- One process and one database to run, debug and deploy with Docker Compose.
- Clear seams (`Contracts`, repository abstractions) let us extract services later if load or team size demands it.
- Cross-module calls are in-process, so we must keep module boundaries honest through code review and project references rather than network boundaries.
