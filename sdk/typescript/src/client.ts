import { createWriteStream, openAsBlob } from "node:fs";
import { basename } from "node:path";
import { Readable } from "node:stream";
import { pipeline } from "node:stream/promises";
import { CrossLabError, CrossLabSessionError } from "./errors.js";
import { type CallOptions, type CrossLabOptions, delay, type QueryValues, Transport } from "./transport.js";
import type * as t from "./types.js";

/** The version of this package. A test keeps it equal to package.json. */
export const version = "0.2.0";

const id = encodeURIComponent;
const pageSize = 200;

/** File contents: bytes, text, or a Blob such as `await openAsBlob(path)`. A string is the content, not a path. */
export type Content = Uint8Array<ArrayBuffer> | Blob | string;

export interface SessionQuery {
  state?: string;
  browser?: string;
  engine?: "Selenium" | "Playwright" | "Android";
  testRunId?: string;
  projectId?: string;
  /** Only older ones: pass the last `createdAt` for the next page. */
  before?: string | Date;
  limit?: number;
}

export interface TestRunQuery {
  status?: string;
  branch?: string;
  search?: string;
  projectId?: string;
  /** Only older ones: pass the last `startedAt` for the next page. */
  before?: string | Date;
  limit?: number;
}

export interface WaitOptions extends CallOptions {
  /** Default: 300 000. A node may first have to download an image or boot an emulator. */
  timeoutMs?: number;
}

/**
 * The CrossLab API. It manages sessions, evidence and test runs; the browsers and devices themselves are driven with
 * Playwright, Selenium or Appium, using the address that starting a session returns.
 *
 * @example
 * const crosslab = new CrossLab();   // CROSSLAB_URL and CROSSLAB_API_KEY
 * const session = await crosslab.sessions.start({ environmentId: "playwright-chromium", mode: "Automated" });
 * try {
 *   const browser = await chromium.connect(session.playwrightUrl!, { headers: session.playwrightHeaders });
 * } finally {
 *   await session.stop();
 * }
 */
export class CrossLab {
  readonly #transport: Transport;
  readonly auth: Auth;
  readonly organizations: Organizations;
  readonly projects: Projects;
  readonly apiKeys: ApiKeys;
  readonly environments: Environments;
  readonly templates: Templates;
  readonly nodes: Nodes;
  readonly reservations: Reservations;
  readonly sessions: Sessions;
  /** Apps and settings of the device behind an Android session. */
  readonly android: Android;
  readonly artifacts: Artifacts;
  readonly runs: Runs;

  constructor(options: CrossLabOptions = {}) {
    const transport = this.#transport = new Transport(options);
    this.auth = new Auth(transport);
    this.organizations = new Organizations(transport);
    this.projects = new Projects(transport);
    this.apiKeys = new ApiKeys(transport);
    this.environments = new Environments(transport);
    this.templates = new Templates(transport);
    this.nodes = new Nodes(transport);
    this.reservations = new Reservations(transport);
    this.sessions = new Sessions(transport);
    this.android = new Android(transport);
    this.artifacts = new Artifacts(transport);
    this.runs = new Runs(transport);
  }

  /** The organization that requests act in. Undefined uses the person's default. */
  get organizationId(): string | undefined {
    return this.#transport.organizationId;
  }

  set organizationId(value: string | undefined) {
    this.#transport.organizationId = value;
  }

  serverInfo(options?: CallOptions): Promise<t.SystemInfo> {
    return this.#transport.json("system/info", { ...options });
  }

  /** What is in order on the nodes and what is not, with advice. */
  diagnostics(options?: CallOptions): Promise<t.Diagnostics> {
    return this.#transport.json("diagnostics", { ...options });
  }

  /** Fails if the installation is older than this package or has another major version. */
  async ensureCompatible(options?: CallOptions): Promise<t.SystemInfo> {
    const server = await this.serverInfo(options);
    const [own = 0, ownMinor = 0] = version.split(".").map(Number);
    const [major = 0, minor = 0] = server.version.split(".").map(Number);
    if (own !== major || minor < ownMinor) {
      throw new CrossLabError(`@crosslab/client ${version} does not support CrossLab ${server.version}. Use the package version that matches it.`);
    }
    return server;
  }
}

/** Signing in as a person, and who is signed in. Programs should use an API key instead. */
export class Auth {
  constructor(private readonly transport: Transport) {}

  /** Signs in. Later requests use and renew the sign-in by themselves. */
  async signIn(email: string, password: string, options?: CallOptions): Promise<t.SignInResponse> {
    const signIn = await this.transport.json<t.SignInResponse>("auth/login", {
      ...options, method: "POST", query: { tokens: true }, json: { email, password }, anonymous: true,
    });
    this.resume(signIn);
    return signIn;
  }

  /**
   * Continues a stored sign-in. A refresh token works once: store the new sign-in that `onRenewed` receives.
   */
  resume(signIn: t.SignInResponse, onRenewed?: (signIn: t.SignInResponse) => void): void {
    this.transport.signIn = signIn;
    this.transport.onRenewed = onRenewed;
  }

  /** Ends the sign-in on the server and forgets its tokens. */
  async signOut(options?: CallOptions): Promise<void> {
    const signIn = this.transport.signIn;
    if (!signIn) return;
    await this.transport.json("auth/logout", { ...options, method: "POST", json: { refreshToken: signIn.refreshToken } });
    this.transport.signIn = undefined;
  }

  /** The person or the owner of the key, their organizations, and what the credential may do. */
  current(options?: CallOptions): Promise<t.CurrentUser> {
    return this.transport.json("auth/me", { ...options });
  }
}

export class Organizations {
  constructor(private readonly transport: Transport) {}

  /** The organizations of the signed-in person. */
  async list(options?: CallOptions): Promise<t.Membership[]> {
    return (await this.transport.json<t.CurrentUser>("auth/me", { ...options })).organizations;
  }

  /** The organization that requests act in. */
  current(options?: CallOptions): Promise<t.Organization> {
    return this.transport.json("organization", { ...options });
  }

  create(name: string, options?: CallOptions): Promise<t.Organization> {
    return this.transport.json("organizations", { ...options, method: "POST", json: { name } });
  }

  members(options?: CallOptions): Promise<t.Member[]> {
    return this.transport.json("organization/members", { ...options });
  }
}

export class Projects {
  constructor(private readonly transport: Transport) {}

  list(options?: CallOptions): Promise<t.Project[]> {
    return this.transport.json("projects", { ...options });
  }

  create(request: t.SaveProjectRequest, options?: CallOptions): Promise<t.Project> {
    return this.transport.json("projects", { ...options, method: "POST", json: request });
  }

  /** Replaces name, description and limit. `archived` takes the project out of use. */
  update(projectId: string, request: t.SaveProjectRequest, options?: CallOptions): Promise<t.Project> {
    return this.transport.json(`projects/${id(projectId)}`, { ...options, method: "PUT", json: request });
  }
}

/** API keys. A key cannot create other keys: this needs a person's sign-in. */
export class ApiKeys {
  constructor(private readonly transport: Transport) {}

  list(options?: CallOptions): Promise<t.ApiKey[]> {
    return this.transport.json("api-keys", { ...options });
  }

  /** The key itself is in the result, and only there. */
  create(request: t.CreateApiKeyRequest, options?: CallOptions): Promise<t.CreateApiKeyResponse> {
    return this.transport.json("api-keys", { ...options, method: "POST", json: request });
  }

  revoke(keyId: string, options?: CallOptions): Promise<void> {
    return this.transport.json(`api-keys/${id(keyId)}`, { ...options, method: "DELETE" });
  }
}

export class Environments {
  constructor(private readonly transport: Transport) {}

  list(options?: CallOptions): Promise<t.Environment[]> {
    return this.transport.json("environments", { ...options });
  }

  /** Android devices on the nodes, and whether each is free. */
  devices(options?: CallOptions): Promise<t.Device[]> {
    return this.transport.json("devices", { ...options });
  }
}

/** Named, versioned ways to start a session. */
export class Templates {
  constructor(private readonly transport: Transport) {}

  /** The newest version of each template. */
  list(options?: CallOptions): Promise<t.Template[]> {
    return this.transport.json("templates", { ...options });
  }

  /** @param reference `name`, or `name@version` for a fixed version. */
  get(reference: string, options?: CallOptions): Promise<t.Template> {
    return this.transport.json(`templates/${id(reference)}`, { ...options });
  }

  versions(name: string, options?: CallOptions): Promise<t.Template[]> {
    return this.transport.json(`templates/${id(name)}/versions`, { ...options });
  }

  /** Adds the next version. Saving the newest version again changes nothing. */
  save(name: string, request: t.SaveTemplateRequest, options?: CallOptions): Promise<t.Template> {
    return this.transport.json(`templates/${id(name)}`, { ...options, method: "PUT", json: request });
  }

  delete(name: string, options?: CallOptions): Promise<void> {
    return this.transport.json(`templates/${id(name)}`, { ...options, method: "DELETE" });
  }
}

export class Nodes {
  constructor(private readonly transport: Transport) {}

  list(options?: CallOptions): Promise<t.Node[]> {
    return this.transport.json("nodes", { ...options });
  }

  get(nodeId: string, options?: CallOptions): Promise<t.Node> {
    return this.transport.json(`nodes/${id(nodeId)}`, { ...options });
  }

  /** A one-time code with which a new node joins. Treat it like a password. */
  createPairingCode(options?: CallOptions): Promise<t.PairingCode> {
    return this.transport.json("nodes/pairing-codes", { ...options, method: "POST" });
  }

  /** Lets running sessions finish and gives the node no new ones. */
  drain(nodeId: string, options?: CallOptions): Promise<t.Node> {
    return this.transport.json(`nodes/${id(nodeId)}/drain`, { ...options, method: "POST" });
  }

  /** Ends draining or maintenance. */
  resume(nodeId: string, options?: CallOptions): Promise<t.Node> {
    return this.transport.json(`nodes/${id(nodeId)}/undrain`, { ...options, method: "POST" });
  }
}

/** Bookings of nodes and Android devices. */
export class Reservations {
  constructor(private readonly transport: Transport) {}

  list(options?: CallOptions): Promise<t.Reservation[]> {
    return this.transport.json("reservations", { ...options });
  }

  create(request: t.CreateReservationRequest, options?: CallOptions): Promise<t.Reservation> {
    return this.transport.json("reservations", { ...options, method: "POST", json: request });
  }

  cancel(reservationId: string, options?: CallOptions): Promise<void> {
    return this.transport.json(`reservations/${id(reservationId)}`, { ...options, method: "DELETE" });
  }
}

/** Browser and Android sessions. For Android use `environmentId: "android"` and give an `avdName`. */
export class Sessions {
  constructor(private readonly transport: Transport) {}

  /** One page, newest first. */
  list(query?: SessionQuery, options?: CallOptions): Promise<t.Session[]> {
    return this.transport.json("sessions", { ...options, query: { ...query } as QueryValues });
  }

  /** All that match, newest first, fetched page by page as you read. */
  async *listAll(query?: Omit<SessionQuery, "limit">, options?: CallOptions): AsyncGenerator<t.Session> {
    let before = query?.before;
    while (true) {
      const page = await this.list({ ...query, before, limit: pageSize } as SessionQuery, options);
      yield* page;
      if (page.length < pageSize) return;
      before = page.at(-1)!.createdAt;
    }
  }

  get(sessionId: string, options?: CallOptions): Promise<t.Session> {
    return this.transport.json(`sessions/${id(sessionId)}`, { ...options });
  }

  /**
   * Asks for a session and returns at once, before it can be used. The addresses in the result contain the session's
   * credential and are not shown again.
   */
  create(request: t.CreateSessionRequest, options?: CallOptions): Promise<t.CreateSessionResponse> {
    return this.transport.json("sessions", { ...options, method: "POST", json: request });
  }

  /** Starts a session and waits until it can be used. If that fails, the session is stopped. Call `stop()` when done. */
  async start(request: t.CreateSessionRequest, options?: WaitOptions): Promise<RunningSession> {
    const created = await this.create(request, options);
    try {
      return new RunningSession(this, { ...created, session: await this.waitUntilReady(created.session.id, options) });
    } catch (error) {
      await this.stop(created.session.id).catch(() => undefined);
      throw error;
    }
  }

  /** Waits until the session is ready or already in use. */
  waitUntilReady(sessionId: string, options?: WaitOptions): Promise<t.Session> {
    return this.#wait(sessionId, "ready", options, (session) => {
      if (session.endedAt) {
        throw new CrossLabSessionError(
          `Session ${sessionId} ended before it was ready (${session.state}): ${session.failureReason ?? "no reason given"}`, session);
      }
      return session.state === "Ready" || session.state === "Running";
    });
  }

  /** Waits until the session has ended and its evidence is stored. */
  waitUntilEnded(sessionId: string, options?: WaitOptions): Promise<t.Session> {
    return this.#wait(sessionId, "finished", options, (session) => Boolean(session.endedAt) && session.cleanupState !== "Pending");
  }

  async #wait(sessionId: string, goal: string, options: WaitOptions | undefined, done: (session: t.Session) => boolean): Promise<t.Session> {
    const timeoutMs = options?.timeoutMs ?? 300_000;
    const end = Date.now() + timeoutMs;
    while (true) {
      const session = await this.get(sessionId, options);
      if (done(session)) return session;
      if (Date.now() >= end) {
        throw new CrossLabSessionError(`Session ${sessionId} was not ${goal} after ${timeoutMs / 1000} seconds; it is ${session.state}.`, session);
      }
      await delay(Math.min(1000, Math.max(end - Date.now(), 1)), options?.signal);
    }
  }

  /** Stops the session. CrossLab then stores its evidence and removes the browser or emulator. */
  stop(sessionId: string, options?: CallOptions): Promise<t.Session> {
    return this.transport.json(`sessions/${id(sessionId)}/stop`, { ...options, method: "POST" });
  }

  /** What happened to the session, oldest first. */
  events(sessionId: string, options?: CallOptions): Promise<t.SessionEvent[]> {
    return this.transport.json(`sessions/${id(sessionId)}/events`, { ...options });
  }

  /** Slows down or cuts the connection of a running Chromium session. Null restores it. */
  setNetworkProfile(sessionId: string, profile: string | null, options?: CallOptions): Promise<t.Session> {
    return this.transport.json(`sessions/${id(sessionId)}/network`, { ...options, method: "PUT", json: { profile } });
  }

  /** Takes a screenshot and stores it with the session. */
  screenshot(sessionId: string, options?: CallOptions): Promise<t.Artifact> {
    return this.transport.json(`sessions/${id(sessionId)}/screenshots`, { ...options, method: "POST" });
  }
}

/** A session that can be used. */
export class RunningSession {
  // Private, so that logging the object does not reveal the credential.
  readonly #created: t.CreateSessionResponse;
  readonly #sessions: Sessions;
  readonly id: string;
  readonly session: t.Session;

  constructor(sessions: Sessions, created: t.CreateSessionResponse) {
    this.#sessions = sessions;
    this.#created = created;
    this.id = created.session.id;
    this.session = created.session;
  }

  /** For Playwright's `connect`, together with `playwrightHeaders`. Undefined for other engines. */
  get playwrightUrl(): string | undefined {
    return this.#created.playwrightUrl ?? undefined;
  }

  /** The headers that `connect` must send. They contain the session's credential: do not log them. */
  get playwrightHeaders(): Record<string, string> {
    return { Authorization: `Bearer ${this.#created.accessToken}` };
  }

  /** For Selenium and Appium clients. Contains the session's credential: do not log it. */
  get webDriverUrl(): string {
    return this.#created.webDriverUrl;
  }

  /** The line that connects a test to this session in an imported report. Print it from the test. */
  get reportLine(): string {
    return `crosslab-session: ${this.id}`;
  }

  /** Stops the session. A failure to stop is ignored, so that it does not hide a test's own failure. */
  async stop(): Promise<void> {
    await this.#sessions.stop(this.id).catch(() => undefined);
  }
}

/** The device behind an Android session. */
export class Android {
  constructor(private readonly transport: Transport) {}

  #path(sessionId: string, rest: string): string {
    return `sessions/${id(sessionId)}/android/${rest}`;
  }

  /** Installs an APK from a file. */
  async installApp(sessionId: string, apkPath: string, options?: CallOptions): Promise<t.AndroidAppInstallResult> {
    const form = new FormData();
    form.set("file", await openAsBlob(apkPath), basename(apkPath));
    return this.transport.json(this.#path(sessionId, "apps"), { ...options, method: "POST", body: form, noTimeout: true });
  }

  /** @param activity Without one, the app's main activity starts. */
  launchApp(sessionId: string, packageName: string, activity?: string, options?: CallOptions): Promise<t.AndroidAppActionResult> {
    return this.transport.json(this.#path(sessionId, "apps/launch"), { ...options, method: "POST", json: { packageName, activity } });
  }

  terminateApp(sessionId: string, packageName: string, options?: CallOptions): Promise<t.AndroidAppActionResult> {
    return this.transport.json(this.#path(sessionId, "apps/terminate"), { ...options, method: "POST", json: { packageName } });
  }

  getApp(sessionId: string, packageName: string, options?: CallOptions): Promise<t.AndroidAppInfo> {
    return this.transport.json(this.#path(sessionId, `apps/${id(packageName)}`), { ...options });
  }

  uninstallApp(sessionId: string, packageName: string, options?: CallOptions): Promise<t.AndroidAppActionResult> {
    return this.transport.json(this.#path(sessionId, `apps/${id(packageName)}`), { ...options, method: "DELETE" });
  }

  device(sessionId: string, options?: CallOptions): Promise<t.AndroidDeviceInfo> {
    return this.transport.json(this.#path(sessionId, "device"), { ...options });
  }

  /** Changes rotation, network, location, time zone or an app's language. */
  changeDevice(sessionId: string, request: t.AndroidDeviceSettingsRequest, options?: CallOptions): Promise<t.AndroidDeviceSettingsResult> {
    return this.transport.json(this.#path(sessionId, "device"), { ...options, method: "PUT", json: request });
  }

  /** Stores the device's log as evidence. */
  captureLogcat(sessionId: string, lines?: number, options?: CallOptions): Promise<t.Artifact> {
    return this.transport.json(this.#path(sessionId, "logcat"), { ...options, method: "POST", query: { lines } });
  }
}

/** Screenshots, videos, logs and other files of sessions. */
export class Artifacts {
  constructor(private readonly transport: Transport) {}

  list(sessionId: string, options?: CallOptions): Promise<t.Artifact[]> {
    return this.transport.json(`sessions/${id(sessionId)}/artifacts`, { ...options });
  }

  /** The newest evidence across sessions. */
  listRecent(
    query?: { kind?: string; projectId?: string; before?: string | Date; limit?: number }, options?: CallOptions): Promise<t.ArtifactListItem[]> {
    return this.transport.json("artifacts", { ...options, query });
  }

  /** The file as a response, to read it as text, bytes or a stream. */
  open(sessionId: string, artifactId: string, options?: CallOptions): Promise<Response> {
    return this.transport.send(`sessions/${id(sessionId)}/artifacts/${id(artifactId)}`, { ...options, noTimeout: true });
  }

  /** Writes a file to disk without holding it in memory. Refuses to overwrite an existing file. */
  async download(sessionId: string, artifactId: string, path: string, options?: CallOptions): Promise<void> {
    const response = await this.open(sessionId, artifactId, options);
    await pipeline(Readable.fromWeb(response.body as import("node:stream/web").ReadableStream), createWriteStream(path, { flags: "wx" }));
  }

  /** Adds a file to a session's evidence, for example a Playwright trace. */
  upload(sessionId: string, kind: string, fileName: string, content: Content, options?: CallOptions): Promise<t.Artifact> {
    return this.transport.json(`sessions/${id(sessionId)}/artifacts`, { ...options, method: "POST", query: { kind, fileName }, body: content, noTimeout: true });
  }
}

/** Test runs: they group the sessions and results of one execution of a test suite. */
export class Runs {
  constructor(private readonly transport: Transport) {}

  /** One page, newest first. */
  list(query?: TestRunQuery, options?: CallOptions): Promise<t.TestRun[]> {
    return this.transport.json("runs", { ...options, query: { ...query } as QueryValues });
  }

  /** All that match, newest first, fetched page by page as you read. */
  async *listAll(query?: Omit<TestRunQuery, "limit">, options?: CallOptions): AsyncGenerator<t.TestRun> {
    let before = query?.before;
    while (true) {
      const page = await this.list({ ...query, before, limit: pageSize } as TestRunQuery, options);
      yield* page;
      if (page.length < pageSize) return;
      before = page.at(-1)!.startedAt;
    }
  }

  /** A run with its sessions and imported reports. */
  get(runId: string, options?: CallOptions): Promise<t.TestRunDetail> {
    return this.transport.json(`runs/${id(runId)}`, { ...options });
  }

  /** Starts a run. Pass its id as `testRunId` of the sessions that belong to it. */
  create(request: t.CreateTestRunRequest, options?: CallOptions): Promise<t.TestRun> {
    return this.transport.json("runs", { ...options, method: "POST", json: request });
  }

  /** Without a status, the run fails if a session or an imported test failed. */
  complete(runId: string, request: { status?: "Completed" | "Failed" | "Aborted"; summary?: string } = {}, options?: CallOptions): Promise<t.TestRun> {
    return this.transport.json(`runs/${id(runId)}/complete`, { ...options, method: "POST", json: request });
  }

  /**
   * Imports a report: JUnit XML, NUnit 3 XML, TRX or Playwright JSON. Importing the same file again adds nothing.
   * Use `await openAsBlob(path)` from `node:fs` for a file.
   */
  importResults(
    runId: string, report: Content,
    settings: { fileName?: string; format?: "auto" | "junit" | "nunit" | "trx" | "playwright" } = {}, options?: CallOptions,
  ): Promise<t.ImportResultsResponse> {
    return this.transport.json(`runs/${id(runId)}/results`, { ...options, method: "POST", query: settings, body: report, noTimeout: true });
  }

  /** Imported results, failures first. */
  results(
    runId: string, query?: { outcome?: string; category?: string; search?: string; offset?: number; limit?: number }, options?: CallOptions,
  ): Promise<t.TestResultPage> {
    return this.transport.json(`runs/${id(runId)}/results`, { ...options, query });
  }

  /** What changed since an earlier run. Both need imported results. */
  compare(baseRunId: string, headRunId: string, options?: CallOptions): Promise<t.TestRunComparison> {
    return this.transport.json(`runs/${id(headRunId)}/compare/${id(baseRunId)}`, { ...options });
  }
}
