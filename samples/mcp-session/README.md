# MCP session

Calls CrossLab's [MCP tools](../../docs/mcp.md) in the order in which an AI agent would, and drives the browser with plain WebDriver requests.

You need Node.js 20 or newer, a running server, and a key with `sessions:view`, `sessions:create` and `sessions:control`.

```powershell
$env:CROSSLAB_URL = "http://localhost:8080"
$env:CROSSLAB_API_KEY = "<your key>"
```

```powershell
node samples/mcp-session/session.mjs
```

It prints each tool call, the page's title `Hello`, and the evidence, and saves `screenshot.png`. `HTTP 401` means that the key is wrong; `needs the …
permission` names a missing scope.
