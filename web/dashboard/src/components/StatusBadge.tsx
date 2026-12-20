const tones = {
  good: ['bg-emerald-50 text-emerald-700 ring-emerald-600/20', 'bg-emerald-500'],
  warn: ['bg-amber-50 text-amber-800 ring-amber-600/20', 'bg-amber-500'],
  busy: ['bg-sky-50 text-sky-700 ring-sky-600/20', 'bg-sky-500'],
  idle: ['bg-slate-100 text-slate-600 ring-slate-500/20', 'bg-slate-400'],
  bad: ['bg-rose-50 text-rose-700 ring-rose-600/20', 'bg-rose-500'],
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
  const [badge, dot] = tones[statusTones[status] ?? 'idle']
  return (
    <span className={`inline-flex items-center gap-1.5 rounded-full px-2 py-0.5 text-xs font-medium ring-1 ring-inset ${badge}`}>
      <span className={`size-1.5 rounded-full ${dot}`} aria-hidden />
      {status}
    </span>
  )
}
