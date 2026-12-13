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
