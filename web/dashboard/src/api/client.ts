import type {
  AndroidAppActionResultDto,
  AndroidAppInfoDto,
  AndroidAppInstallResultDto,
  AndroidDeviceInfoDto,
  AndroidDeviceSettingsRequest,
  AndroidDeviceSettingsResultDto,
  AndroidStreamConnectionDto,
  AndroidRecordingStatusDto,
  ArtifactDto,
  CompleteTestRunRequest,
  CreateSessionRequest,
  CreateSessionResponse,
  CreateTestRunRequest,
  EnvironmentDto,
  HealthReport,
  NodeDto,
  SessionConnectionDto,
  SessionDto,
  SessionEventDto,
  SystemInfoDto,
  TestRunDetailDto,
  TestRunDto,
} from './types'

import { request, withOrganization } from './http'

async function getJson<T>(path: string, signal?: AbortSignal): Promise<T> {
  const response = await request(path, { signal })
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

async function postJson<T>(path: string, body?: unknown, signal?: AbortSignal): Promise<T> {
  return sendJson<T>('POST', path, body, signal)
}

async function sendJson<T>(method: string, path: string, body?: unknown, signal?: AbortSignal): Promise<T> {
  const response = await request(path, {
    method,
    signal,
    headers: body ? { 'Content-Type': 'application/json' } : {},
    body: body ? JSON.stringify(body) : undefined,
  })
  const data: unknown = await response.json().catch(() => null)
  if (!response.ok) throw new Error(describeProblem(response.status, data))
  return data as T
}

async function deleteJson<T>(path: string): Promise<T> {
  const response = await request(path, { method: 'DELETE' })
  const data: unknown = await response.json().catch(() => null)
  if (!response.ok) throw new Error(describeProblem(response.status, data))
  return data as T
}

async function postFile<T>(path: string, file: File): Promise<T> {
  const form = new FormData()
  form.append('file', file)
  const response = await request(path, { method: 'POST', body: form })
  const data: unknown = await response.json().catch(() => null)
  if (!response.ok) throw new Error(describeProblem(response.status, data))
  return data as T
}

const sessionPath = (id: string) => `/api/v1/sessions/${encodeURIComponent(id)}`
const nodePath = (id: string) => `/api/v1/nodes/${encodeURIComponent(id)}`
const runPath = (id: string) => `/api/v1/runs/${encodeURIComponent(id)}`

export interface SessionFilters {
  state?: string
  browser?: string
  engine?: string
  testRunId?: string
}

function buildQuery(filters?: SessionFilters): string {
  if (!filters) return ''
  const params = new URLSearchParams()
  if (filters.state) params.set('state', filters.state)
  if (filters.browser) params.set('browser', filters.browser)
  if (filters.engine) params.set('engine', filters.engine)
  if (filters.testRunId) params.set('testRunId', filters.testRunId)
  const q = params.toString()
  return q ? `?${q}` : ''
}

export const api = {
  systemInfo: (signal?: AbortSignal) => getJson<SystemInfoDto>('/api/v1/system/info', signal),
  readiness: (signal?: AbortSignal) => getJson<HealthReport>('/health/ready', signal),
  nodes: (signal?: AbortSignal) => getJson<NodeDto[]>('/api/v1/nodes', signal),
  drainNode: (id: string) => postJson<NodeDto>(`${nodePath(id)}/drain`),
  undrainNode: (id: string) => postJson<NodeDto>(`${nodePath(id)}/undrain`),
  environments: (signal?: AbortSignal) => getJson<EnvironmentDto[]>('/api/v1/environments', signal),
  sessions: (signal?: AbortSignal, filters?: SessionFilters) =>
    getJson<SessionDto[]>(`/api/v1/sessions${buildQuery(filters)}`, signal),
  session: (id: string, signal?: AbortSignal) => getJson<SessionDto>(sessionPath(id), signal),
  sessionEvents: (id: string, signal?: AbortSignal) => getJson<SessionEventDto[]>(`${sessionPath(id)}/events`, signal),
  artifacts: (id: string, signal?: AbortSignal) => getJson<ArtifactDto[]>(`${sessionPath(id)}/artifacts`, signal),
  connection: (id: string, signal?: AbortSignal) => getJson<SessionConnectionDto>(`${sessionPath(id)}/connection`, signal),
  createSession: (request: CreateSessionRequest) => postJson<CreateSessionResponse>('/api/v1/sessions', request),
  stopSession: (id: string) => postJson<SessionDto>(`${sessionPath(id)}/stop`),
  screenshot: (id: string) => postJson<ArtifactDto>(`${sessionPath(id)}/screenshots`),
  installAndroidApk: (id: string, file: File) =>
    postFile<AndroidAppInstallResultDto>(`${sessionPath(id)}/android/apps`, file),
  launchAndroidApp: (id: string, packageName: string, activity?: string) =>
    postJson<AndroidAppActionResultDto>(`${sessionPath(id)}/android/apps/launch`, {
      packageName,
      ...(activity ? { activity } : {}),
    }),
  terminateAndroidApp: (id: string, packageName: string) =>
    postJson<AndroidAppActionResultDto>(`${sessionPath(id)}/android/apps/terminate`, { packageName }),
  inspectAndroidApp: (id: string, packageName: string, signal?: AbortSignal) =>
    getJson<AndroidAppInfoDto>(`${sessionPath(id)}/android/apps/${encodeURIComponent(packageName)}`, signal),
  uninstallAndroidApp: (id: string, packageName: string) =>
    deleteJson<AndroidAppActionResultDto>(`${sessionPath(id)}/android/apps/${encodeURIComponent(packageName)}`),
  captureAndroidLogcat: (id: string) => postJson<ArtifactDto>(`${sessionPath(id)}/android/logcat`),
  androidRecordingStatus: (id: string, signal?: AbortSignal) =>
    getJson<AndroidRecordingStatusDto>(`${sessionPath(id)}/android/recording`, signal),
  startAndroidRecording: (id: string, maxDurationSeconds?: number) =>
    postJson<AndroidRecordingStatusDto>(`${sessionPath(id)}/android/recording/start`, { maxDurationSeconds }),
  androidStream: (id: string, pngOnly: boolean, signal?: AbortSignal) =>
    postJson<AndroidStreamConnectionDto>(`${sessionPath(id)}/android/stream${pngOnly ? '?pngOnly=true' : ''}`, undefined, signal),
  androidDevice: (id: string, signal?: AbortSignal) => getJson<AndroidDeviceInfoDto>(`${sessionPath(id)}/android/device`, signal),
  changeAndroidDevice: (id: string, request: AndroidDeviceSettingsRequest) =>
    sendJson<AndroidDeviceSettingsResultDto>('PUT', `${sessionPath(id)}/android/device`, request),
  saveAndroidUi: (id: string) => postJson<ArtifactDto>(`${sessionPath(id)}/android/ui`),
  stopAndroidRecording: (id: string) => postJson<ArtifactDto>(`${sessionPath(id)}/android/recording/stop`),
  runs: (signal?: AbortSignal) => getJson<TestRunDto[]>('/api/v1/runs', signal),
  run: (id: string, signal?: AbortSignal) => getJson<TestRunDetailDto>(runPath(id), signal),
  createRun: (request: CreateTestRunRequest) => postJson<TestRunDto>('/api/v1/runs', request),
  completeRun: (id: string, request?: CompleteTestRunRequest) =>
    postJson<TestRunDto>(`${runPath(id)}/complete`, request),
  artifactUrl: (sessionId: string, artifactId: string) =>
    withOrganization(`${sessionPath(sessionId)}/artifacts/${encodeURIComponent(artifactId)}`),
}
