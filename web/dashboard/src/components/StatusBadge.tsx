import { humanize } from '../lib/labels'

const tones = {
  good: 'bg-good',
  warn: 'bg-warn',
  busy: 'bg-busy',
  idle: 'bg-idle',
  bad: 'bg-bad',
} as const

const statusTones: Record<string, keyof typeof tones> = {
  Online: 'good',
  Healthy: 'good',
  Ready: 'good',
  Running: 'good',
  Available: 'good',
  Draining: 'warn',
  Degraded: 'warn',
  Stopping: 'warn',
  CollectingEvidence: 'warn',
  Requested: 'busy',
  Queued: 'busy',
  Allocating: 'busy',
  Starting: 'busy',
  Offline: 'idle',
  Completed: 'idle',
  Cancelled: 'idle',
  Unavailable: 'idle',
  Unhealthy: 'bad',
  Unreachable: 'bad',
  AllocationFailed: 'bad',
  StartupFailed: 'bad',
  ExecutionFailed: 'bad',
  TimedOut: 'bad',
  Failed: 'bad',
  Aborted: 'warn',
}

export function StatusBadge({ status }: { status: string }) {
  const tone = statusTones[status] ?? 'idle'
  return (
    <span className={`inline-flex items-center gap-2 align-top whitespace-nowrap ${tone === 'bad' ? 'text-bad' : ''}`}>
      <span className={`size-2 shrink-0 rounded-full ${tones[tone]}`} aria-hidden />
      {humanize(status)}
    </span>
  )
}
