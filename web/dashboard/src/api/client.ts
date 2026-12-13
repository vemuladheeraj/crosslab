import type {
  ArtifactDto,
  CreateSessionRequest,
  CreateSessionResponse,
  EnvironmentDto,
  HealthReport,
  NodeDto,
  SessionConnectionDto,
  SessionDto,
  SessionEventDto,
  SystemInfoDto,
} from './types'

async function getJson<T>(path: string, signal?: AbortSignal): Promise<T> {
  const response = await fetch(path, { signal, headers: { Accept: 'application/json' } })
  // /health/ready returns 503 with a JSON body when unhealthy; still parse it.
  if (!response.ok && !path.startsWith('/health')) {
    throw new Error(`${response.status} ${response.statusText} from ${path}`)
  }
  return (await response.json()) as T
}

/** Turns an ASP.NET problem response into one readable sentence. */
export function describeProblem(status: number, body: unknown): string {
  const problem = body as { detail?: string; title?: string; errors?: Record<string, string[]> } | null
  const fields = Object.values(problem?.errors ?? {}).flat()
  return fields.join(' ') || problem?.detail || problem?.title || `Request failed (${status})`
}

async function postJson<T>(path: string, body?: unknown): Promise<T> {
  const response = await fetch(path, {
    method: 'POST',
    headers: { Accept: 'application/json', ...(body ? { 'Content-Type': 'application/json' } : {}) },
    body: body ? JSON.stringify(body) : undefined,
  })
  const data: unknown = await response.json().catch(() => null)
  if (!response.ok) throw new Error(describeProblem(response.status, data))
  return data as T
}

const sessionPath = (id: string) => `/api/v1/sessions/${encodeURIComponent(id)}`

export const api = {
  systemInfo: (signal?: AbortSignal) => getJson<SystemInfoDto>('/api/v1/system/info', signal),
  readiness: (signal?: AbortSignal) => getJson<HealthReport>('/health/ready', signal),
  nodes: (signal?: AbortSignal) => getJson<NodeDto[]>('/api/v1/nodes', signal),
  environments: (signal?: AbortSignal) => getJson<EnvironmentDto[]>('/api/v1/environments', signal),
  sessions: (signal?: AbortSignal) => getJson<SessionDto[]>('/api/v1/sessions', signal),
  session: (id: string, signal?: AbortSignal) => getJson<SessionDto>(sessionPath(id), signal),
  sessionEvents: (id: string, signal?: AbortSignal) => getJson<SessionEventDto[]>(`${sessionPath(id)}/events`, signal),
  artifacts: (id: string, signal?: AbortSignal) => getJson<ArtifactDto[]>(`${sessionPath(id)}/artifacts`, signal),
  connection: (id: string, signal?: AbortSignal) => getJson<SessionConnectionDto>(`${sessionPath(id)}/connection`, signal),
  createSession: (request: CreateSessionRequest) => postJson<CreateSessionResponse>('/api/v1/sessions', request),
  stopSession: (id: string) => postJson<SessionDto>(`${sessionPath(id)}/stop`),
  screenshot: (id: string) => postJson<ArtifactDto>(`${sessionPath(id)}/screenshots`),
  artifactUrl: (sessionId: string, artifactId: string) =>
    `${sessionPath(sessionId)}/artifacts/${encodeURIComponent(artifactId)}`,
}
