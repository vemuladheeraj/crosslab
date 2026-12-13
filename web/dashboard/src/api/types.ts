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
}

export interface CreateSessionRequest {
  environmentId: string
  mode: SessionMode
  timeoutMinutes?: number
  cpu?: number
  memoryMb?: number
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
}

export interface CreateSessionResponse {
  session: SessionDto
  accessToken: string
  webDriverUrl: string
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
  kind: 'Screenshot' | 'BrowserLog' | 'ContainerLog' | 'Metadata'
  fileName: string
  contentType: string
  sizeBytes: number
  sha256: string
  createdAt: string
}
