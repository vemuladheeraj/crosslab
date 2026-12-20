// Mirrors CrossLab.Contracts. Keep in sync with src/ControlPlane/CrossLab.Contracts.

export type NodeStatus = 'Online' | 'Offline' | 'Draining'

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

export interface CreateSessionRequest {
  environmentId: string
  mode: SessionMode
  timeoutMinutes?: number
  cpu?: number
  memoryMb?: number
  recordVideo?: boolean
  testRunId?: string
  testName?: string
  tags?: string[]
  /** Required with environmentId "android". */
  avdName?: string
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

export interface ArtifactDto {
  id: string
  kind: 'Screenshot' | 'BrowserLog' | 'ContainerLog' | 'Metadata' | 'Video' | 'PlaywrightTrace' | 'Logcat'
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
}

export interface TestRunDetailDto {
  run: TestRunDto
  sessions: SessionDto[]
}
