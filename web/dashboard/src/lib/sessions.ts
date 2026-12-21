import type { SessionDto, SessionState } from '../api/types'
import { browserName } from './labels'

const FAILED: SessionState[] = ['AllocationFailed', 'StartupFailed', 'ExecutionFailed', 'TimedOut']
const ENDED: SessionState[] = [...FAILED, 'Completed', 'Cancelled']
const PENDING: SessionState[] = ['Requested', 'Queued', 'Allocating', 'Starting']

export const isFailed = (state: SessionState) => FAILED.includes(state)
export const isEnded = (state: SessionState) => ENDED.includes(state)
export const isPending = (state: SessionState) => PENDING.includes(state)
export const isLive = (state: SessionState) => state === 'Ready' || state === 'Running'
export const canStop = (state: SessionState) => isPending(state) || isLive(state)

export const sessionTitle = (session: SessionDto) =>
  session.android ? `Android · ${session.android.avdName}` : `${browserName(session.browser)} ${session.browserVersion}`

/** The test's name when it has one, otherwise the browser or device. */
export const sessionName = (session: SessionDto) => session.testName || sessionTitle(session)

export function countSessions(sessions: SessionDto[]) {
  return {
    active: sessions.filter((s) => !isEnded(s.state) && s.state !== 'Queued').length,
    queued: sessions.filter((s) => s.state === 'Queued').length,
    failed: sessions.filter((s) => isFailed(s.state)).length,
  }
}

export type Outcome = 'passed' | 'failed' | 'cancelled' | 'open'

export function sessionOutcome(state: SessionState): Outcome {
  if (isFailed(state)) return 'failed'
  if (state === 'Completed') return 'passed'
  return state === 'Cancelled' ? 'cancelled' : 'open'
}

/** CPU reserved on one node by sessions that have not ended. */
export const reservedCpu = (sessions: SessionDto[], nodeId: string) =>
  sessions.filter((s) => s.nodeId === nodeId && !isEnded(s.state)).reduce((sum, s) => sum + s.cpu, 0)

/** "45s", "12m 05s", "2h 03m". */
export function formatDuration(from: string, to: string | null, now: Date = new Date()): string {
  const end = to ? new Date(to) : now
  const total = Math.max(0, Math.floor((end.getTime() - new Date(from).getTime()) / 1000))
  const pad = (n: number) => String(n).padStart(2, '0')
  if (total < 60) return `${total}s`
  if (total < 3600) return `${Math.floor(total / 60)}m ${pad(total % 60)}s`
  return `${Math.floor(total / 3600)}h ${pad(Math.floor((total % 3600) / 60))}m`
}

/** Pages without an argument besides the four originals. */
export const SIMPLE_PAGES = [
  'start',
  'templates',
  'diagnostics',
  'api',
  'nodes',
  'devices',
  'reservations',
  'artifacts',
  'projects',
  'team',
  'keys',
  'audit',
  'settings',
  'organizations',
] as const
export type SimplePage = (typeof SIMPLE_PAGES)[number]

export type Route =
  | { page: 'overview' | 'environments' | 'sessions' | 'runs' | SimplePage }
  | { page: 'new'; environmentId?: string }
  | { page: 'session'; id: string }
  | { page: 'run'; id: string }
  | { page: 'compare'; id: string; base: string }

export function parseRoute(hash: string): Route {
  const [page, argument, verb, other] = hash.replace(/^#\/?/, '').split('/')
  if (page === 'runs' && argument && verb === 'compare' && other) return { page: 'compare', id: argument, base: other }
  if (page === 'environments' || page === 'browsers') return { page: 'environments' }
  if (page === 'new') return { page: 'new', environmentId: argument }
  if (page === 'sessions') return argument ? { page: 'session', id: argument } : { page: 'sessions' }
  if (page === 'runs') return argument ? { page: 'run', id: argument } : { page: 'runs' }
  if (page && (SIMPLE_PAGES as readonly string[]).includes(page)) return { page: page as SimplePage }
  return { page: 'overview' }
}

/** What this person may do with the session now. The API checks the same; this keeps dead buttons off the page. */
export function sessionControls(session: SessionDto) {
  const live = session.canControl && isLive(session.state)
  return {
    screenshot: live && session.engine !== 'Playwright',
    android: live && session.engine === 'Android',
    browserView: live && session.engine === 'Selenium',
    stop: session.canControl && canStop(session.state),
  }
}
