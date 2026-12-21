# MCP server

CrossLab serves the [Model Context Protocol](https://modelcontextprotocol.io) at `/mcp` on the API
(Streamable HTTP, stateless). AI agents and assistants can use it to find browsers and devices, start
sessions, follow them, read their evidence and stop them.

It is built on the official C# SDK (`ModelContextProtocol.AspNetCore`, Apache-2.0), pinned to 2.4.1, the
newest release on .NET 10 packages.

## Connect

1. Create a key for the agent with only the scopes that it needs, and an end date:

   ```powershell
   crosslab keys create agent --scope sessions:view --scope sessions:create --scope sessions:control --scope runs:view --scope nodes:view --days 30
   ```

2. Tell your client the address `https://<server>/mcp` and the header `Authorization: Bearer <key>`.

Claude Code:

```powershell
claude mcp add --transport http crosslab https://lab.example.com/mcp --header "Authorization: Bearer $env:CROSSLAB_API_KEY"
```

VS Code, in `.vscode/mcp.json`. It asks for the key once and keeps it out of the file:

```json
{
  "inputs": [{ "type": "promptString", "id": "crosslab-key", "description": "CrossLab API key", "password": true }],
  "servers": {
    "crosslab": {
      "type": "http",
      "url": "https://lab.example.com/mcp",
      "headers": { "Authorization": "Bearer ${input:crosslab-key}" }
    }
  }
}
```

Other clients that support Streamable HTTP with a header of your own usually take this:

```json
{
  "mcpServers": {
    "crosslab": {
      "type": "http",
      "url": "https://lab.example.com/mcp",
      "headers": { "Authorization": "Bearer ${CROSSLAB_API_KEY}" }
    }
  }
}
```

Clients that accept only OAuth sign-ins cannot connect. A server with a private authority must be trusted by the computer that runs the client.

## Tools

| Tool | Needs | What it does |
|---|---|---|
| `list_environments` | `sessions:view` | Browsers and Android engines, and whether a node can run each |
| `list_nodes` | `nodes:view` | Nodes with health, resources, capabilities and sessions |
| `diagnose` | `nodes:view` | What is wrong with nodes, browsers and Android, and how to fix it |
| `list_android_devices` | `nodes:view` | AVDs and whether each is free, in use or reserved |
| `list_templates` | `sessions:view` | Named session setups |
| `list_sessions` | `sessions:view` | Recent sessions, filtered by state or engine |
| `start_browser_session` | `sessions:create` | Starts a browser; returns the WebDriver or Playwright address once |
| `start_android_session` | `sessions:create` | Boots an AVD with Appium; returns the Appium address once |
| `start_session_from_template` | `sessions:create` | Starts what a template describes |
| `get_session` | `sessions:view` | State, timings, failure reason and recent events |
| `wait_for_session` | `sessions:view` | Waits up to 120 s for Ready, Running or an end |
| `stop_session` | `sessions:control` | Stops a session; evidence is then collected |
| `list_artifacts` | `sessions:view` | Evidence with REST download paths |
| `read_artifact_text` | `sessions:view` | The first 256 KB of a text artifact (console, container, network, Logcat, UI tree, metadata) |
| `list_test_runs`, `get_test_run` | `runs:view` | Test runs and their sessions |
| `get_test_results` | `runs:view` | Imported results, failures first |
| `compare_test_runs` | `runs:view` | New, fixed, added and removed tests between two runs |
| `list_reservations` | `reservations:view` | Who has booked nodes and devices |
| `reserve_android_device`, `cancel_reservation` | `reservations:create` | Books a device, or frees it |

Every tool describes its inputs to the client. Results are JSON, with the same field names as in the [REST API](api.md).

A tool that fails returns a result marked as an error, with a sentence that says what to change: a missing permission by name, a wrong value, or "not
found". A wrong or expired key gets the HTTP status 401.

## Example

> Start a Chrome session on CrossLab and wait for it. Open https://example.org in it with a short Selenium script, tell me the page's title, then stop
> the session and list its screenshots.

The agent calls `start_browser_session`, `wait_for_session`, `stop_session` and `list_artifacts`. **CrossLab's tools do not open pages.** The agent does that
itself with the address that it gets, so it needs a way to run code, as coding agents have. An agent without one can still watch sessions, read logs and
compare runs:

> Compare the last two nightly runs. For each new failure, read the console log of its session and tell me the likely cause.

[samples/mcp-session](../samples/mcp-session) does the first example without an AI model, to show the calls:

```powershell
node samples/mcp-session/session.mjs
```

Pages and logs are written by others and can contain text that tries to instruct the agent. Give it a key that can do no harm.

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
