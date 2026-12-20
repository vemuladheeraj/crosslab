import { useState } from 'react'
import type { SessionDto } from '../api/types'
import { formatRelative } from '../lib/format'
import { humanize } from '../lib/labels'
import { formatDuration, sessionName, sessionOutcome, type Outcome } from '../lib/sessions'

// Height repeats what colour says, so outcomes can be told apart without seeing colour.
const marks: Record<Outcome, { bar: string; label: string }> = {
  passed: { bar: 'h-1/3 bg-idle', label: 'completed' },
  failed: { bar: 'h-full bg-bad', label: 'failed' },
  cancelled: { bar: 'h-1/6 bg-line-strong', label: 'cancelled' },
  open: { bar: 'h-2/3 bg-busy', label: 'in progress' },
}
const order: Outcome[] = ['failed', 'open', 'passed', 'cancelled']

export const STRIP_LIMIT = 60

/** One mark per recent session, oldest to newest. The sessions table is the accessible equivalent. */
export function OutcomeStrip({ sessions }: { sessions: SessionDto[] }) {
  const [hovered, setHovered] = useState<SessionDto>()
  const shown = sessions.slice(0, STRIP_LIMIT).reverse()
  const counts = order
    .map((outcome) => ({ outcome, count: shown.filter((s) => sessionOutcome(s.state) === outcome).length }))
    .filter((c) => c.count > 0)
  const summary = counts.map((c) => `${c.count} ${marks[c.outcome].label}`).join(', ')

  return (
    <div>
      <div
        role="img"
        aria-label={`Last ${shown.length} sessions: ${summary}`}
        className="flex h-20 items-end gap-0.5 border-b border-line-strong"
        onMouseLeave={() => setHovered(undefined)}
      >
        {shown.map((s) => (
          <a
            key={s.id}
            href={`#/sessions/${s.id}`}
            tabIndex={-1}
            aria-hidden
            onMouseEnter={() => setHovered(s)}
            className="flex h-full max-w-6 min-w-0 flex-1 items-end hover:bg-raised"
          >
            <span className={`w-full rounded-t-[2px] ${marks[sessionOutcome(s.state)].bar}`} />
          </a>
        ))}
      </div>
      <div className="mt-2 flex min-h-11 flex-wrap items-start gap-x-5 gap-y-1 text-ink-soft sm:min-h-5">
        {hovered ? (
          <p className="min-w-0 truncate">
            <span className="text-ink">{sessionName(hovered)}</span>, {humanize(hovered.state).toLowerCase()} after{' '}
            {formatDuration(hovered.createdAt, hovered.endedAt)}, {formatRelative(hovered.createdAt)}
          </p>
        ) : (
          counts.map((c) => (
            <span key={c.outcome} className="inline-flex items-center gap-2 tabular-nums">
              <span className="flex h-3 w-1.5 items-end" aria-hidden>
                <span className={`w-full ${marks[c.outcome].bar}`} />
              </span>
              {c.count} {marks[c.outcome].label}
            </span>
          ))
        )}
      </div>
    </div>
  )
}
