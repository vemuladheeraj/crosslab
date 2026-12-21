# MCP server

CrossLab serves the [Model Context Protocol](https://modelcontextprotocol.io) at `/mcp` on the API
(Streamable HTTP, stateless). AI agents and assistants can use it to find browsers and devices, start
sessions, follow them, read their evidence and stop them.

It is built on the official C# SDK (`ModelContextProtocol.AspNetCore`, Apache-2.0), pinned to 2.4.1, the
newest release on .NET 10 packages.

## Connect

Create an API key with only the scopes the agent needs (see below), then configure the client:

```json
{
  "mcpServers": {
    "crosslab": {
      "type": "http",
      "url": "https://crosslab.example.com/mcp",
      "headers": { "Authorization": "Bearer clk_..." }
    }
  }
}
```

For Claude Code: `claude mcp add --transport http crosslab https://crosslab.example.com/mcp --header "Authorization: Bearer clk_..."`.

## Tools

| Tool | Needs | What it does |
|---|---|---|
| `list_environments` | `sessions:view` | Browsers and Android engines, and whether a node can run each |
| `list_nodes` | `nodes:view` | Nodes with health, resources, capabilities and sessions |
| `list_android_devices` | `nodes:view` | AVDs and whether each is free, in use or reserved |
| `list_sessions` | `sessions:view` | Recent sessions, filtered by state or engine |
| `start_browser_session` | `sessions:create` | Starts a browser; returns the WebDriver or Playwright address once |
| `start_android_session` | `sessions:create` | Boots an AVD with Appium; returns the Appium address once |
| `get_session` | `sessions:view` | State, timings, failure reason and recent events |
| `wait_for_session` | `sessions:view` | Waits up to 120 s for Ready, Running or an end |
| `stop_session` | `sessions:control` | Stops a session; evidence is then collected |
| `list_artifacts` | `sessions:view` | Evidence with REST download paths |
| `read_artifact_text` | `sessions:view` | The first 256 KB of a text artifact (console, container, network, Logcat, UI tree, metadata) |
| `list_test_runs`, `get_test_run` | `runs:view` | Test runs and their sessions |

## Security

- **Same rules as the REST API.** Tools call the same services, so roles, key scopes, project limits and
  tenant isolation apply unchanged. Another organization's session is reported as not found.
- **No host access.** There is no shell, file-system, ADB, emulator-console or arbitrary-URL tool.
  Agents reach a device only through the session's WebDriver, Playwright or Appium address, which the
  gateway confines to that session.
- **Credentials.** Requests need an API key (or the dashboard cookie together with the CSRF header).
  Session addresses are returned once, to the agent that created the session.
- **Limits.** Each call ends after 150 seconds; waits are capped at 120 seconds; list sizes at 100; text
  reads at 256 KB. The API's per-caller rate limit applies.
- **Audit.** Every successful call is recorded in the organization's audit log as `mcp.tool` with the
  tool's name and the key, and logged with the actor and organization. Refusals are logged as warnings.
- **Stateless.** Nothing is kept between calls, so a call cannot run with another request's identity.

Give agents their own key with the smallest set of scopes, set an expiry, and revoke it when done. A
read-only agent needs only `sessions:view runs:view nodes:view`.
