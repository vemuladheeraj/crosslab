// Does what an AI agent does with CrossLab's MCP tools, without an AI model: starts Chrome, opens a page,
// takes a screenshot, stops the session and lists the evidence. Needs Node.js 20 or newer and no packages.
import { writeFile } from "node:fs/promises";

const server = (process.env.CROSSLAB_URL ?? "http://localhost:8080").replace(/\/$/, "");
const key = process.env.CROSSLAB_API_KEY;
if (!key) throw new Error("Set CROSSLAB_API_KEY to a key with sessions:view, sessions:create and sessions:control.");

/** Calls an MCP tool and returns its result. */
async function tool(name, args = {}) {
  const response = await fetch(`${server}/mcp`, {
    method: "POST",
    headers: { Authorization: `Bearer ${key}`, "Content-Type": "application/json", Accept: "application/json, text/event-stream" },
    body: JSON.stringify({ jsonrpc: "2.0", id: 1, method: "tools/call", params: { name, arguments: args } }),
  });
  if (!response.ok) throw new Error(`${name}: HTTP ${response.status}`);
  const text = await response.text();
  const message = JSON.parse(text.startsWith("{") ? text : text.split("\n").findLast((l) => l.startsWith("data:")).slice(5));
  const content = message.result?.content?.[0]?.text;
  if (message.error || message.result.isError) throw new Error(`${name}: ${message.error?.message ?? content}`);
  console.log(`called ${name}`);
  return JSON.parse(content);
}

/** Sends a WebDriver command to the browser. This part is not MCP: the agent's own code does it. */
async function browser(address, method, path, body) {
  const url = new URL(address);
  const authorization = `Basic ${btoa(`${url.username}:${url.password}`)}`;
  url.username = url.password = "";
  const response = await fetch(`${url.href.replace(/\/$/, "")}${path}`, {
    method, headers: { Authorization: authorization, "Content-Type": "application/json" }, body: body && JSON.stringify(body),
  });
  const { value } = await response.json();
  if (!response.ok) throw new Error(`${path}: ${value?.message}`);
  return value;
}

const started = await tool("start_browser_session", { environmentId: "chrome", testName: "MCP sample", timeoutMinutes: 5 });
const sessionId = started.session.id;
try {
  let state = "";
  while (state !== "Ready") {
    ({ state } = await tool("wait_for_session", { sessionId, timeoutSeconds: 60 }));
    if (/Failed|TimedOut|Cancelled|Completed/.test(state)) throw new Error(`The session is ${state}.`);
  }

  const driver = await browser(started.webDriverUrl, "POST", "/session", { capabilities: { alwaysMatch: { browserName: "chrome" } } });
  const path = `/session/${driver.sessionId}`;
  await browser(started.webDriverUrl, "POST", `${path}/url`, { url: "data:text/html,<title>Hello</title><h1>Hello from an agent</h1>" });
  console.log("title:", await browser(started.webDriverUrl, "GET", `${path}/title`));
  await writeFile("screenshot.png", Buffer.from(await browser(started.webDriverUrl, "GET", `${path}/screenshot`), "base64"));
  console.log("saved screenshot.png");
} finally {
  await tool("stop_session", { sessionId });
}

for (let i = 0; i < 30 && (await tool("get_session", { sessionId })).session.cleanupState !== "Done"; i++) {
  await new Promise((resolve) => setTimeout(resolve, 1000));
}
for (const file of await tool("list_artifacts", { sessionId })) console.log("evidence:", file.kind, file.fileName);
