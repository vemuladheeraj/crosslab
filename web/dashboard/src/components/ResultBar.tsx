import type { TestResultCountsDto, TestRunDto } from '../api/types'

/** Counts from imported test reports. */
export function TestCounts({ counts }: { counts: TestResultCountsDto | null | undefined }) {
  if (!counts) return <span className="whitespace-nowrap text-ink-soft">No report</span>
  return (
    <span className="whitespace-nowrap tabular-nums">
      {counts.failed > 0 && <span className="text-bad">{counts.failed} failed, </span>}
      {counts.passed} passed{counts.skipped > 0 && `, ${counts.skipped} skipped`}
      {counts.other > 0 && `, ${counts.other} other`}
    </span>
  )
}

/** Share of failed, completed and active sessions in a run, with the counts written out below. */
export function ResultBar({ run }: { run: TestRunDto }) {
  if (run.totalSessions === 0) return <span className="text-ink-soft">None yet</span>

  const known = run.failedSessions + run.completedSessions + run.activeSessions
  const parts = [
    { label: 'failed', count: run.failedSessions, bar: 'bg-bad', text: 'text-bad' },
    { label: 'completed', count: run.completedSessions, bar: 'bg-good', text: '' },
    { label: 'active', count: run.activeSessions, bar: 'bg-busy', text: '' },
    { label: 'other', count: run.totalSessions - known, bar: 'bg-line-strong', text: '' },
  ].filter((p) => p.count > 0)

  return (
    <div>
      <div className="mt-2 flex h-1.5 gap-0.5 overflow-hidden rounded-[2px]" aria-hidden>
        {parts.map((p) => (
          <div key={p.label} className={p.bar} style={{ flexGrow: p.count }} />
        ))}
      </div>
      <div className="mt-1 tabular-nums">
        {parts.map((p, i) => (
          <span key={p.label}>
            {i > 0 && ', '}
            <span className={p.text}>
              {p.count} {p.label}
            </span>
          </span>
        ))}
      </div>
    </div>
  )
}
