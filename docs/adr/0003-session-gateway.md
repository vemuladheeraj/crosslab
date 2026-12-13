# ADR 0003: Two-hop gateway to browser containers

- **Status:** Accepted
- **Date:** 2026-12-13

## Context

Test clients and the dashboard need WebDriver and VNC access. Exposing Selenium or VNC ports would give anyone who finds them full control, and the control plane must not depend on how a node runs browsers.

## Decision

Clients talk only to the control plane. It authenticates them (session token for WebDriver, short-lived signed ticket for the viewer) and forwards to the node's gateway with a per-session runtime secret. The node forwards to the container, whose Selenium and VNC passwords are derived from that secret. Forwarding uses YARP's `IHttpForwarder`.

`driver.Quit()` is turned into a CrossLab stop, so evidence is captured while the browser is still alive.

## Consequences

- The control plane, unlike ADR 0002, needs network access to the node gateway.
- The runtime secret is stored in the database while a session is live and cleared when it ends.
- Both hops are plain HTTP today; remote nodes need TLS first.
