// Mirrors CrossLab.Contracts. Keep in sync with src/ControlPlane/CrossLab.Contracts.

export type NodeStatus = 'Online' | 'Offline' | 'Draining' | 'Maintenance' | 'Revoked'

export interface NodeDto {
  id: string
  name: string
  status: NodeStatus
  operatingSystem: string
  architecture: string
  agentVersion: string
  cpuCount: number
  memoryMb: number
  capabilities: string[]
  registeredAt: string
  lastHeartbeatAt: string
  cpuPercent?: number | null
  memoryUsedMb?: number | null
  diskFreeMb?: number | null
  activeSessions?: number
  reservedCpu?: number
  reservedMemoryMb?: number
  maxSessions?: number | null
  isShared?: boolean
  secretRotatedAt?: string | null
  rotationPending?: boolean
  /** How the control plane reaches the node. Null without a session gateway. */
  transport?: 'PinnedTls' | 'Tls' | 'Http' | null
}

export interface PairingCodeDto {
  code: string
  expiresAt: string
}

export interface UpdateNodeRequest {
  maxSessions?: number | null
  isShared?: boolean | null
}

export interface SystemInfoDto {
  name: string
  version: string
  environment: string
  serverTime: string
}

export interface HealthReport {
  status: 'Healthy' | 'Degraded' | 'Unhealthy'
  durationMs: number
  checks: Record<string, { status: string; durationMs: number }>
}

export type SessionState =
  | 'Requested'
  | 'Queued'
  | 'Allocating'
  | 'Starting'
  | 'Ready'
  | 'Running'
  | 'Stopping'
  | 'CollectingEvidence'
  | 'Completed'
  | 'AllocationFailed'
  | 'StartupFailed'
  | 'ExecutionFailed'
  | 'TimedOut'
  | 'Cancelled'

export type SessionMode = 'Manual' | 'Automated'

export type SessionEngine = 'Selenium' | 'Playwright' | 'Android'

export interface EnvironmentDto {
  id: string
  displayName: string
  browser: string
  browserVersion: string
  image: string
  modes: SessionMode[]
  vnc: boolean
  webDriver: boolean
  cpu: number
  memoryMb: number
  requiredCapabilities: string[]
  available: boolean
  compatibleNodes: number
  engine: SessionEngine
}

/** How a browser is set up. Every value is optional; the server says which environments support which. */
export interface SessionSettings {
  screenWidth?: number | null
  screenHeight?: number | null
  locale?: string | null
  timeZone?: string | null
  variables?: Record<string, string> | null
}

/** What a session ran with, kept to start a comparable one later. */
export interface SessionConfigurationDto {
  image: string | null
  timeoutMinutes: number
  template: string | null
  settings: SessionSettings | null
  agentVersion: string | null
  nodeSystem: string | null
}

export interface CreateSessionRequest {
  /** Not needed with a template. */
  environmentId?: string
  mode?: SessionMode
  timeoutMinutes?: number
  cpu?: number
  memoryMb?: number
  recordVideo?: boolean
  testRunId?: string
  testName?: string
  tags?: string[]
  /** Required with environmentId "android". */
  avdName?: string
  projectId?: string
  captureNetwork?: boolean
  networkProfile?: string
  /** `name` or `name@version`. */
  template?: string
  settings?: SessionSettings
}

export interface AndroidSessionInfo {
  avdName: string
  emulatorInstanceId: string | null
  adbSerial: string | null
  appiumSessionId?: string | null
  appiumState?: string | null
}

export interface SessionDto {
  id: string
  environmentId: string
  browser: string
  browserVersion: string
  mode: SessionMode
  state: SessionState
  nodeId: string | null
  nodeName: string | null
  cpu: number
  memoryMb: number
  createdAt: string
  expiresAt: string
  readyAt: string | null
  endedAt: string | null
  cleanupState: 'NotRequired' | 'Pending' | 'Done'
  failureReason: string | null
  engine: SessionEngine
  recordVideo: boolean
  testRunId: string | null
  testName: string | null
  tags: string[]
  /** Only present for Android sessions. */
  android?: AndroidSessionInfo
  projectId: string | null
  ownerUserId: string | null
  isWarm: boolean
  captureNetwork: boolean
  networkProfile: string | null
  /** Whether the signed-in caller may stop, drive or change this session. */
  canControl: boolean
  configuration?: SessionConfigurationDto | null
}

export interface CreateSessionResponse {
  session: SessionDto
  accessToken: string
  webDriverUrl: string
  playwrightUrl: string | null
}

export interface SessionConnectionDto {
  viewerPath: string
  viewerPassword: string
  expiresAt: string
}

export interface SessionEventDto {
  at: string
  type: string
  message: string
}

export type ArtifactKind =
  | 'Screenshot'
  | 'BrowserLog'
  | 'ContainerLog'
  | 'Metadata'
  | 'Video'
  | 'PlaywrightTrace'
  | 'Logcat'
  | 'NetworkLog'
  | 'UiHierarchy'
  | 'Download'

export interface ArtifactDto {
  id: string
  kind: ArtifactKind
  fileName: string
  contentType: string
  sizeBytes: number
  sha256: string
  createdAt: string
}

export interface AndroidAppInfoDto {
  packageName: string
  installed: boolean
  versionName: string | null
  versionCode: string | null
  apkPath: string | null
}

export interface AndroidAppInstallResultDto {
  installed: boolean
  packageName: string | null
  versionName: string | null
  versionCode: string | null
  sha256: string
  sizeBytes: number
  message: string | null
}

export interface AndroidAppActionResultDto {
  succeeded: boolean
  packageName: string
  message: string
}

export interface AndroidRecordingStatusDto {
  recording: boolean
  state: string | null
  fileName: string | null
  startedAt: string | null
}

export type TestRunStatus = 'Running' | 'Completed' | 'Failed' | 'Aborted'

export interface CreateTestRunRequest {
  name: string
  branch?: string
  commitSha?: string
  externalId?: string
  tags?: string[]
  projectId?: string
}

export interface CompleteTestRunRequest {
  status?: Exclude<TestRunStatus, 'Running'>
  summary?: string
}

export interface TestRunDto {
  id: string
  name: string
  branch: string | null
  commitSha: string | null
  externalId: string | null
  tags: string[]
  status: TestRunStatus
  summary: string | null
  startedAt: string
  endedAt: string | null
  totalSessions: number
  completedSessions: number
  failedSessions: number
  activeSessions: number
  projectId?: string | null
  /** Null until a report was imported. CrossLab never guesses results. */
  results?: TestResultCountsDto | null
}

export interface TestRunDetailDto {
  run: TestRunDto
  sessions: SessionDto[]
  reports?: TestReportDto[] | null
}

export type TestOutcome = 'Passed' | 'Failed' | 'Skipped' | 'Other'

export interface TestResultCountsDto {
  total: number
  passed: number
  failed: number
  skipped: number
  other: number
  durationMs: number
}

export interface TestResultDto {
  id: string
  suite: string
  name: string
  outcome: TestOutcome
  durationMs: number | null
  category: string | null
  message: string | null
  details: string | null
  sessionId: string | null
}

export interface TestReportDto {
  id: string
  format: string
  fileName: string | null
  importedAt: string
  counts: TestResultCountsDto
}

export interface ImportResultsResponse {
  report: TestReportDto
  alreadyImported: boolean
}

export interface TestResultPageDto {
  total: number
  items: TestResultDto[]
}

export interface TestComparisonItemDto {
  suite: string
  name: string
  baseOutcome: TestOutcome | null
  headOutcome: TestOutcome | null
  baseDurationMs: number | null
  headDurationMs: number | null
  category: string | null
  message: string | null
  sessionId: string | null
}

export interface TestRunComparisonDto {
  base: TestRunDto
  head: TestRunDto
  newFailures: TestComparisonItemDto[]
  stillFailing: TestComparisonItemDto[]
  fixed: TestComparisonItemDto[]
  added: TestComparisonItemDto[]
  removed: TestComparisonItemDto[]
  unchanged: number
}

export interface SaveTemplateRequest {
  environmentId: string
  description?: string | null
  avdName?: string | null
  mode?: string | null
  timeoutMinutes?: number | null
  cpu?: number | null
  memoryMb?: number | null
  recordVideo?: boolean
  captureNetwork?: boolean
  networkProfile?: string | null
  settings?: SessionSettings | null
}

export interface TemplateDto {
  name: string
  version: number
  /** "organization", or "extension:<id>" for read-only templates of the installation. */
  source: string
  definition: SaveTemplateRequest
  createdAt: string | null
  createdBy: string | null
}

export type DiagnosticStatus = 'ok' | 'warning' | 'error' | 'off'

export interface DiagnosticCheckDto {
  id: string
  area: string
  subject: string | null
  status: DiagnosticStatus
  summary: string
  action: string | null
}

export interface DiagnosticsDto {
  status: DiagnosticStatus
  version: string
  checkedAt: string
  checks: DiagnosticCheckDto[]
}

export interface AndroidStreamConnectionDto {
  url: string
  /** `control` or `view`. The server enforces it. */
  mode: string
  expiresAt: string
}

export interface AndroidDeviceInfoDto {
  model: string | null
  androidVersion: string | null
  apiLevel: string | null
  abi: string | null
  width: number
  height: number
  density: number
  rotation: number
  isTelevision: boolean
  airplaneMode: boolean
  timeZone: string | null
  locale: string | null
  batteryPercent: number | null
  focusedApp: string | null
  installedApps: string[]
}

export interface AndroidDeviceSettingsRequest {
  rotation?: number
  networkProfile?: string
  latitude?: number
  longitude?: number
  timeZone?: string
  locale?: string
  packageName?: string
}

export interface AndroidDeviceSettingsResultDto {
  succeeded: boolean
  message: string
}

// Identity and organizations (CrossLab.Contracts.Identity)

export interface UserDto {
  id: string
  email: string
  displayName: string
  status: string
  isPlatformAdmin: boolean
  createdAt: string
  lastLoginAt: string | null
}

export interface MembershipDto {
  organizationId: string
  name: string
  role: string
}

export interface CurrentUserDto {
  user: UserDto
  organizations: MembershipDto[]
  organizationId: string | null
  role: string | null
  permissions: string[]
}

export interface AuthStatusDto {
  setupRequired: boolean
  registration: string
  minPasswordLength: number
}

export interface RegisterRequest {
  email: string
  password: string
  displayName: string
  setupToken?: string
  invitationToken?: string
  organizationName?: string
}

export interface SignInResponse {
  user: UserDto
  accessExpiresAt: string
  refreshExpiresAt: string
}

export interface AuthSessionDto {
  id: string
  client: string | null
  ipAddress: string | null
  createdAt: string
  lastUsedAt: string
  expiresAt: string
  isCurrent: boolean
}

export interface SecretLinkDto {
  url: string
  expiresAt: string
  emailed: boolean
}

export interface OrganizationDto {
  id: string
  name: string
  maxConcurrentSessions: number | null
  retentionDays: number | null
  warmPool: string[]
  createdAt: string
}

export interface UpdateOrganizationRequest {
  name: string
  maxConcurrentSessions?: number | null
  retentionDays?: number | null
  warmPool?: string[]
}

export interface MemberDto {
  userId: string
  email: string
  displayName: string
  role: string
  status: string
  joinedAt: string
  lastLoginAt: string | null
  projectIds: string[]
}

export interface InvitationDto {
  id: string
  email: string
  role: string
  status: string
  createdAt: string
  expiresAt: string
}

export interface CreateInvitationResponse {
  invitation: InvitationDto
  link: SecretLinkDto
}

export interface InvitationPreviewDto {
  organizationName: string
  email: string
  role: string
  expiresAt: string
  hasAccount: boolean
}

export interface ProjectDto {
  id: string
  name: string
  description: string | null
  maxConcurrentSessions: number | null
  createdAt: string
  archivedAt: string | null
}

export interface SaveProjectRequest {
  name: string
  description?: string | null
  maxConcurrentSessions?: number | null
  archived?: boolean
}

export interface ApiKeyDto {
  id: string
  name: string
  prefix: string
  scopes: string[]
  projectId: string | null
  createdBy: string
  createdAt: string
  expiresAt: string | null
  lastUsedAt: string | null
  status: string
}

export interface CreateApiKeyRequest {
  name: string
  scopes: string[]
  projectId?: string | null
  expiresInDays?: number | null
}

export interface CreateApiKeyResponse {
  apiKey: ApiKeyDto
  key: string
}

export interface AuditEventDto {
  id: string
  at: string
  actor: string
  viaApiKey: boolean
  action: string
  targetType: string | null
  targetId: string | null
  detail: string | null
  ipAddress: string | null
}

// Operations (CrossLab.Contracts.Operations)

export interface CreateReservationRequest {
  nodeId: string
  startsAt: string
  endsAt: string
  avdName?: string | null
  projectId?: string | null
  note?: string | null
}

export interface ReservationDto {
  id: string
  projectId: string
  createdBy: string
  nodeId: string
  avdName: string | null
  startsAt: string
  endsAt: string
  note: string | null
  status: string
  createdAt: string
}

export interface DeviceDto {
  avdName: string
  nodeId: string
  nodeName: string
  state: string
  nodeStatus: string
  appiumAvailable: boolean
  sessionId: string | null
  reservedUntil: string | null
}

export interface OverviewDto {
  runningSessions: number
  queuedSessions: number
  startingSessions: number
  failedLast24Hours: number
  finishedLast24Hours: number
  medianStartupSeconds: number | null
  onlineNodes: number
  totalNodes: number
  totalCpu: number
  reservedCpu: number
  totalMemoryMb: number
  reservedMemoryMb: number
  devicesAvailable: number
  devicesTotal: number
  runningTestRuns: number
}

export interface ArtifactListItemDto {
  artifact: ArtifactDto
  sessionId: string
  environmentId: string
  testName: string | null
  projectId: string | null
}
