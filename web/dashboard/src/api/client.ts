import type { HealthReport, NodeDto, SystemInfoDto } from './types'

async function getJson<T>(path: string, signal?: AbortSignal): Promise<T> {
  const response = await fetch(path, { signal, headers: { Accept: 'application/json' } })
  // /health/ready returns 503 with a JSON body when unhealthy; still parse it.
  if (!response.ok && !path.startsWith('/health')) {
    throw new Error(`${response.status} ${response.statusText} from ${path}`)
  }
  return (await response.json()) as T
}

export const api = {
  systemInfo: (signal?: AbortSignal) => getJson<SystemInfoDto>('/api/v1/system/info', signal),
  readiness: (signal?: AbortSignal) => getJson<HealthReport>('/health/ready', signal),
  nodes: (signal?: AbortSignal) => getJson<NodeDto[]>('/api/v1/nodes', signal),
}
