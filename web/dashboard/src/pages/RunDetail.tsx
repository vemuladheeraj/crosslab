import { useCallback, useState } from 'react'
import { api } from '../api/client'
import { SessionsTable } from '../components/SessionsTable'
import { StatusBadge } from '../components/StatusBadge'
import { ErrorBox, Polled, Section, buttonClass, cardClass } from '../components/ui'
import { formatDuration } from '../lib/sessions'
import { usePolling } from '../lib/usePolling'

export function RunDetail({ id }: { id: string }) {
  const detail = usePolling(useCallback((signal: AbortSignal) => api.run(id, signal), [id]), 2500)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string>()

  const complete = () => {
    setBusy(true)
    setError(undefined)
    api
      .completeRun(id)
      .catch((e: Error) => setError(e.message))
      .finally(() => setBusy(false))
  }

  return (
    <Polled state={detail}>
      {({ run, sessions }) => (
        <>
          <div className="space-y-4">
            <div className="flex flex-wrap items-center justify-between gap-3">
              <div className="flex items-center gap-3">
                <h2 className="text-lg font-semibold">{run.name}</h2>
                <StatusBadge status={run.status} />
              </div>
              {run.status === 'Running' && (
                <button type="button" className={buttonClass} disabled={busy} onClick={complete}>
                  {busy ? 'Completing…' : 'Complete run'}
                </button>
              )}
            </div>
            {error && <ErrorBox>{error}</ErrorBox>}
            <dl className={`grid gap-x-6 gap-y-2 p-4 text-sm sm:grid-cols-2 lg:grid-cols-4 ${cardClass}`}>
              <div>
                <dt className="text-xs uppercase tracking-wide text-slate-500">Run ID</dt>
                <dd className="break-all font-mono text-xs">{run.id}</dd>
              </div>
              <div>
                <dt className="text-xs uppercase tracking-wide text-slate-500">Branch</dt>
                <dd>{run.branch ?? '—'}</dd>
              </div>
              <div>
                <dt className="text-xs uppercase tracking-wide text-slate-500">Commit</dt>
                <dd className="font-mono text-xs">{run.commitSha ?? '—'}</dd>
              </div>
              <div>
                <dt className="text-xs uppercase tracking-wide text-slate-500">Duration</dt>
                <dd>{formatDuration(run.startedAt, run.endedAt)}</dd>
              </div>
              <div>
                <dt className="text-xs uppercase tracking-wide text-slate-500">Total sessions</dt>
                <dd>{run.totalSessions}</dd>
              </div>
              <div>
                <dt className="text-xs uppercase tracking-wide text-slate-500">Completed</dt>
                <dd className="text-emerald-700">{run.completedSessions}</dd>
              </div>
              <div>
                <dt className="text-xs uppercase tracking-wide text-slate-500">Failed</dt>
                <dd className="text-rose-700">{run.failedSessions}</dd>
              </div>
              <div>
                <dt className="text-xs uppercase tracking-wide text-slate-500">Active</dt>
                <dd>{run.activeSessions}</dd>
              </div>
            </dl>
            {run.summary && <p className="text-sm text-slate-700">{run.summary}</p>}
          </div>

          <Section title="Sessions in this run">
            <SessionsTable sessions={sessions} />
          </Section>
        </>
      )}
    </Polled>
  )
}
