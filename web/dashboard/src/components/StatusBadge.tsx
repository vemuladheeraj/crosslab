const styles: Record<string, string> = {
  Online: 'bg-emerald-50 text-emerald-700 ring-emerald-600/20',
  Healthy: 'bg-emerald-50 text-emerald-700 ring-emerald-600/20',
  Draining: 'bg-amber-50 text-amber-800 ring-amber-600/20',
  Degraded: 'bg-amber-50 text-amber-800 ring-amber-600/20',
  Offline: 'bg-slate-100 text-slate-600 ring-slate-500/20',
  Unhealthy: 'bg-rose-50 text-rose-700 ring-rose-600/20',
  Unreachable: 'bg-rose-50 text-rose-700 ring-rose-600/20',
}

const dots: Record<string, string> = {
  Online: 'bg-emerald-500',
  Healthy: 'bg-emerald-500',
  Draining: 'bg-amber-500',
  Degraded: 'bg-amber-500',
  Offline: 'bg-slate-400',
  Unhealthy: 'bg-rose-500',
  Unreachable: 'bg-rose-500',
}

export function StatusBadge({ status }: { status: string }) {
  return (
    <span
      className={`inline-flex items-center gap-1.5 rounded-full px-2 py-0.5 text-xs font-medium ring-1 ring-inset ${styles[status] ?? styles.Offline}`}
    >
      <span className={`size-1.5 rounded-full ${dots[status] ?? dots.Offline}`} aria-hidden />
      {status}
    </span>
  )
}
