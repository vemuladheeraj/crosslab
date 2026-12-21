import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { mkdtemp, readFile, rm, writeFile } from "node:fs/promises";
import { createServer } from "node:http";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { inspect } from "node:util";
import { test } from "node:test";
import * as sdk from "../dist/index.js";
import { contractFetch, sample, seen } from "./contract.mjs";

const { CrossLab } = sdk;
const json = (value, status = 200, headers = {}) => new Response(JSON.stringify(value), { status, headers });
const base = { baseUrl: "https://lab.example", apiKey: "clk_secret" };

/** A client whose requests get these answers in order. */
function scripted(answers, options = {}) {
  const requests = [];
  const client = new CrossLab({ ...base, ...options, fetch: async (url, init) => {
    requests.push({ path: url.pathname, method: init.method, auth: init.headers.get("Authorization"), body: init.body });
    return answers[requests.length - 1](url, init);
  } });
  return { client, requests };
}

const session = (changes) => ({ ...sample({ $ref: "#/x/SessionDto" }), id: "s1", state: "Queued", endedAt: null, failureReason: null, ...changes });
const created = { session: session(), accessToken: "hidden-token", webDriverUrl: "https://u:hidden-token@h/wd/hub", playwrightUrl: null };

test("every operation matches the API document", async () => {
  const folder = await mkdtemp(join(tmpdir(), "crosslab-"));
  try {
    const apk = join(folder, "app.apk");
    await writeFile(apk, "PK");
    const c = new CrossLab({ ...base, baseUrl: "https://lab.example/base/", organizationId: "0198c0de-1111-7222-8333-444455556666", fetch: contractFetch });
    await c.serverInfo(); await c.diagnostics();
    await c.auth.signIn("a@example.test", "password"); await c.auth.current(); await c.auth.signOut();
    await c.organizations.list(); await c.organizations.current(); await c.organizations.create("O"); await c.organizations.members();
    await c.projects.list(); await c.projects.create({ name: "P" }); await c.projects.update("p", { name: "P", archived: true });
    await c.apiKeys.list(); await c.apiKeys.create({ name: "k", scopes: ["runs:view"], expiresInDays: 30 }); await c.apiKeys.revoke("k");
    await c.environments.list(); await c.environments.devices();
    await c.templates.list(); await c.templates.get("t@2"); await c.templates.versions("t"); await c.templates.delete("t");
    await c.templates.save("t", { environmentId: "chrome", settings: { locale: "de-DE", variables: { SE_SCREEN_DPI: "96" } } });
    await c.nodes.list(); await c.nodes.get("n"); await c.nodes.createPairingCode(); await c.nodes.drain("n"); await c.nodes.resume("n");
    await c.reservations.list(); await c.reservations.cancel("r");
    await c.reservations.create({ nodeId: "n", startsAt: new Date().toISOString(), endsAt: new Date().toISOString(), avdName: "pixel" });
    await c.sessions.list({ state: "Ready", browser: "chrome", engine: "Selenium", testRunId: "r", projectId: "p", before: new Date(), limit: 5 });
    await c.sessions.get("s"); await c.sessions.events("s"); await c.sessions.stop("s"); await c.sessions.screenshot("s");
    await c.sessions.create({ template: "t", tags: ["a"], timeoutMinutes: 5, cpu: 1.5, settings: { screenWidth: 800, screenHeight: 600 } });
    await c.sessions.setNetworkProfile("s", null);
    await c.android.installApp("s", apk); await c.android.launchApp("s", "com.a"); await c.android.terminateApp("s", "com.a");
    await c.android.getApp("s", "com.a"); await c.android.uninstallApp("s", "com.a"); await c.android.device("s");
    await c.android.changeDevice("s", { rotation: 90, latitude: 1.5, longitude: 2 }); await c.android.captureLogcat("s", 100);
    await c.artifacts.list("s"); await c.artifacts.listRecent({ kind: "Video", limit: 5, before: new Date() });
    await c.artifacts.upload("s", "PlaywrightTrace", "trace.zip", new Uint8Array([1]));
    await c.artifacts.download("s", "a", join(folder, "file"));
    assert.equal(await readFile(join(folder, "file"), "utf8"), "file");
    await assert.rejects(c.artifacts.download("s", "a", join(folder, "file")), { code: "EEXIST" });
    await c.runs.list({ status: "Failed", branch: "main", search: "x", projectId: "p", limit: 5 });
    await c.runs.get("r"); await c.runs.create({ name: "R", tags: [] }); await c.runs.complete("r", { status: "Completed", summary: "ok" });
    await c.runs.importResults("r", "<testsuite/>", { fileName: "a b.xml", format: "junit" });
    await c.runs.results("r", { outcome: "Failed", category: "Timeout", search: "x", offset: 1, limit: 2 }); await c.runs.compare("a", "b");
    assert.equal(seen.size, 55);
  } finally {
    await rm(folder, { recursive: true });
  }
});

test("reads are repeated after a limit, changes are not", async () => {
  const limited = () => json({ detail: "The session limit is reached.", traceId: "t1" }, 429, { "Retry-After": "0" });
  const { client, requests } = scripted([limited, () => json([]), limited]);
  assert.deepEqual(await client.projects.list(), []);
  await assert.rejects(client.sessions.create({ environmentId: "chrome", mode: "Automated" }), (error) => {
    assert.ok(error instanceof sdk.CrossLabRateLimitError && error instanceof sdk.CrossLabApiError);
    assert.deepEqual([error.message, error.traceId, error.retryAfterSeconds, error.name], ["The session limit is reached.", "t1", 0, "CrossLabRateLimitError"]);
    return true;
  });
  assert.equal(requests.length, 3);
});

test("each status has its own error, and field messages are joined", async () => {
  for (const [status, type] of [[401, "Authentication"], [403, "Permission"], [404, "NotFound"], [409, "Conflict"]]) {
    await assert.rejects(scripted([() => new Response("<html>", { status })]).client.sessions.get("x"), sdk[`CrossLab${type}Error`]);
  }
  const invalid = () => json({ title: "t", errors: { Mode: ["Bad mode."], Cpu: ["Bad CPU."] } }, 400);
  await assert.rejects(scripted([invalid]).client.sessions.get("x"), { message: "Bad mode. Bad CPU.", status: 400 });
  await assert.rejects(scripted([() => new Response("<html>")]).client.projects.list(), /not from the CrossLab API/);
});

test("failures and logging never show the key or a session's address", async () => {
  const client = new CrossLab({ ...base, baseUrl: "http://127.0.0.1:1", maxRetries: 0 });
  const error = await client.projects.list().then(() => assert.fail(), (e) => e);
  assert.ok(error instanceof sdk.CrossLabConnectionError);
  const { client: other } = scripted([() => json(created), () => json(session({ state: "Ready" }))]);
  const running = await other.sessions.start({ environmentId: "chrome", mode: "Automated" });
  for (const text of [inspect(error, { depth: 9 }), inspect(client, { depth: 9 }), inspect(running, { depth: 9 }), JSON.stringify(running)]) {
    assert.doesNotMatch(text, /clk_secret|hidden-token/);
  }
  assert.equal(running.webDriverUrl, created.webDriverUrl);
  assert.equal(running.reportLine, "crosslab-session: s1");
});

test("a session that fails to start is stopped and explained", async () => {
  const { client, requests } = scripted([
    () => json(created), () => json(session({ state: "StartupFailed", endedAt: "2026-01-01T00:00:00Z", failureReason: "no image" })), () => json(session())]);
  await assert.rejects(client.sessions.start({ environmentId: "chrome", mode: "Automated" }), (error) =>
    error instanceof sdk.CrossLabSessionError && /no image/.test(error.message) && error.session.state === "StartupFailed");
  assert.equal(requests.at(-1).path, "/api/v1/sessions/s1/stop");

  const slow = scripted([() => json(session())]);
  await assert.rejects(slow.client.sessions.waitUntilReady("s1", { timeoutMs: 0 }), /not ready after 0 seconds; it is Queued/);
});

test("requests time out and can be cancelled", async () => {
  const server = createServer(() => undefined);
  await new Promise((resolve) => server.listen(0, "127.0.0.1", resolve));
  try {
    const client = new CrossLab({ ...base, baseUrl: `http://127.0.0.1:${server.address().port}`, timeoutMs: 100, maxRetries: 0 });
    await assert.rejects(client.projects.list(), /did not answer within 0.1 seconds/);
    const stop = new AbortController();
    setTimeout(() => stop.abort(), 20);
    await assert.rejects(client.projects.list({ signal: stop.signal }), { name: "AbortError" });
  } finally {
    server.closeAllConnections();
    server.close();
  }
});

test("a sign-in is renewed once for parallel requests", async () => {
  let refreshes = 0;
  const signIn = (accessToken) => ({ ...sample({ $ref: "#/x/SignInResponse" }), accessToken, refreshToken: `r-${accessToken}` });
  const client = new CrossLab({ baseUrl: "https://lab.example", apiKey: "", fetch: async (url, init) => {
    if (url.pathname.endsWith("/refresh")) {
      refreshes++;
      assert.equal(JSON.parse(init.body).refreshToken, "r-old");
      return json(signIn("new"));
    }
    return init.headers.get("Authorization") === "Bearer new" ? json([]) : json({}, 401);
  } });
  const stored = [];
  client.auth.resume(signIn("old"), (renewed) => stored.push(renewed.accessToken));
  await Promise.all([client.projects.list(), client.nodes.list(), client.runs.list()]);
  assert.deepEqual([refreshes, stored], [1, ["new"]]);
});

test("lists are read page by page", async () => {
  const page = Array.from({ length: 200 }, (_, i) => session({ id: `s${i}`, createdAt: `2026-01-01T00:00:00.${String(999 - i).padStart(3, "0")}Z` }));
  const { client } = scripted([() => json(page), (url) => { assert.equal(url.searchParams.get("before"), page.at(-1).createdAt); return json([session()]); }]);
  let count = 0;
  for await (const _ of client.sessions.listAll({ state: "Completed" })) count++;
  assert.equal(count, 201);
});

test("options are checked, and versions agree", async () => {
  assert.throws(() => new CrossLab({ baseUrl: "https://u:p@h", apiKey: "k" }), /must not contain credentials/);
  assert.throws(() => new CrossLab({ baseUrl: "ftp://h" }), /http or https/);
  assert.equal(sdk.version, JSON.parse(readFileSync(new URL("../package.json", import.meta.url), "utf8")).version);
  const server = (version) => scripted([() => json({ version })]).client.ensureCompatible();
  await server(`${sdk.version}+abc`); await server("0.99.0");
  await assert.rejects(server("0.1.0"), /does not support/);
  await assert.rejects(server("1.0.0"), /does not support/);
});
