export const REPO_URL = 'https://github.com/vemuladheeraj/crosslab'

export const DOC_LINKS = {
  readme: `${REPO_URL}#readme`,
  gettingStarted: `${REPO_URL}/blob/main/docs/getting-started.md`,
  architecture: `${REPO_URL}/blob/main/docs/architecture.md`,
  api: `${REPO_URL}/blob/main/docs/api.md`,
  playwright: `${REPO_URL}/blob/main/docs/playwright.md`,
  seleniumCsharp: `${REPO_URL}/blob/main/docs/selenium-csharp.md`,
  android: `${REPO_URL}/blob/main/docs/android-apps-and-evidence.md`,
  security: `${REPO_URL}/blob/main/SECURITY.md`,
  contributing: `${REPO_URL}/blob/main/CONTRIBUTING.md`,
  roadmap: `${REPO_URL}/blob/main/docs/roadmap.md`,
  status: `${REPO_URL}/blob/main/docs/status.md`,
  license: `${REPO_URL}/blob/main/LICENSE`,
} as const

export interface BrowserEnvironment {
  id: string
  displayName: string
  browser: string
  version: string
  engine: 'Selenium' | 'Playwright' | 'Appium'
  modes: string
  endpoint: string
  image: string
  cpu: number
  memoryMb: number
}

export const ENVIRONMENTS: BrowserEnvironment[] = [
  {
    id: 'chrome',
    displayName: 'Google Chrome (Linux)',
    browser: 'chrome',
    version: '159',
    engine: 'Selenium',
    modes: 'Manual, Automated',
    endpoint: '/wd/hub',
    image: 'selenium/standalone-chrome:159.0.8154.58-chromedriver-159.0.8154.59-grid-4.55.0-20261212',
    cpu: 2,
    memoryMb: 2048,
  },
  {
    id: 'firefox',
    displayName: 'Mozilla Firefox (Linux)',
    browser: 'firefox',
    version: '161',
    engine: 'Selenium',
    modes: 'Manual, Automated',
    endpoint: '/wd/hub',
    image: 'selenium/standalone-firefox:161.0.1-geckodriver-0.37.1-grid-4.55.0-20261212',
    cpu: 2,
    memoryMb: 2048,
  },
  {
    id: 'edge',
    displayName: 'Microsoft Edge (Linux)',
    browser: 'edge',
    version: '159',
    engine: 'Selenium',
    modes: 'Manual, Automated',
    endpoint: '/wd/hub',
    image: 'selenium/standalone-edge:4.55.0-20261212',
    cpu: 2,
    memoryMb: 2048,
  },
  {
    id: 'playwright-chromium',
    displayName: 'Playwright Chromium (Linux)',
    browser: 'chromium',
    version: '1.66.0',
    engine: 'Playwright',
    modes: 'Automated',
    endpoint: '/pw/{sessionId}',
    image: 'mcr.microsoft.com/playwright:v1.66.0-noble',
    cpu: 2,
    memoryMb: 2048,
  },
  {
    id: 'playwright-firefox',
    displayName: 'Playwright Firefox (Linux)',
    browser: 'firefox',
    version: '1.66.0',
    engine: 'Playwright',
    modes: 'Automated',
    endpoint: '/pw/{sessionId}',
    image: 'mcr.microsoft.com/playwright:v1.66.0-noble',
    cpu: 2,
    memoryMb: 2048,
  },
  {
    id: 'playwright-webkit',
    displayName: 'Playwright WebKit (Linux)',
    browser: 'webkit',
    version: '1.66.0',
    engine: 'Playwright',
    modes: 'Automated',
    endpoint: '/pw/{sessionId}',
    image: 'mcr.microsoft.com/playwright:v1.66.0-noble',
    cpu: 2,
    memoryMb: 2048,
  },
  {
    id: 'android',
    displayName: 'Android Emulator (AVD)',
    browser: 'android',
    version: 'Appium 4.1',
    engine: 'Appium',
    modes: 'Manual, Automated',
    endpoint: '/wd/hub + /android/*',
    image: 'Host WHPX / KVM · UiAutomator2 10.8.5',
    cpu: 2,
    memoryMb: 2048,
  },
]

export const MULTI_VERSION_CONFIG_SNIPPET = `{
  "Sessions": {
    "Environments": {
      "chrome-159": {
        "DisplayName": "Google Chrome 159",
        "Browser": "chrome",
        "Version": "159",
        "Engine": "Selenium",
        "Image": "selenium/standalone-chrome:159.0.8154.58-chromedriver-159.0.8154.59-grid-4.55.0-20261212",
        "Cpu": 2,
        "MemoryMb": 2048
      },
      "chrome-previous": {
        "DisplayName": "Google Chrome (pinned previous release)",
        "Browser": "chrome",
        "Version": "<pinned-version>",
        "Engine": "Selenium",
        "Image": "selenium/standalone-chrome:<pinned-tag>",
        "Cpu": 2,
        "MemoryMb": 2048
      },
      "firefox-161": {
        "DisplayName": "Mozilla Firefox 161",
        "Browser": "firefox",
        "Version": "161",
        "Engine": "Selenium",
        "Image": "selenium/standalone-firefox:161.0.1-geckodriver-0.37.1-grid-4.55.0-20261212",
        "Cpu": 2,
        "MemoryMb": 2048
      },
      "playwright-webkit": {
        "DisplayName": "Playwright WebKit 1.66.0",
        "Browser": "webkit",
        "Version": "1.66.0",
        "Engine": "Playwright",
        "Image": "mcr.microsoft.com/playwright:v1.66.0-noble",
        "Cpu": 2,
        "MemoryMb": 2048
      }
    }
  }
}`

export const QUICK_START_COMMANDS = {
  compose: {
    label: 'Install',
    note: 'Requires Docker and the .NET 10 SDK. Creates the settings, secrets and your first account, then open http://localhost:8080.',
    lines: [
      'git clone https://github.com/vemuladheeraj/crosslab.git',
      'cd crosslab',
      'dotnet run --project src/Cli/CrossLab.Cli -- setup',
    ],
  },
  dev: {
    label: 'Local Dev',
    note: 'Requires .NET 10 SDK, Node.js 22+, and Docker for PostgreSQL. Run each service in its own terminal.',
    lines: [
      'docker compose up -d postgres',
      'dotnet run --project src/ControlPlane/CrossLab.Api',
      'dotnet run --project src/NodeAgent/CrossLab.NodeAgent',
      'cd web/dashboard; npm install; npm run dev',
    ],
  },
  e2e: {
    label: 'Verify Stack',
    note: 'Builds CrossLab, runs unit + API integration tests, and executes real-container browser E2E checks.',
    lines: [
      'dotnet build CrossLab.slnx',
      'dotnet test CrossLab.slnx',
      'cd web/dashboard; npm test; npm run build',
      'docker compose --profile e2e run --rm --build e2e',
    ],
  },
} as const

export type GatewayFlowId = 'selenium' | 'playwright' | 'novnc' | 'android'

export interface GatewayFlow {
  id: GatewayFlowId
  label: string
  protocol: string
  clientAuth: string
  hop2Header: string
  targetLabel: string
  targetDetail: string
  accent: string
  guards: string[]
}

export const GATEWAY_FLOWS: Record<GatewayFlowId, GatewayFlow> = {
  selenium: {
    id: 'selenium',
    label: 'Selenium WebDriver',
    protocol: 'HTTP · /wd/hub/*',
    clientAuth: 'HTTP Basic sessionId:accessToken',
    hop2Header: 'X-CrossLab-Session-Key',
    targetLabel: 'Selenium Container',
    targetDetail: 'Isolated Docker network · Chrome / Firefox / Edge',
    accent: '#e3ad3f',
    guards: [
      'One RemoteWebDriver per session — duplicate attempts rejected',
      'se:cdp stripped; only status and session/... forwarded',
      'driver.Quit() triggers evidence capture before container removal',
      'Public egress only unless explicitly allow-listed',
    ],
  },
  playwright: {
    id: 'playwright',
    label: 'Playwright Server',
    protocol: 'WebSocket · /pw/{sessionId}',
    clientAuth: 'Authorization: Bearer <accessToken>',
    hop2Header: 'X-CrossLab-Session-Key',
    targetLabel: 'Playwright Container',
    targetDetail: 'playwright run-server · Chromium / Firefox v1.66.0',
    accent: '#82b3da',
    guards: [
      'Accepts Bearer header, HTTP Basic, or ?token= (access_log off)',
      'Trace zips uploaded to /api/v1/sessions/{id}/artifacts',
      'Optional MP4 video recording sidecar per session',
      'Per-session Docker network removed immediately on stop',
    ],
  },
  novnc: {
    id: 'novnc',
    label: 'Manual Live View',
    protocol: 'WebSocket · RFB / noVNC',
    clientAuth: 'Signed ticket (valid 5 min)',
    hop2Header: 'Per-session VNC password',
    targetLabel: 'Browser Display',
    targetDetail: 'Interactive desktop session inside isolated container',
    accent: '#67b98a',
    guards: [
      'Tickets generated in-process via /api/v1/sessions/{id}/connection',
      'Raw VNC ports are never published to the host network',
      'WebDriver access is refused for Manual-mode sessions',
      'Screenshots and container logs kept after stop or timeout',
    ],
  },
  android: {
    id: 'android',
    label: 'Android Appium',
    protocol: 'HTTP · /wd/hub + /android/*',
    clientAuth: 'HTTP Basic sessionId:accessToken',
    hop2Header: 'X-CrossLab-Session-Key',
    targetLabel: 'Emulator + Appium',
    targetDetail: 'Windows WHPX / Linux KVM · private systemPort',
    accent: '#e0a54c',
    guards: [
      'CrossLab owns emulator lifecycle; Appium never spawns AVDs',
      'Client capability overrides (udid, systemPort) rejected',
      'APK validated in-memory (ZIP + AndroidManifest.xml, zip-slip safe)',
      'ADB never exposed outside Node Agent; Logcat paths redacted',
    ],
  },
}

export interface ArchNodeInfo {
  id: 'client' | 'control' | 'postgres' | 'agent' | 'gateway' | 'runtime'
  title: string
  project: string
  summary: string
  details: string[]
}

export const ARCH_NODES: Record<ArchNodeInfo['id'], ArchNodeInfo> = {
  client: {
    id: 'client',
    title: 'Test Client / Dashboard',
    project: 'web/dashboard · CI runners',
    summary: 'Selenium, Playwright, Appium, curl, or the React dashboard talk exclusively to the control plane.',
    details: [
      'Single origin via Vite (dev) or nginx (Docker)',
      'Zero direct access to Selenium, VNC, or ADB ports',
      'Access tokens returned once at session creation',
    ],
  },
  control: {
    id: 'control',
    title: 'Control Plane API',
    project: 'CrossLab.Api + Application',
    summary: 'Modular monolith managing scheduling, auth verification, viewer tickets, YARP proxying, and evidence.',
    details: [
      'SessionCoordinator allocates capacity-aware nodes',
      'NodeLivenessMonitor marks missed heartbeats Offline',
      'YARP IHttpForwarder proxies traffic over hop 1',
    ],
  },
  postgres: {
    id: 'postgres',
    title: 'PostgreSQL 17',
    project: 'CrossLab.Infrastructure',
    summary: 'Stores nodes, hashed secrets, sessions, lifecycle events, artifact metadata, and test runs.',
    details: [
      'EF Core 10 with versioned migrations',
      'Runtime secrets cleared immediately when sessions end',
      'LocalArtifactStore keeps binary files with SHA-256 digests',
    ],
  },
  agent: {
    id: 'agent',
    title: 'Node Agent Worker',
    project: 'CrossLab.NodeAgent',
    summary: 'Runs on Windows or Linux hosts. Polls sessions/sync, manages containers or emulators, uploads evidence.',
    details: [
      'Authenticates with hashed node secret (Bearer token)',
      'Discovers Docker, WHPX/KVM, AVDs, and Appium drivers',
      'Runs 8-step ordered cleanup for Android sessions',
    ],
  },
  gateway: {
    id: 'gateway',
    title: 'Node Session Gateway',
    project: 'YARP forwarder on node',
    summary: 'Validates X-CrossLab-Session-Key from the control plane and forwards to the target runtime.',
    details: [
      'Translates per-session runtime secrets into container auth',
      'Blocks admin endpoints and unauthorized host commands',
      'Keeps runtime credentials strictly off test clients',
    ],
  },
  runtime: {
    id: 'runtime',
    title: 'Isolated Runtime',
    project: 'Docker / Android Emulator',
    summary: 'Ephemeral browser container or reserved Android AVD instance owned end-to-end by CrossLab.',
    details: [
      'Dedicated container + network per browser session',
      'Loopback Appium 4.1.0 + private systemPort per AVD',
      'Confirmed deleted before cleanupState becomes Done',
    ],
  },
}

export interface LifecycleStage {
  id: string
  label: string
  kind: 'normal' | 'failure'
  cleanup: 'Pending' | 'Done'
  actor: string
  title: string
  description: string
  artifact?: string
}

export const LIFECYCLE_STAGES: LifecycleStage[] = [
  {
    id: 'Requested',
    label: 'Requested',
    kind: 'normal',
    cleanup: 'Pending',
    actor: 'Control Plane API',
    title: 'Session persisted & credentials minted',
    description: 'POST /api/v1/sessions validates environmentId, mode, and limits (CPU 0.5–8, RAM 1–16 GB, timeout 1–240m). Returns accessToken once.',
  },
  {
    id: 'Queued',
    label: 'Queued',
    kind: 'normal',
    cleanup: 'Pending',
    actor: 'SessionCoordinator',
    title: 'Waiting for matching node capacity',
    description: 'Matches requested browser, engine, or AVD against Online, non-draining nodes. Default queue wait ceiling is 120 seconds.',
  },
  {
    id: 'Allocating',
    label: 'Allocating',
    kind: 'normal',
    cleanup: 'Pending',
    actor: 'SessionCoordinator',
    title: 'Node & per-session secret reserved',
    description: 'Reserves CPU/memory on the target node, generates a private runtime session key, and delivers desired state via sessions/sync.',
  },
  {
    id: 'Starting',
    label: 'Starting',
    kind: 'normal',
    cleanup: 'Pending',
    actor: 'Node Agent',
    title: 'Provisioning isolated runtime',
    description: 'Creates a hardened Docker container + network (with egress rules) or boots an Android AVD and checks readiness until healthy.',
  },
  {
    id: 'Ready',
    label: 'Ready',
    kind: 'normal',
    cleanup: 'Pending',
    actor: 'Node Gateway',
    title: 'Ready for client connection',
    description: 'WebDriver /wd/hub, Playwright /pw/{id}, or manual noVNC ticket endpoint opens. Android sessions have a pre-created UiAutomator2 handle.',
  },
  {
    id: 'Running',
    label: 'Running',
    kind: 'normal',
    cleanup: 'Pending',
    actor: 'Test Client / Operator',
    title: 'Active test execution',
    description: 'Automated commands or interactive browser clicks flow through the two-hop gateway. Screenshots, Logcat, or MP4 recording can run on demand.',
  },
  {
    id: 'Stopping',
    label: 'Stopping',
    kind: 'normal',
    cleanup: 'Pending',
    actor: 'Control Plane + Agent',
    title: 'Rejecting new commands',
    description: 'Triggered by POST /stop, driver.Quit(), or expiry. New WebDriver/Android commands halt while the runtime stays briefly alive for evidence.',
  },
  {
    id: 'CollectingEvidence',
    label: 'CollectingEvidence',
    kind: 'normal',
    cleanup: 'Pending',
    actor: 'Node Agent + ArtifactService',
    title: 'Capturing final artifacts',
    description: 'Flushes active MP4 recording, takes a final screenshot, pulls console logs or redacted Logcat, and stores SHA-256 verified files on disk.',
    artifact: 'screenshot.png · console.log · video.mp4 · logcat.txt',
  },
  {
    id: 'Completed',
    label: 'Completed',
    kind: 'normal',
    cleanup: 'Done',
    actor: 'CrossLab Control Plane',
    title: 'Runtime removed & secret cleared',
    description: 'Node confirms container/network or emulator teardown. Runtime session key is wiped from PostgreSQL and cleanupState flips to Done.',
  },
]

export const FAILURE_STAGES: LifecycleStage[] = [
  {
    id: 'AllocationFailed',
    label: 'AllocationFailed',
    kind: 'failure',
    cleanup: 'Done',
    actor: 'SessionCoordinator',
    title: 'No eligible node available',
    description: 'No Online, non-draining node had the requested capability or capacity before the queue timeout expired.',
  },
  {
    id: 'StartupFailed',
    label: 'StartupFailed',
    kind: 'failure',
    cleanup: 'Done',
    actor: 'Node Agent',
    title: 'Container or emulator failed boot',
    description: 'Image pull, container health check, or emulator readiness check failed within StartupTimeoutSeconds (default 600s). Partial resources cleaned.',
  },
  {
    id: 'TimedOut',
    label: 'TimedOut',
    kind: 'failure',
    cleanup: 'Done',
    actor: 'SessionCoordinator',
    title: 'Session exceeded max duration',
    description: 'Captures final screenshot, browser/container logs, and metadata before removing the isolated container and marking cleanupState Done.',
    artifact: 'timeout-screenshot.png · container.log',
  },
  {
    id: 'Cancelled',
    label: 'Cancelled',
    kind: 'failure',
    cleanup: 'Done',
    actor: 'API Client',
    title: 'Stopped before reaching Ready',
    description: 'User or CI cancelled the session during Queued, Allocating, or Starting. Any pending resources are torn down safely.',
  },
]

export type SdkId = 'csharp-selenium' | 'playwright-ts' | 'csharp-appium' | 'curl-api'

export interface SdkSnippet {
  id: SdkId
  label: string
  language: string
  sourceFile: string
  description: string
  code: string
}

export const SDK_SNIPPETS: SdkSnippet[] = [
  {
    id: 'csharp-selenium',
    label: 'C# Selenium',
    language: 'csharp',
    sourceFile: 'docs/selenium-csharp.md',
    description: 'Create an isolated Chrome session and point an ordinary RemoteWebDriver at the returned webDriverUrl. Calling driver.Quit() captures evidence and removes the container.',
    code: `using System.Net.Http.Json;
using System.Text.Json;
using OpenQA.Selenium.Chrome;
using OpenQA.Selenium.Remote;

var baseUrl = new Uri("http://localhost:5080/");
using var api = new HttpClient { BaseAddress = baseUrl };

// 1. Ask CrossLab for an isolated Chrome container.
var res = await api.PostAsJsonAsync("api/v1/sessions", new {
    environmentId = "chrome",
    mode = "Automated"
});
res.EnsureSuccessStatusCode();

var created = await res.Content.ReadFromJsonAsync<JsonElement>();
var id = created.GetProperty("session").GetProperty("id").GetString();
// Carries per-session Basic credentials; returned only once.
var webDriverUrl = new Uri(created.GetProperty("webDriverUrl").GetString()!);

// 2. Wait until the browser is Ready.
string state;
do {
    await Task.Delay(1000);
    var s = await api.GetFromJsonAsync<JsonElement>($"api/v1/sessions/{id}");
    state = s.GetProperty("state").GetString()!;
} while (state != "Ready");

// 3. Standard Selenium test — only the URL differs.
using var driver = new RemoteWebDriver(webDriverUrl, new ChromeOptions());
driver.Navigate().GoToUrl("https://example.com");
Console.WriteLine(driver.Title);
driver.Quit(); // triggers evidence capture & container cleanup`,
  },
  {
    id: 'playwright-ts',
    label: 'Playwright (TS)',
    language: 'ts',
    sourceFile: 'docs/playwright.md',
    description: 'Connect Playwright over CrossLab’s /pw/{sessionId} WebSocket gateway with Bearer auth, record a trace zip, and attach it directly to the session.',
    code: `import { chromium } from 'playwright'

const baseUrl = process.env.CROSSLAB_URL ?? 'http://localhost:5080'

// 1. Create a Playwright session (returns accessToken once).
const res = await fetch(\`\${baseUrl}/api/v1/sessions\`, {
  method: 'POST',
  headers: { 'Content-Type': 'application/json' },
  body: JSON.stringify({
    environmentId: 'playwright-chromium',
    mode: 'Automated',
    testName: 'Example domain smoke test',
  }),
})
const { session, accessToken, playwrightUrl } = await res.json()

// 2. Connect over WebSocket using Bearer auth.
const browser = await chromium.connect(playwrightUrl, {
  headers: { Authorization: \`Bearer \${accessToken}\` },
})
const context = await browser.newContext()
await context.tracing.start({ screenshots: true, snapshots: true })

const page = await context.newPage()
await page.goto('https://example.com')
console.log(await page.title())

// 3. Save trace as session evidence & stop container.
await context.tracing.stop({ path: 'trace.zip' })
await browser.close()
await fetch(\`\${baseUrl}/api/v1/sessions/\${session.id}/stop\`, {
  method: 'POST',
})`,
  },
  {
    id: 'csharp-appium',
    label: 'Appium Android',
    language: 'powershell',
    sourceFile: 'docs/android-apps-and-evidence.md',
    description: 'CrossLab pre-creates a managed UiAutomator2 session bound to the emulator serial and private systemPort. Run the bundled Appium.WebDriver 9.1.0 sample with one command.',
    code: `# 1. Build and debug-sign the deterministic demo APK (com.crosslab.demo)
powershell -NoProfile -ExecutionPolicy Bypass \`
  -File .\\samples\\android-demo-app\\build.ps1

# 2. Point the C# Appium sample at your CrossLab control plane
$env:CROSSLAB_URL = "http://127.0.0.1:5080"
$env:CROSSLAB_AVD = "crosslab_tv_val"
$env:CROSSLAB_APK = ".\\samples\\android-demo-app\\dist\\crosslab-demo.apk"

# 3. Creates session, installs APK, taps button, captures evidence & cleans up
dotnet run --project samples/CrossLab.AppiumSample

# Omit CROSSLAB_APK for a read-only smoke test against the emulator.`,
  },
  {
    id: 'curl-api',
    label: 'REST API (curl)',
    language: 'bash',
    sourceFile: 'docs/api.md',
    description: 'Everything the dashboard does runs over clean, RFC 7807 REST endpoints. Create test runs, inspect nodes, drain scheduling, and fetch SHA-256 verified artifacts.',
    code: `# Create a test run to group related browser/device sessions
curl -X POST http://localhost:5080/api/v1/runs \\
  -H "Content-Type: application/json" \\
  -d '{ "name": "Release 1.4 smoke", "branch": "main" }'

# Start an isolated Chrome session with video recording enabled
curl -X POST http://localhost:5080/api/v1/sessions \\
  -H "Content-Type: application/json" \\
  -d '{ "environmentId": "chrome", "mode": "Manual", "recordVideo": true }'

# Drain a node so active sessions finish without accepting new ones
curl -X POST http://localhost:5080/api/v1/nodes/<node-id>/drain

# Capture an on-demand screenshot and list session artifacts
curl -X POST http://localhost:5080/api/v1/sessions/<id>/screenshots
curl http://localhost:5080/api/v1/sessions/<id>/artifacts`,
  },
]

export interface ApiEndpointRow {
  method: string
  route: string
  purpose: string
}

export const API_ENDPOINTS: ApiEndpointRow[] = [
  { method: 'GET', route: '/api/v1/environments', purpose: 'Browser catalogue with live availability' },
  { method: 'GET', route: '/api/v1/nodes', purpose: 'Execution nodes, capacities, Android & Appium status' },
  { method: 'POST', route: '/api/v1/nodes/{id}/drain', purpose: 'Pause scheduling on a node (pair with /undrain)' },
  { method: 'POST', route: '/api/v1/sessions', purpose: 'Create isolated session; returns token & gateway URL once' },
  { method: 'POST', route: '/api/v1/sessions/{id}/stop', purpose: 'Idempotent stop; captures evidence and cleans up' },
  { method: 'GET', route: '/api/v1/sessions/{id}/artifacts', purpose: 'List evidence metadata with SHA-256 checksums' },
  { method: 'WS', route: '/api/v1/sessions/{id}/viewer?ticket=…', purpose: 'Manual RFB/noVNC live view (5-minute signed ticket)' },
  { method: 'WS', route: '/pw/{sessionId}', purpose: 'Playwright remote server WebSocket gateway' },
  { method: 'ANY', route: '/wd/hub/…', purpose: 'Selenium & Appium W3C WebDriver gateway (HTTP Basic)' },
  { method: 'POST', route: '/api/v1/runs', purpose: 'Create test run grouping with branch/commit/tags' },
]

export interface ProjectNode {
  id: string
  name: string
  layer: 'core' | 'control' | 'edge'
  deps: string[]
  role: string
}

export const PROJECT_MODULES: ProjectNode[] = [
  {
    id: 'domain',
    name: 'CrossLab.Domain',
    layer: 'core',
    deps: [],
    role: 'Entities and invariants (ExecutionNode, BrowserSession). Zero external dependencies.',
  },
  {
    id: 'contracts',
    name: 'CrossLab.Contracts',
    layer: 'core',
    deps: [],
    role: 'Wire DTOs, routes, and header names shared with node agents and API clients.',
  },
  {
    id: 'application',
    name: 'CrossLab.Application',
    layer: 'control',
    deps: ['domain', 'contracts'],
    role: 'Use cases (NodeService, SessionCoordinator), options, and storage abstractions.',
  },
  {
    id: 'infrastructure',
    name: 'CrossLab.Infrastructure',
    layer: 'control',
    deps: ['application'],
    role: 'EF Core DbContext, PostgreSQL migrations, repositories, and LocalArtifactStore.',
  },
  {
    id: 'api',
    name: 'CrossLab.Api',
    layer: 'control',
    deps: ['infrastructure'],
    role: 'Minimal API endpoints, YARP forwarding, background monitors, and composition root.',
  },
  {
    id: 'agent',
    name: 'CrossLab.NodeAgent',
    layer: 'edge',
    deps: ['contracts'],
    role: 'Worker running on execution hosts: Docker runtime, Android emulator, Appium, gateway.',
  },
]

export interface RoadmapPhase {
  phase: string
  title: string
  status: 'done' | 'implemented' | 'planned' | 'idea'
  badge: string
  scope: string
}

export const ROADMAP_PHASES: RoadmapPhase[] = [
  {
    phase: 'Phase 1',
    title: 'Foundation',
    status: 'done',
    badge: 'Done',
    scope: 'Control plane, PostgreSQL, node registration & heartbeats, health API, dashboard shell, Docker Compose, CI.',
  },
  {
    phase: 'Phase 2',
    title: 'Desktop browsers',
    status: 'done',
    badge: 'Done (local)',
    scope: 'Per-session Selenium containers (Chrome, Firefox, Edge), WebDriver gateway, live noVNC view, screenshots/logs, node draining.',
  },
  {
    phase: 'Phase 3',
    title: 'Playwright & evidence',
    status: 'implemented',
    badge: 'Implemented',
    scope: 'Playwright server WebSocket execution, MP4 video recording sidecar, trace uploads, local artifact retention, test run history.',
  },
  {
    phase: 'Phase 4',
    title: 'Android & Appium',
    status: 'done',
    badge: 'Live-validated',
    scope: 'Host capability discovery, AVD management, emulator lifecycle, Appium 4.1 / UiAutomator2 gateway, APK upload, redacted Logcat, screenrecord MP4.',
  },
  {
    phase: 'Phase 5',
    title: 'Hybrid fleet & accounts',
    status: 'done',
    badge: 'Done (one host)',
    scope: 'Accounts, organizations, roles and API keys; Linux and Windows nodes over TLS; encrypted evidence; CLI, MCP server and live Android view. A node on a separate computer is still to be tried.',
  },
  {
    phase: 'Phase 6',
    title: 'Public beta',
    status: 'implemented',
    badge: 'Implemented',
    scope: 'Installer and diagnostics, SDKs for .NET, TypeScript and Python, CI examples, session templates, test result import, and extensions. No release is published yet.',
  },
  {
    phase: 'Later',
    title: 'Platform expansion',
    status: 'idea',
    badge: 'Ideas',
    scope: 'macOS nodes, Safari, iOS simulators, physical Android devices, and several control plane instances.',
  },
]

export const LIMITATIONS = [
  {
    title: 'No published release yet',
    detail: 'Install from a checkout of the repository. Ready-made programs, packages and images are prepared but not published.',
  },
  {
    title: 'No external security audit',
    detail: 'The security review was internal. The node agent controls Docker, which equals administrator rights on its computer.',
  },
  {
    title: 'Single API instance',
    detail: 'Scheduling and viewer tickets live in-process; horizontal API scaling is not implemented yet.',
  },
  {
    title: 'Not tried on separate computers',
    detail: 'Nodes on other physical computers, a public certificate, and many Android emulators at once have not been tested yet.',
  },
  {
    title: 'Native agent egress filtering',
    detail: 'Full egress isolation is enforced inside Docker Compose. Browser containers launched by a natively run agent have unrestricted egress.',
  },
  {
    title: 'Default Docker address pools',
    detail: 'Docker’s default subnet pools cap concurrent per-session networks at roughly 30 unless customized.',
  },
]
