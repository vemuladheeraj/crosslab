// Generated from docs/api/openapi.v1.json by sdk/generate.mjs. Do not edit.
// Times are ISO 8601 strings, ids are UUIDs.

export interface AndroidAppActionRequest {
  packageName: string;
  activity?: string | null;
}

export interface AndroidAppActionResult {
  succeeded: boolean;
  packageName: string;
  message: string;
}

export interface AndroidAppInfo {
  packageName: string;
  installed: boolean;
  versionName?: string | null;
  versionCode?: string | null;
  apkPath?: string | null;
}

export interface AndroidAppInstallResult {
  installed: boolean;
  packageName: string | null;
  versionName: string | null;
  versionCode: string | null;
  sha256: string;
  sizeBytes: number;
  message?: string | null;
}

export interface AndroidDeviceInfo {
  model: string | null;
  androidVersion: string | null;
  apiLevel: string | null;
  abi: string | null;
  width: number;
  height: number;
  density: number;
  rotation: number;
  isTelevision: boolean;
  airplaneMode: boolean;
  timeZone: string | null;
  locale: string | null;
  batteryPercent: number | null;
  focusedApp: string | null;
  installedApps: string[];
}

/** Changes to a running emulator. Only the fields that are set are applied. */
export interface AndroidDeviceSettingsRequest {
  /** Quarter turns, 0 to 3. Apps that fix their orientation do not turn. */
  rotation?: number | null;
  /** A name from NetworkProfiles, or "none" for the full connection. */
  networkProfile?: string | null;
  latitude?: number | null;
  longitude?: number | null;
  /** An IANA name such as `Europe/Berlin`. */
  timeZone?: string | null;
  /** A BCP 47 tag such as `de-DE` for the app in PackageName, Android 13 and later. */
  locale?: string | null;
  packageName?: string | null;
}

export interface AndroidDeviceSettingsResult {
  succeeded: boolean;
  message: string;
}

export interface AndroidRecordingStartRequest {
  maxDurationSeconds?: number | null;
}

export interface AndroidRecordingStatus {
  recording: boolean;
  state?: string | null;
  fileName?: string | null;
  startedAt?: string | null;
}

/**
 * The emulator behind an Android session. The serial identifies it on its node only; clients are not given ADB
 * access, and UiAutomator2 system ports are never exposed publicly.
 */
export interface AndroidSessionInfo {
  avdName: string;
  emulatorInstanceId?: string | null;
  adbSerial?: string | null;
  appiumSessionId?: string | null;
  appiumState?: string | null;
}

/** A short-lived invitation to the live stream of an Android session. */
export interface AndroidStreamConnection {
  url: string;
  /** `control` or `view`. The server enforces it, whatever the client does. */
  mode: string;
  expiresAt: string;
}

export interface ApiKey {
  id: string;
  name: string;
  prefix: string;
  scopes: string[];
  projectId: string | null;
  createdBy: string;
  createdAt: string;
  expiresAt: string | null;
  lastUsedAt: string | null;
  status: string;
}

export interface Artifact {
  id: string;
  kind: string;
  fileName: string;
  contentType: string;
  sizeBytes: number;
  sha256: string;
  createdAt: string;
}

/** Evidence together with the session it came from, for browsing across sessions. */
export interface ArtifactListItem {
  artifact: Artifact;
  sessionId: string;
  environmentId: string;
  testName: string | null;
  projectId: string | null;
}

export interface AuditEvent {
  id: string;
  at: string;
  actor: string;
  viaApiKey: boolean;
  action: string;
  targetType: string | null;
  targetId: string | null;
  detail: string | null;
  ipAddress: string | null;
}

export interface AuthSession {
  id: string;
  client: string | null;
  ipAddress: string | null;
  createdAt: string;
  lastUsedAt: string;
  expiresAt: string;
  isCurrent: boolean;
}

/** What the sign-in page needs to know before anybody is signed in. */
export interface AuthStatus {
  setupRequired: boolean;
  registration: string;
  minPasswordLength: number;
}

export interface ChangePasswordRequest {
  currentPassword: string;
  newPassword: string;
}

export interface ChangeRoleRequest {
  role: string;
}

export interface CompleteTestRunRequest {
  status?: string | null;
  summary?: string | null;
}

export interface CreateApiKeyRequest {
  name: string;
  scopes: string[];
  projectId?: string | null;
  expiresInDays?: number | null;
}

/** The key itself is shown only here. */
export interface CreateApiKeyResponse {
  apiKey: ApiKey;
  key: string;
}

export interface CreateInvitationRequest {
  email: string;
  role: string;
  projectIds?: string[] | null;
}

export interface CreateInvitationResponse {
  invitation: Invitation;
  link: SecretLink;
}

export interface CreateOrganizationRequest {
  name: string;
}

export interface CreateReservationRequest {
  nodeId: string;
  startsAt: string;
  endsAt: string;
  /** Null reserves the whole node. */
  avdName?: string | null;
  projectId?: string | null;
  note?: string | null;
}

export interface CreateSessionRequest {
  /** From the catalogue, or `android`. May be empty when Template is given. */
  environmentId?: string;
  /** Automated or Manual. May be empty when Template is given. */
  mode?: string;
  timeoutMinutes?: number | null;
  cpu?: number | null;
  memoryMb?: number | null;
  recordVideo?: boolean;
  testRunId?: string | null;
  testName?: string | null;
  tags?: string[] | null;
  avdName?: string | null;
  projectId?: string | null;
  captureNetwork?: boolean;
  networkProfile?: string | null;
  /** `name` for the newest version or `name@version`. Values given in the request win over the template's. */
  template?: string | null;
  settings?: SessionSettings | null;
}

/**
 * Returned once on creation. The access token, the WebDriver address and the Playwright address are never shown
 * again: they contain the credential of the session.
 */
export interface CreateSessionResponse {
  session: Session;
  accessToken: string;
  webDriverUrl: string;
  playwrightUrl?: string | null;
}

export interface CreateTestRunRequest {
  name: string;
  branch?: string | null;
  commitSha?: string | null;
  externalId?: string | null;
  tags?: string[] | null;
  projectId?: string | null;
}

/** The signed-in actor, their organizations, and what they may do in the selected one. */
export interface CurrentUser {
  user: User;
  organizations: Membership[];
  organizationId: string | null;
  role: string | null;
  permissions: string[];
}

/** One virtual device offered by a node. */
export interface Device {
  avdName: string;
  nodeId: string;
  nodeName: string;
  /** Available, InUse, Reserved or Unavailable. */
  state: string;
  nodeStatus: string;
  appiumAvailable: boolean;
  /** The session using it, if the caller may see it. */
  sessionId: string | null;
  reservedUntil: string | null;
}

export interface DiagnosticCheck {
  /** Stable, for scripts and documentation, e.g. `node.disk`. */
  id: string;
  area: string;
  /** What was checked: a node's name, or null for the installation. */
  subject: string | null;
  status: string;
  summary: string;
  /** What to do about it. Null when there is nothing to do. */
  action?: string | null;
}

export interface Diagnostics {
  /** The worst status of all checks. */
  status: string;
  version: string;
  checkedAt: string;
  checks: DiagnosticCheck[];
}

/** A browser offered in the catalogue. */
export interface Environment {
  id: string;
  displayName: string;
  browser: string;
  browserVersion: string;
  image: string;
  modes: string[];
  vnc: boolean;
  webDriver: boolean;
  cpu: number;
  memoryMb: number;
  requiredCapabilities: string[];
  available: boolean;
  compatibleNodes: number;
  engine?: string;
}

/** What the operator sees of an extension. */
export interface Extension {
  id: string;
  version: string | null;
  /** Active, or Rejected with the reasons in Problems. */
  status: string;
  description: string | null;
  problems: string[];
  environments: string[];
  templates: string[];
  webhooks: string[];
}

export interface ForgotPasswordRequest {
  email: string;
}

export interface ImportResultsResponse {
  report: TestReport;
  /** The same file was imported before; nothing was added. */
  alreadyImported: boolean;
}

export interface Invitation {
  id: string;
  email: string;
  role: string;
  status: string;
  createdAt: string;
  expiresAt: string;
}

/** Enough for the invited person to decide, shown only to holders of the invitation link. */
export interface InvitationPreview {
  organizationName: string;
  email: string;
  role: string;
  expiresAt: string;
  hasAccount: boolean;
}

/** An invitation token, sent in the body so that it never appears in a URL or log. */
export interface InvitationTokenRequest {
  token: string;
}

export interface LoginRequest {
  email: string;
  password: string;
}

export interface Member {
  userId: string;
  email: string;
  displayName: string;
  role: string;
  status: string;
  joinedAt: string;
  lastLoginAt: string | null;
  projectIds: string[];
}

export interface Membership {
  organizationId: string;
  name: string;
  role: string;
}

/** Read model of a node for the dashboard and API consumers. */
export interface Node {
  id: string;
  name: string;
  status: string;
  operatingSystem: string;
  architecture: string;
  agentVersion: string;
  cpuCount: number;
  memoryMb: number;
  capabilities: string[];
  registeredAt: string;
  lastHeartbeatAt: string;
  cpuPercent?: number | null;
  memoryUsedMb?: number | null;
  diskFreeMb?: number | null;
  activeSessions?: number;
  reservedCpu?: number;
  reservedMemoryMb?: number;
  maxSessions?: number | null;
  isShared?: boolean;
  secretRotatedAt?: string | null;
  rotationPending?: boolean;
  /** How the control plane reaches the node: PinnedTls, Tls or Http. Null without a session gateway. */
  transport?: string | null;
}

export interface Organization {
  id: string;
  name: string;
  maxConcurrentSessions: number | null;
  retentionDays: number | null;
  warmPool: string[];
  createdAt: string;
}

export interface Overview {
  runningSessions: number;
  queuedSessions: number;
  startingSessions: number;
  failedLast24Hours: number;
  finishedLast24Hours: number;
  medianStartupSeconds: number | null;
  onlineNodes: number;
  totalNodes: number;
  totalCpu: number;
  reservedCpu: number;
  totalMemoryMb: number;
  reservedMemoryMb: number;
  devicesAvailable: number;
  devicesTotal: number;
  runningTestRuns: number;
}

/** Shown once. The code works for one agent. */
export interface PairingCode {
  code: string;
  expiresAt: string;
}

export interface Project {
  id: string;
  name: string;
  description: string | null;
  maxConcurrentSessions: number | null;
  createdAt: string;
  archivedAt: string | null;
}

export interface RefreshRequest {
  /** For clients without cookies. Browsers send it as a cookie. */
  refreshToken?: string | null;
}

export interface RegisterRequest {
  email: string;
  password: string;
  displayName: string;
  /** Needed only for the first account of an installation. */
  setupToken?: string | null;
  /** Needed when registration is by invitation. */
  invitationToken?: string | null;
  /** Names the organization created for the account when it joins by itself. */
  organizationName?: string | null;
}

export interface Reservation {
  id: string;
  projectId: string;
  createdBy: string;
  nodeId: string;
  avdName: string | null;
  startsAt: string;
  endsAt: string;
  note: string | null;
  /** Upcoming, Active, Ended or Cancelled. */
  status: string;
  createdAt: string;
}

export interface ResetPasswordRequest {
  token: string;
  newPassword: string;
}

export interface SaveProjectRequest {
  name: string;
  description?: string | null;
  maxConcurrentSessions?: number | null;
  archived?: boolean;
}

/**
 * A named, versioned way to start a session. Saving again under the same name adds a version; versions never
 * change, so `checkout@3` always means the same thing.
 */
export interface SaveTemplateRequest {
  /** An environment from the catalogue, or `android`. */
  environmentId: string;
  description?: string | null;
  /** The emulator image, for Android templates. */
  avdName?: string | null;
  mode?: string | null;
  timeoutMinutes?: number | null;
  cpu?: number | null;
  memoryMb?: number | null;
  recordVideo?: boolean;
  captureNetwork?: boolean;
  networkProfile?: string | null;
  settings?: SessionSettings | null;
}

/** Contains a secret. Shown once, to the person who created it. */
export interface SecretLink {
  url: string;
  expiresAt: string;
  emailed: boolean;
}

/**
 * What the session ran with, kept to start a comparable one later. The same image, settings and resources make a
 * run comparable, not identical: page content, timing and the host's load still differ.
 */
export interface SessionConfiguration {
  /** The container image, including its version. Null for Android. */
  image: string | null;
  timeoutMinutes: number;
  /** The template and version it was started from, e.g. `checkout@3`. */
  template: string | null;
  settings: SessionSettings | null;
  /** The version of the node agent that started it. */
  agentVersion: string | null;
  /** Operating system and architecture of that node. */
  nodeSystem: string | null;
}

/** How to watch a running session. The ticket expires after a few minutes. */
export interface SessionConnection {
  viewerPath: string;
  viewerPassword: string;
  expiresAt: string;
}

export interface Session {
  id: string;
  environmentId: string;
  browser: string;
  browserVersion: string;
  mode: string;
  state: string;
  nodeId: string | null;
  nodeName: string | null;
  cpu: number;
  memoryMb: number;
  createdAt: string;
  expiresAt: string;
  readyAt: string | null;
  endedAt: string | null;
  cleanupState: string;
  failureReason: string | null;
  engine?: string;
  recordVideo?: boolean;
  testRunId?: string | null;
  testName?: string | null;
  tags?: string[] | null;
  android?: AndroidSessionInfo | null;
  projectId?: string | null;
  ownerUserId?: string | null;
  isWarm?: boolean;
  captureNetwork?: boolean;
  networkProfile?: string | null;
  canControl?: boolean;
  configuration?: SessionConfiguration | null;
}

export interface SessionEvent {
  at: string;
  type: string;
  message: string;
}

/** How a session's browser is set up, apart from its version and resources. Every value is optional. */
export interface SessionSettings {
  /** Pixels. Selenium environments only; Playwright tests set their own viewport. */
  screenWidth?: number | null;
  /** Pixels. */
  screenHeight?: number | null;
  /** Language tag such as `de-DE`. Chrome and Edge with WebDriver only. */
  locale?: string | null;
  /** IANA name such as `Europe/Berlin`. */
  timeZone?: string | null;
  /** Display variables of the browser image: `SE_SCREEN_DEPTH` and `SE_SCREEN_DPI`. */
  variables?: Record<string, string> | null;
}

export interface SetMemberProjectsRequest {
  projectIds: string[];
}

export interface SetNetworkProfileRequest {
  /** A name from NetworkProfiles, or null for the real connection. */
  profile: string | null;
}

export interface SetUserStatusRequest {
  status: string;
}

/**
 * Tokens are included only for clients that ask for them with `?tokens=true`. Browsers receive HttpOnly cookies
 * and see only the times.
 */
export interface SignInResponse {
  user: User;
  accessExpiresAt: string;
  refreshExpiresAt: string;
  accessToken?: string | null;
  refreshToken?: string | null;
}

export interface SystemInfo {
  name: string;
  version: string;
  environment: string;
  serverTime: string;
}

export interface Template {
  name: string;
  version: number;
  /** "organization", or "extension:&lt;id&gt;" for read-only templates of the installation. */
  source: string;
  definition: SaveTemplateRequest;
  createdAt: string | null;
  createdBy: string | null;
}

export interface TestComparisonItem {
  suite: string;
  name: string;
  /** Null if the test was not in the base run. */
  baseOutcome: string | null;
  /** Null if the test was not in the head run. */
  headOutcome: string | null;
  baseDurationMs: number | null;
  headDurationMs: number | null;
  category: string | null;
  message: string | null;
  sessionId: string | null;
}

export interface TestReport {
  id: string;
  format: string;
  fileName: string | null;
  importedAt: string;
  counts: TestResultCounts;
}

/** Counts from imported reports. A run without any import has none: CrossLab never guesses them. */
export interface TestResultCounts {
  total: number;
  passed: number;
  failed: number;
  skipped: number;
  other: number;
  durationMs: number;
}

export interface TestResult {
  id: string;
  suite: string;
  name: string;
  /** Passed, Failed, Skipped or Other (for example inconclusive or not run), as the report says. */
  outcome: string;
  durationMs: number | null;
  /** For failures: a guess from the error text, to group them. See the documentation. */
  category: string | null;
  message: string | null;
  details: string | null;
  /** The session the test used, if the report names it or exactly one session has the test's name. */
  sessionId: string | null;
}

export interface TestResultPage {
  total: number;
  items: TestResult[];
}

/** What changed between two runs that both have imported results. */
export interface TestRunComparison {
  base: TestRun;
  head: TestRun;
  newFailures: TestComparisonItem[];
  stillFailing: TestComparisonItem[];
  fixed: TestComparisonItem[];
  added: TestComparisonItem[];
  removed: TestComparisonItem[];
  unchanged: number;
}

export interface TestRunDetail {
  run: TestRun;
  sessions: Session[];
  reports?: TestReport[] | null;
}

export interface TestRun {
  id: string;
  name: string;
  branch: string | null;
  commitSha: string | null;
  externalId: string | null;
  tags: string[];
  status: string;
  summary: string | null;
  startedAt: string;
  endedAt: string | null;
  totalSessions: number;
  completedSessions: number;
  failedSessions: number;
  activeSessions: number;
  projectId?: string | null;
  results?: TestResultCounts | null;
}

export interface TransferOwnershipRequest {
  userId: string;
}

export interface UpdateNodeRequest {
  /** Null leaves CPU and memory as the only limits. */
  maxSessions?: number | null;
  /** Lets other organizations run sessions here. Only an administrator of the installation may change it. */
  isShared?: boolean | null;
}

export interface UpdateOrganizationRequest {
  name: string;
  maxConcurrentSessions?: number | null;
  retentionDays?: number | null;
  warmPool?: string[] | null;
}

export interface UpdateProfileRequest {
  displayName?: string | null;
  defaultOrganizationId?: string | null;
}

export interface User {
  id: string;
  email: string;
  displayName: string;
  status: string;
  isPlatformAdmin: boolean;
  createdAt: string;
  lastLoginAt: string | null;
}
